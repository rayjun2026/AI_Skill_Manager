using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkillManager.Core.Config;
using SkillManager.Core.Models;

namespace SkillManager.Core.Services;

public sealed record SyncManifest(string CanonicalPath, DateTime SyncedAtUtc);

public sealed class SkillLinkService
{
    public const string SyncManifestFileName = ".ai-skill-manager-sync.json";
    private readonly string? _customHome;

    public SkillLinkService(string? customHome = null)
    {
        _customHome = customHome;
    }

    public LinkStatus EnableSkillForAgent(SkillInfo skill, AgentDefinition agent)
    {
        var targetBaseDir = AgentRegistry.ResolvePrimaryAgentSkillsDir(agent, skill.Scope, skill.WorkspaceRoot, _customHome);
        Directory.CreateDirectory(targetBaseDir);
        var targetPath = Path.Combine(targetBaseDir, skill.FolderName);

        if (PathsEqual(targetPath, skill.CanonicalPath))
        {
            return LinkStatus.DirectFolder;
        }

        if (Directory.Exists(targetPath))
        {
            return DetectLinkStatus(targetPath, skill.CanonicalPath);
        }

        if (OperatingSystem.IsWindows())
        {
            if (TryCreateWindowsJunction(targetPath, skill.CanonicalPath))
            {
                return LinkStatus.LinkedJunction;
            }
            if (TryCreateSymbolicLink(targetPath, skill.CanonicalPath))
            {
                return LinkStatus.LinkedSymlink;
            }
        }
        else
        {
            if (TryCreateSymbolicLink(targetPath, skill.CanonicalPath))
            {
                return LinkStatus.LinkedSymlink;
            }
        }

        // Safe fallback: Copy Sync with manifest tracking
        SyncDirectoryCopy(skill.CanonicalPath, targetPath);
        return LinkStatus.SyncedCopy;
    }

    public string DisableSkillForAgent(SkillInfo skill, AgentDefinition agent)
    {
        if (!skill.AgentLinks.TryGetValue(agent.Id, out var linkState) || !linkState.IsEnabled)
        {
            return skill.CanonicalPath;
        }

        var targetPath = linkState.TargetPath;
        if (!Directory.Exists(targetPath))
        {
            return skill.CanonicalPath;
        }

        var status = DetectLinkStatus(targetPath, skill.CanonicalPath);
        if (status is LinkStatus.LinkedJunction or LinkStatus.LinkedSymlink)
        {
            // Removing a symlink/junction directory does NOT delete target contents
            Directory.Delete(targetPath, recursive: false);
            return skill.CanonicalPath;
        }

        if (status == LinkStatus.SyncedCopy)
        {
            // Only remove the managed copy; canonical original stays intact
            Directory.Delete(targetPath, recursive: true);
            return skill.CanonicalPath;
        }

        // DirectFolder: Preserve original safely in Vault before removing from agent folder!
        var vaultPath = EnsureVaultPath(skill);
        if (!PathsEqual(targetPath, vaultPath))
        {
            CopyDirectoryRecursive(targetPath, vaultPath, excludeSyncManifest: true);

            // Re-point any other linked agents to the new vault canonical path
            foreach (var other in skill.AgentLinks.Values)
            {
                if (other.AgentId == agent.Id || !other.IsEnabled) continue;
                if (other.Status is LinkStatus.LinkedJunction or LinkStatus.LinkedSymlink)
                {
                    if (Directory.Exists(other.TargetPath))
                    {
                        Directory.Delete(other.TargetPath, recursive: false);
                    }
                    if (OperatingSystem.IsWindows())
                    {
                        if (!TryCreateWindowsJunction(other.TargetPath, vaultPath))
                        {
                            SyncDirectoryCopy(vaultPath, other.TargetPath);
                        }
                    }
                    else if (!TryCreateSymbolicLink(other.TargetPath, vaultPath))
                    {
                        SyncDirectoryCopy(vaultPath, other.TargetPath);
                    }
                }
                else if (other.Status == LinkStatus.SyncedCopy)
                {
                    WriteSyncManifest(other.TargetPath, vaultPath);
                }
            }

            Directory.Delete(targetPath, recursive: true);
            skill.CanonicalPath = vaultPath;
            skill.SkillFilePath = Path.Combine(vaultPath, "SKILL.md");
        }

        return skill.CanonicalPath;
    }

    public void SaveSkillMarkdown(SkillInfo skill, string newMarkdown)
    {
        EnsureOriginalBackup(skill);
        File.WriteAllText(skill.SkillFilePath, newMarkdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        PropagateToSyncedCopies(skill);
    }

    public bool RestoreOriginalMarkdown(SkillInfo skill)
    {
        var backupFile = GetOriginalBackupFilePath(skill.CanonicalPath);
        if (!File.Exists(backupFile))
        {
            return false;
        }

        var originalContent = File.ReadAllText(backupFile, Encoding.UTF8);
        File.WriteAllText(skill.SkillFilePath, originalContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        PropagateToSyncedCopies(skill);
        return true;
    }

    public bool HasOriginalBackup(string canonicalPath)
        => File.Exists(GetOriginalBackupFilePath(canonicalPath));

    public void EnsureOriginalBackup(SkillInfo skill)
    {
        var backupFile = GetOriginalBackupFilePath(skill.CanonicalPath);
        if (File.Exists(backupFile))
        {
            return;
        }

        var dir = Path.GetDirectoryName(backupFile)!;
        Directory.CreateDirectory(dir);
        if (File.Exists(skill.SkillFilePath))
        {
            File.Copy(skill.SkillFilePath, backupFile, overwrite: false);
        }
    }

    public void ToggleAuxiliaryFile(SkillInfo skill, SkillFileItem fileItem, bool enable)
    {
        if (!File.Exists(fileItem.FullPath))
        {
            return;
        }

        string targetPath;
        if (enable && fileItem.FullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            targetPath = fileItem.FullPath[..^".disabled".Length];
        }
        else if (!enable && !fileItem.FullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            targetPath = fileItem.FullPath + ".disabled";
        }
        else
        {
            return;
        }

        if (!File.Exists(targetPath))
        {
            File.Move(fileItem.FullPath, targetPath);
            PropagateToSyncedCopies(skill);
        }
    }

    public static LinkStatus DetectLinkStatus(string dirPath, string? canonicalPath = null)
    {
        if (!Directory.Exists(dirPath))
        {
            return LinkStatus.Disconnected;
        }

        var info = new DirectoryInfo(dirPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            if (OperatingSystem.IsWindows())
            {
                // DirectoryInfo.LinkTarget is populated for both junctions and symlinks on .NET 6+
                // Distinguish junction vs symlink conservatively; Windows junctions are standard reparse points
                return string.IsNullOrEmpty(info.LinkTarget) ? LinkStatus.LinkedJunction : LinkStatus.LinkedJunction;
            }
            return LinkStatus.LinkedSymlink;
        }

        var manifestPath = Path.Combine(dirPath, SyncManifestFileName);
        if (File.Exists(manifestPath))
        {
            return LinkStatus.SyncedCopy;
        }

        return LinkStatus.DirectFolder;
    }

    public static string? TryResolveCanonicalTarget(string dirPath)
    {
        if (!Directory.Exists(dirPath))
        {
            return null;
        }

        var info = new DirectoryInfo(dirPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0 && !string.IsNullOrWhiteSpace(info.LinkTarget))
        {
            var resolved = Path.IsPathRooted(info.LinkTarget)
                ? info.LinkTarget
                : Path.GetFullPath(Path.Combine(info.Parent?.FullName ?? string.Empty, info.LinkTarget));
            if (Directory.Exists(resolved))
            {
                return Path.GetFullPath(resolved);
            }
        }

        var manifestPath = Path.Combine(dirPath, SyncManifestFileName);
        if (File.Exists(manifestPath))
        {
            try
            {
                var manifest = JsonSerializer.Deserialize<SyncManifest>(File.ReadAllText(manifestPath));
                if (manifest != null && !string.IsNullOrWhiteSpace(manifest.CanonicalPath) && Directory.Exists(manifest.CanonicalPath))
                {
                    return Path.GetFullPath(manifest.CanonicalPath);
                }
            }
            catch
            {
                // Ignore corrupted manifest
            }
        }

        return Path.GetFullPath(dirPath);
    }

    private void PropagateToSyncedCopies(SkillInfo skill)
    {
        foreach (var link in skill.AgentLinks.Values)
        {
            if (link.Status == LinkStatus.SyncedCopy && Directory.Exists(link.TargetPath))
            {
                SyncDirectoryCopy(skill.CanonicalPath, link.TargetPath);
            }
        }
    }

    public static string GetVaultScopeBucket(SkillScope scope, string? workspaceRoot)
        => scope == SkillScope.Global
            ? "global"
            : $"local-{ComputeShortHash(AgentRegistry.NormalizePath(workspaceRoot ?? "workspace"))}";

    private string EnsureVaultPath(SkillInfo skill)
    {
        var vaultRoot = AgentRegistry.GetVaultDirectory(_customHome);
        var scopeBucket = GetVaultScopeBucket(skill.Scope, skill.WorkspaceRoot);
        var target = Path.Combine(vaultRoot, scopeBucket, skill.FolderName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return Path.GetFullPath(target);
    }

    private string GetOriginalBackupFilePath(string canonicalPath)
    {
        var hash = ComputeShortHash(AgentRegistry.NormalizePath(canonicalPath));
        return Path.Combine(AgentRegistry.GetOriginalsDirectory(_customHome), hash, "SKILL.md");
    }

    private static string ComputeShortHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    private static bool TryCreateWindowsJunction(string linkPath, string targetPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(psi);
            if (process == null) return false;
            process.WaitForExit(4000);
            return process.ExitCode == 0 && Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryCreateSymbolicLink(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }

    private static void SyncDirectoryCopy(string sourceDir, string destDir)
    {
        if (Directory.Exists(destDir))
        {
            Directory.Delete(destDir, recursive: true);
        }
        CopyDirectoryRecursive(sourceDir, destDir, excludeSyncManifest: true);
        WriteSyncManifest(destDir, sourceDir);
    }

    private static void WriteSyncManifest(string destDir, string canonicalPath)
    {
        var manifest = new SyncManifest(Path.GetFullPath(canonicalPath), DateTime.UtcNow);
        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(destDir, SyncManifestFileName), json, Encoding.UTF8);
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir, bool excludeSyncManifest)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            if (excludeSyncManifest && name.Equals(SyncManifestFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            File.Copy(file, Path.Combine(destDir, name), overwrite: true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var name = Path.GetFileName(subDir);
            CopyDirectoryRecursive(subDir, Path.Combine(destDir, name), excludeSyncManifest);
        }
    }

    private static bool PathsEqual(string a, string b)
        => string.Equals(AgentRegistry.NormalizePath(a), AgentRegistry.NormalizePath(b), StringComparison.Ordinal);
}

using System.Text;
using SkillManager.Core.Config;
using SkillManager.Core.Models;

namespace SkillManager.Core.Services;

public sealed class SkillScanner
{
    private readonly SkillLinkService _linkService;
    private readonly string? _customHome;

    public SkillScanner(SkillLinkService linkService, string? customHome = null)
    {
        _linkService = linkService;
        _customHome = customHome;
    }

    public List<SkillInfo> ScanAll(IEnumerable<string> workspacePaths)
    {
        var discovered = new Dictionary<string, SkillInfo>(StringComparer.Ordinal);

        // 1. Scan Global Agent Directories
        foreach (var agent in AgentRegistry.Agents)
        {
            foreach (var dir in AgentRegistry.ResolveAllAgentSkillsDirs(agent, SkillScope.Global, null, _customHome))
            {
                ScanAgentSkillsDirectory(dir, agent, SkillScope.Global, null, discovered);
            }
        }

        // 2. Scan Global Vault (inactive skills safely archived)
        var globalVaultDir = Path.Combine(AgentRegistry.GetVaultDirectory(_customHome), "global");
        ScanVaultDirectory(globalVaultDir, SkillScope.Global, null, discovered);

        // 3. Scan Registered Local Workspaces
        var uniqueWorkspaces = workspacePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var ws in uniqueWorkspaces)
        {
            foreach (var agent in AgentRegistry.Agents)
            {
                foreach (var dir in AgentRegistry.ResolveAllAgentSkillsDirs(agent, SkillScope.Local, ws, _customHome))
                {
                    ScanAgentSkillsDirectory(dir, agent, SkillScope.Local, ws, discovered);
                }
            }

            var localVaultDir = Path.Combine(
                AgentRegistry.GetVaultDirectory(_customHome),
                SkillLinkService.GetVaultScopeBucket(SkillScope.Local, ws));
            ScanVaultDirectory(localVaultDir, SkillScope.Local, ws, discovered);
        }

        // Ensure every skill has an AgentLinkState entry for all known agents
        foreach (var skill in discovered.Values)
        {
            foreach (var agent in AgentRegistry.Agents)
            {
                if (!skill.AgentLinks.ContainsKey(agent.Id))
                {
                    var primaryDir = AgentRegistry.ResolvePrimaryAgentSkillsDir(agent, skill.Scope, skill.WorkspaceRoot, _customHome);
                    skill.AgentLinks[agent.Id] = new AgentLinkState
                    {
                        AgentId = agent.Id,
                        AgentName = agent.DisplayName,
                        TargetPath = Path.Combine(primaryDir, skill.FolderName),
                        Status = LinkStatus.Disconnected
                    };
                }
            }
        }

        var result = discovered.Values
            .OrderByDescending(s => s.ActiveAgentCount > 0)
            .ThenBy(s => s.Scope)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        SkillRelationshipAnalyzer.Analyze(result);
        return result;
    }

    private void ScanAgentSkillsDirectory(
        string agentSkillsDir,
        AgentDefinition agent,
        SkillScope scope,
        string? workspaceRoot,
        Dictionary<string, SkillInfo> discovered)
    {
        if (!Directory.Exists(agentSkillsDir))
        {
            return;
        }

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.GetDirectories(agentSkillsDir);
        }
        catch
        {
            return;
        }

        foreach (var entryDir in subDirs)
        {
            var canonical = SkillLinkService.TryResolveCanonicalTarget(entryDir) ?? Path.GetFullPath(entryDir);
            var skillMd = FindSkillMarkdownFile(canonical);
            if (skillMd == null)
            {
                continue;
            }

            var key = $"{scope}:{AgentRegistry.NormalizePath(canonical)}";
            if (!discovered.TryGetValue(key, out var skill))
            {
                skill = BuildSkillInfo(key, canonical, skillMd, scope, workspaceRoot, agent.DisplayName);
                discovered[key] = skill;
            }

            var status = SkillLinkService.DetectLinkStatus(entryDir, canonical);
            skill.AgentLinks[agent.Id] = new AgentLinkState
            {
                AgentId = agent.Id,
                AgentName = agent.DisplayName,
                TargetPath = Path.GetFullPath(entryDir),
                Status = status
            };
        }
    }

    private void ScanVaultDirectory(
        string vaultDir,
        SkillScope scope,
        string? workspaceRoot,
        Dictionary<string, SkillInfo> discovered)
    {
        if (!Directory.Exists(vaultDir))
        {
            return;
        }

        foreach (var entryDir in Directory.GetDirectories(vaultDir))
        {
            var canonical = Path.GetFullPath(entryDir);
            var skillMd = FindSkillMarkdownFile(canonical);
            if (skillMd == null)
            {
                continue;
            }

            var key = $"{scope}:{AgentRegistry.NormalizePath(canonical)}";
            if (!discovered.ContainsKey(key))
            {
                discovered[key] = BuildSkillInfo(key, canonical, skillMd, scope, workspaceRoot, "Vault (보관소)");
            }
        }
    }

    private SkillInfo BuildSkillInfo(
        string key,
        string canonicalPath,
        string skillMdPath,
        SkillScope scope,
        string? workspaceRoot,
        string discoveredOrigin)
    {
        var folderName = Path.GetFileName(canonicalPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var rawMarkdown = string.Empty;
        try
        {
            rawMarkdown = File.ReadAllText(skillMdPath, Encoding.UTF8);
        }
        catch
        {
            // Keep empty on unreadable file
        }

        var parsed = SkillMarkdownParser.Parse(rawMarkdown, folderName);
        var (totalBytes, installedAt, latestModified, files) = InspectSkillDirectory(canonicalPath, skillMdPath);

        return new SkillInfo
        {
            Key = key,
            FolderName = folderName,
            Name = parsed.Name,
            Description = parsed.Description,
            Author = parsed.Author,
            Source = string.IsNullOrWhiteSpace(parsed.Source) ? discoveredOrigin : parsed.Source,
            Version = parsed.Version,
            Tags = parsed.Tags,
            Scope = scope,
            WorkspaceRoot = workspaceRoot,
            CanonicalPath = canonicalPath,
            SkillFilePath = skillMdPath,
            InstalledAt = installedAt,
            LastModified = latestModified,
            TotalSizeBytes = totalBytes,
            EstimatedTokens = parsed.TotalTokens,
            ActiveEstimatedTokens = parsed.ActiveTokens,
            HasOriginalBackup = _linkService.HasOriginalBackup(canonicalPath),
            RawMarkdown = rawMarkdown,
            Rules = parsed.Rules,
            Files = files
        };
    }

    private static string? FindSkillMarkdownFile(string skillDir)
    {
        var exact = Path.Combine(skillDir, "SKILL.md");
        if (File.Exists(exact)) return exact;

        try
        {
            return Directory.GetFiles(skillDir, "*.md")
                .FirstOrDefault(f => Path.GetFileName(f).Equals("SKILL.md", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static (long TotalBytes, DateTime InstalledAt, DateTime LatestModified, List<SkillFileItem> Files) InspectSkillDirectory(string rootDir, string skillMdPath)
    {
        long totalBytes = 0;
        var dirCreated = Directory.Exists(rootDir) ? Directory.GetCreationTime(rootDir) : DateTime.Now;
        var fileCreated = File.Exists(skillMdPath) ? File.GetCreationTime(skillMdPath) : dirCreated;
        DateTime installedAt = dirCreated <= fileCreated ? dirCreated : fileCreated;
        DateTime latest = File.Exists(skillMdPath) ? File.GetLastWriteTime(skillMdPath) : DateTime.Now;
        var files = new List<SkillFileItem>();

        try
        {
            foreach (var file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals(SkillLinkService.SyncManifestFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fi = new FileInfo(file);
                totalBytes += fi.Length;
                if (fi.LastWriteTime > latest)
                {
                    latest = fi.LastWriteTime;
                }

                var relPath = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
                if (!relPath.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(new SkillFileItem
                    {
                        RelativePath = relPath,
                        FullPath = fi.FullName,
                        SizeBytes = fi.Length,
                        IsDisabled = fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch
        {
            // Ignore inaccessible subdirectories
        }

        files.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        return (totalBytes, installedAt, latest, files);
    }
}

using SkillManager.Core.Models;

namespace SkillManager.Core.Config;

public static class AgentRegistry
{
    public static IReadOnlyList<AgentDefinition> Agents { get; } =
    [
        new AgentDefinition(
            Id: "universal",
            DisplayName: "Universal (.agents)",
            ShortName: ".agents",
            AccentHex: "#38BDF8",
            GlobalRelativePaths: [Path.Combine(".agents", "skills")],
            LocalRelativePaths: [Path.Combine(".agents", "skills")]
        ),
        new AgentDefinition(
            Id: "claude",
            DisplayName: "Claude Code",
            ShortName: "Claude",
            AccentHex: "#F59E0B",
            GlobalRelativePaths: [Path.Combine(".claude", "skills")],
            LocalRelativePaths: [Path.Combine(".claude", "skills")]
        ),
        new AgentDefinition(
            Id: "cursor",
            DisplayName: "Cursor",
            ShortName: "Cursor",
            AccentHex: "#A78BFA",
            GlobalRelativePaths: [Path.Combine(".cursor", "skills")],
            LocalRelativePaths: [Path.Combine(".cursor", "skills")]
        ),
        new AgentDefinition(
            Id: "windsurf",
            DisplayName: "Windsurf",
            ShortName: "Windsurf",
            AccentHex: "#2DD4BF",
            GlobalRelativePaths:
            [
                Path.Combine(".codeium", "windsurf", "skills"),
                Path.Combine(".windsurf", "skills")
            ],
            LocalRelativePaths: [Path.Combine(".windsurf", "skills")]
        ),
        new AgentDefinition(
            Id: "gemini",
            DisplayName: "Gemini CLI / AGY",
            ShortName: "Gemini",
            AccentHex: "#60A5FA",
            GlobalRelativePaths:
            [
                Path.Combine(".gemini", "skills"),
                Path.Combine(".gemini", "antigravity", "skills")
            ],
            LocalRelativePaths: [Path.Combine(".gemini", "skills")]
        ),
        new AgentDefinition(
            Id: "codex",
            DisplayName: "OpenAI Codex",
            ShortName: "Codex",
            AccentHex: "#34D399",
            GlobalRelativePaths: [Path.Combine(".codex", "skills")],
            LocalRelativePaths: [Path.Combine(".codex", "skills")]
        )
    ];

    public static string GetUserHomeDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            return home;
        }
        return Environment.GetEnvironmentVariable("HOME")
            ?? Environment.GetEnvironmentVariable("USERPROFILE")
            ?? Directory.GetCurrentDirectory();
    }

    public static string GetManagerRootDirectory(string? customHome = null)
        => Path.Combine(customHome ?? GetUserHomeDirectory(), ".ai-skill-manager");

    public static string GetVaultDirectory(string? customHome = null)
        => Path.Combine(GetManagerRootDirectory(customHome), "vault");

    public static string GetOriginalsDirectory(string? customHome = null)
        => Path.Combine(GetManagerRootDirectory(customHome), "originals");

    public static string GetSettingsFilePath(string? customHome = null)
        => Path.Combine(GetManagerRootDirectory(customHome), "settings.json");

    public static string ResolvePrimaryAgentSkillsDir(AgentDefinition agent, SkillScope scope, string? workspaceRoot, string? customHome = null)
    {
        var baseDir = scope == SkillScope.Global
            ? (customHome ?? GetUserHomeDirectory())
            : (workspaceRoot ?? Directory.GetCurrentDirectory());

        var relPaths = scope == SkillScope.Global ? agent.GlobalRelativePaths : agent.LocalRelativePaths;
        return Path.GetFullPath(Path.Combine(baseDir, relPaths[0]));
    }

    public static IEnumerable<string> ResolveAllAgentSkillsDirs(AgentDefinition agent, SkillScope scope, string? workspaceRoot, string? customHome = null)
    {
        var baseDir = scope == SkillScope.Global
            ? (customHome ?? GetUserHomeDirectory())
            : (workspaceRoot ?? Directory.GetCurrentDirectory());

        var relPaths = scope == SkillScope.Global ? agent.GlobalRelativePaths : agent.LocalRelativePaths;
        foreach (var rel in relPaths)
        {
            yield return Path.GetFullPath(Path.Combine(baseDir, rel));
        }
    }

    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return OperatingSystem.IsWindows() ? full.ToLowerInvariant() : full;
    }
}

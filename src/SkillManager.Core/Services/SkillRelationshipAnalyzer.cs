using System.Text.RegularExpressions;
using SkillManager.Core.Models;

namespace SkillManager.Core.Services;

public static partial class SkillRelationshipAnalyzer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "skill", "skills", "the", "and", "for", "with", "from", "that", "this", "into",
        "your", "our", "all", "any", "not", "are", "can", "use", "uses", "using",
        "python", "node", "npm", "git", "bash", "powershell", "script", "scripts",
        "local", "global", "shared", "common", "default", "custom", "token", "tokens",
        "file", "files", "folder", "folders", "data", "json", "yaml", "markdown",
        "windows", "macos", "linux", "web", "app", "api", "cli", "tool", "tools"
    };

    public static void Analyze(IList<SkillInfo> skills)
    {
        foreach (var s in skills)
        {
            s.OutgoingRelations.Clear();
            s.IncomingRelations.Clear();
            s.BundleCompanions.Clear();
        }

        if (skills.Count == 0) return;

        // Map normalized skill name & folder name -> SkillInfo (prefer same scope when resolving)
        var byName = new Dictionary<string, List<SkillInfo>>(StringComparer.OrdinalIgnoreCase);
        void RegisterName(string name, SkillInfo s)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!byName.TryGetValue(name, out var list))
            {
                list = new List<SkillInfo>();
                byName[name] = list;
            }
            if (!list.Contains(s)) list.Add(s);
        }

        foreach (var s in skills)
        {
            RegisterName(s.Name, s);
            RegisterName(s.FolderName, s);
        }

        // 1. Explicit Dependencies + Body References
        foreach (var skill in skills)
        {
            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1a. Explicit "Uses ... skills" / "Requires ... skills" / frontmatter requires
            foreach (var depName in ExtractExplicitDependencies(skill.RawMarkdown))
            {
                if (IsSelf(skill, depName) || !seenTargets.Add(depName))
                {
                    continue;
                }

                var target = ResolveTarget(byName, depName, skill);
                skill.OutgoingRelations.Add(new SkillRelation
                {
                    SourceSkillKey = skill.Key,
                    SourceSkillName = skill.Name,
                    TargetSkillKey = target?.Key,
                    TargetSkillName = target?.Name ?? depName,
                    Kind = RelationKind.ExplicitDependency,
                    IsTargetActive = target != null && target.ActiveAgentCount > 0
                });
            }

            // 1b. Body references to other installed skills
            foreach (var other in skills)
            {
                if (ReferenceEquals(skill, other)) continue;
                if (seenTargets.Contains(other.Name) || seenTargets.Contains(other.FolderName)) continue;

                if (MentionsInstalledSkill(skill.RawMarkdown, other))
                {
                    seenTargets.Add(other.Name);
                    skill.OutgoingRelations.Add(new SkillRelation
                    {
                        SourceSkillKey = skill.Key,
                        SourceSkillName = skill.Name,
                        TargetSkillKey = other.Key,
                        TargetSkillName = other.Name,
                        Kind = RelationKind.BodyReference,
                        IsTargetActive = other.ActiveAgentCount > 0
                    });
                }
            }
        }

        // 2. Populate Incoming (Referenced By) relations
        var byKey = skills.ToDictionary(s => s.Key, StringComparer.Ordinal);
        foreach (var skill in skills)
        {
            foreach (var rel in skill.OutgoingRelations)
            {
                if (rel.TargetSkillKey != null && byKey.TryGetValue(rel.TargetSkillKey, out var target))
                {
                    target.IncomingRelations.Add(new SkillRelation
                    {
                        SourceSkillKey = skill.Key,
                        SourceSkillName = skill.Name,
                        TargetSkillKey = target.Key,
                        TargetSkillName = target.Name,
                        Kind = rel.Kind,
                        IsTargetActive = skill.ActiveAgentCount > 0
                    });
                }
            }
        }

        // 3. Bundle Companions (same known author or installed within 2 minutes in same parent dir)
        foreach (var skill in skills)
        {
            var parentDir = Path.GetDirectoryName(skill.CanonicalPath) ?? string.Empty;
            var hasKnownAuthor = !string.IsNullOrWhiteSpace(skill.Author)
                && !skill.Author.Equals("Local / Unknown", StringComparison.OrdinalIgnoreCase)
                && !skill.Author.Equals("Unknown", StringComparison.OrdinalIgnoreCase);

            foreach (var other in skills)
            {
                if (ReferenceEquals(skill, other)) continue;
                var otherParent = Path.GetDirectoryName(other.CanonicalPath) ?? string.Empty;
                bool sameDir = string.Equals(parentDir, otherParent, StringComparison.OrdinalIgnoreCase);
                bool sameBatchTime = Math.Abs((skill.InstalledAt - other.InstalledAt).TotalMinutes) <= 2.0;
                bool sameAuthor = hasKnownAuthor && string.Equals(skill.Author, other.Author, StringComparison.OrdinalIgnoreCase);

                if (sameAuthor || (sameDir && sameBatchTime))
                {
                    skill.BundleCompanions.Add(new SkillRelation
                    {
                        SourceSkillKey = skill.Key,
                        SourceSkillName = skill.Name,
                        TargetSkillKey = other.Key,
                        TargetSkillName = other.Name,
                        Kind = RelationKind.BundleCompanion,
                        IsTargetActive = other.ActiveAgentCount > 0
                    });
                }
            }
        }
    }

    private static IEnumerable<string> ExtractExplicitDependencies(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) yield break;
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Frontmatter requires/dependencies lines
        foreach (Match m in FrontmatterDepsRegex().Matches(markdown))
        {
            foreach (var token in ExtractCandidateNames(m.Groups[1].Value))
            {
                if (results.Add(token)) yield return token;
            }
        }

        // Prose patterns: "Uses `ui-ux-pro-max`, `brand`, `design-system` skills" or "Uses a, b, c skills"
        foreach (Match m in UsesSkillsPhraseRegex().Matches(markdown))
        {
            foreach (var token in ExtractCandidateNames(m.Groups[1].Value))
            {
                if (results.Add(token)) yield return token;
            }
        }
    }

    private static IEnumerable<string> ExtractCandidateNames(string segment)
    {
        var cleaned = segment.Replace('`', ' ').Replace('[', ' ').Replace(']', ' ');
        var parts = cleaned.Split([',', ';', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var rawPart in parts)
        {
            var words = rawPart.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var w in words)
            {
                var candidate = w.Trim('.', ':', '"', '\'', '(', ')');
                if (candidate.Length < 3 || candidate.Length > 42) continue;
                if (StopWords.Contains(candidate)) continue;
                if (!SkillIdentifierRegex().IsMatch(candidate)) continue;

                // Prefer kebab-case names OR clean lowercase identifiers in explicit lists
                if (candidate.Contains('-') || words.Length <= 2)
                {
                    yield return candidate;
                }
            }
        }
    }

    private static bool MentionsInstalledSkill(string markdown, SkillInfo other)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return false;

        var name = other.FolderName;
        if (name.Length < 4) return false;

        var escaped = Regex.Escape(name);
        if (name.Contains('-'))
        {
            // Kebab-case skill names (e.g., ui-ux-pro-max, design-system) are very specific
            return Regex.IsMatch(markdown, $@"(?<![a-zA-Z0-9_-]){escaped}(?![a-zA-Z0-9_-])", RegexOptions.IgnoreCase);
        }

        // Single-word skill names (e.g., brand, design, slides) require stronger context to avoid false positives
        return Regex.IsMatch(markdown, $@"(`{escaped}`|skills/{escaped}|(?<![a-zA-Z0-9_-]){escaped}\s+skill)", RegexOptions.IgnoreCase);
    }

    private static bool IsSelf(SkillInfo skill, string name)
        => skill.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
        || skill.FolderName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static SkillInfo? ResolveTarget(Dictionary<string, List<SkillInfo>> byName, string name, SkillInfo source)
    {
        if (!byName.TryGetValue(name, out var candidates) || candidates.Count == 0)
        {
            return null;
        }
        return candidates.FirstOrDefault(c => c.Scope == source.Scope && !ReferenceEquals(c, source))
            ?? candidates.FirstOrDefault(c => !ReferenceEquals(c, source));
    }

    [GeneratedRegex(@"(?im)^(?:requires|dependencies|depends_on|related_skills)\s*:\s*(.+)$")]
    private static partial Regex FrontmatterDepsRegex();

    [GeneratedRegex(@"(?i)\b(?:uses|requires|depends\s+on|built\s+on)\s+([`a-zA-Z0-9_\-,\s]{3,140}?)\s+skills?\b")]
    private static partial Regex UsesSkillsPhraseRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")]
    private static partial Regex SkillIdentifierRegex();
}

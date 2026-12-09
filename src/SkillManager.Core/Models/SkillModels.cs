namespace SkillManager.Core.Models;

public sealed class SkillRuleSection
{
    public required string Id { get; init; }
    public required string Heading { get; init; }
    public int HeadingLevel { get; init; } = 2;
    public required string Summary { get; init; }
    public required string RawBlock { get; init; }
    public bool IsEnabled { get; set; } = true;
    public int EstimatedTokens { get; init; }
}

public sealed class SkillFileItem
{
    public required string RelativePath { get; init; }
    public required string FullPath { get; init; }
    public long SizeBytes { get; init; }
    public bool IsDisabled { get; set; }
}

public enum RelationKind
{
    ExplicitDependency,
    BodyReference,
    BundleCompanion
}

public sealed class SkillRelation
{
    public required string SourceSkillKey { get; init; }
    public required string SourceSkillName { get; init; }
    public string? TargetSkillKey { get; init; }
    public required string TargetSkillName { get; init; }
    public RelationKind Kind { get; init; }
    public bool IsMissing => TargetSkillKey == null;
    public bool IsTargetActive { get; set; }

    public string KindLabel => Kind switch
    {
        RelationKind.ExplicitDependency => IsMissing ? "미설치 의존" : "명시적 의존",
        RelationKind.BodyReference => "본문 참조",
        RelationKind.BundleCompanion => "번들 패키지",
        _ => "연관"
    };
}

public sealed class SkillInfo
{
    public required string Key { get; init; }
    public required string FolderName { get; init; }
    public required string Name { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Author { get; set; } = "Unknown";
    public string Source { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();

    public SkillScope Scope { get; set; }
    public string? WorkspaceRoot { get; set; }
    public required string CanonicalPath { get; set; }
    public required string SkillFilePath { get; set; }

    public DateTime InstalledAt { get; set; }
    public DateTime LastModified { get; set; }
    public long TotalSizeBytes { get; set; }
    public int EstimatedTokens { get; set; }
    public int ActiveEstimatedTokens { get; set; }

    public bool HasOriginalBackup { get; set; }
    public string RawMarkdown { get; set; } = string.Empty;
    public List<SkillRuleSection> Rules { get; set; } = new();
    public List<SkillFileItem> Files { get; set; } = new();
    public Dictionary<string, AgentLinkState> AgentLinks { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<SkillRelation> OutgoingRelations { get; set; } = new();
    public List<SkillRelation> IncomingRelations { get; set; } = new();
    public List<SkillRelation> BundleCompanions { get; set; } = new();

    public int ActiveAgentCount => AgentLinks.Values.Count(a => a.IsEnabled);
    public int EnabledRuleCount => Rules.Count(r => r.IsEnabled);
    public bool IsCustomized => Rules.Any(r => !r.IsEnabled) || Files.Any(f => f.IsDisabled);
    public int MissingDependencyCount => OutgoingRelations.Count(r => r.IsMissing);
    public int InstalledRelationCount => OutgoingRelations.Count(r => !r.IsMissing) + IncomingRelations.Count;
}

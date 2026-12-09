namespace SkillManager.Core.Models;

public sealed record AgentDefinition(
    string Id,
    string DisplayName,
    string ShortName,
    string AccentHex,
    string[] GlobalRelativePaths,
    string[] LocalRelativePaths
);

public enum SkillScope
{
    Global,
    Local
}

public enum LinkStatus
{
    Disconnected,
    LinkedSymlink,
    LinkedJunction,
    SyncedCopy,
    DirectFolder
}

public sealed class AgentLinkState
{
    public required string AgentId { get; init; }
    public required string AgentName { get; init; }
    public required string TargetPath { get; set; }
    public LinkStatus Status { get; set; }
    public bool IsEnabled => Status != LinkStatus.Disconnected;

    public string StatusLabel => Status switch
    {
        LinkStatus.LinkedJunction => "Junction 링크",
        LinkStatus.LinkedSymlink => "Symlink 링크",
        LinkStatus.SyncedCopy => "안전 폴더 동기화",
        LinkStatus.DirectFolder => "원본 직접 위치",
        _ => "비활성"
    };
}

using System.Collections.ObjectModel;
using SkillManager.Core.Config;
using SkillManager.Core.Models;
using SkillManager.Wpf.Infrastructure;

namespace SkillManager.Wpf.ViewModels;

public sealed class AgentToggleItemViewModel : ObservableObject
{
    private readonly Action<AgentToggleItemViewModel, bool> _onToggle;
    private bool _isEnabled;
    private string _statusLabel;
    private string _targetPath;
    private bool _suppressCallback;

    public AgentToggleItemViewModel(
        AgentDefinition definition,
        AgentLinkState state,
        Action<AgentToggleItemViewModel, bool> onToggle)
    {
        Definition = definition;
        _isEnabled = state.IsEnabled;
        _statusLabel = state.StatusLabel;
        _targetPath = state.TargetPath;
        _onToggle = onToggle;
    }

    public AgentDefinition Definition { get; }
    public string AgentId => Definition.Id;
    public string DisplayName => Definition.DisplayName;
    public string ShortName => Definition.ShortName;
    public string AccentHex => Definition.AccentHex;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value) && !_suppressCallback)
            {
                _onToggle(this, value);
            }
        }
    }

    public string StatusLabel
    {
        get => _statusLabel;
        set => SetProperty(ref _statusLabel, value);
    }

    public string TargetPath
    {
        get => _targetPath;
        set => SetProperty(ref _targetPath, value);
    }

    public void SyncFromState(AgentLinkState state)
    {
        _suppressCallback = true;
        try
        {
            SetProperty(ref _isEnabled, state.IsEnabled, nameof(IsEnabled));
            StatusLabel = state.StatusLabel;
            TargetPath = state.TargetPath;
        }
        finally
        {
            _suppressCallback = false;
        }
    }
}

public sealed class RuleSectionItemViewModel : ObservableObject
{
    private readonly Action<RuleSectionItemViewModel, bool> _onToggle;
    private bool _isEnabled;
    private bool _suppressCallback;

    public RuleSectionItemViewModel(SkillRuleSection model, Action<RuleSectionItemViewModel, bool> onToggle)
    {
        Model = model;
        _isEnabled = model.IsEnabled;
        _onToggle = onToggle;
    }

    public SkillRuleSection Model { get; }
    public string Id => Model.Id;
    public string Heading => Model.Heading;
    public string Summary => Model.Summary;
    public int EstimatedTokens => Model.EstimatedTokens;
    public string TokenBadge => $"~{Model.EstimatedTokens:N0} tok";

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value) && !_suppressCallback)
            {
                _onToggle(this, value);
            }
        }
    }

    public void SetEnabledSilent(bool value)
    {
        _suppressCallback = true;
        try
        {
            SetProperty(ref _isEnabled, value, nameof(IsEnabled));
        }
        finally
        {
            _suppressCallback = false;
        }
    }
}

public sealed class SkillFileItemViewModel : ObservableObject
{
    private readonly Action<SkillFileItemViewModel, bool> _onToggle;
    private bool _isEnabled;
    private bool _suppressCallback;

    public SkillFileItemViewModel(SkillFileItem model, Action<SkillFileItemViewModel, bool> onToggle)
    {
        Model = model;
        _isEnabled = !model.IsDisabled;
        _onToggle = onToggle;
    }

    public SkillFileItem Model { get; }
    public string RelativePath => Model.RelativePath;
    public long SizeBytes => Model.SizeBytes;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value) && !_suppressCallback)
            {
                _onToggle(this, value);
            }
        }
    }

    public void SetEnabledSilent(bool value)
    {
        _suppressCallback = true;
        try
        {
            SetProperty(ref _isEnabled, value, nameof(IsEnabled));
        }
        finally
        {
            _suppressCallback = false;
        }
    }
}

public sealed class SkillRelationItemViewModel : ObservableObject
{
    private bool _isActive;

    public SkillRelationItemViewModel(string displayName, string? targetKey, RelationKind kind, bool isMissing, bool isActive)
    {
        DisplayName = displayName;
        TargetKey = targetKey;
        Kind = kind;
        IsMissing = isMissing;
        _isActive = isActive;
    }

    public string DisplayName { get; }
    public string? TargetKey { get; }
    public RelationKind Kind { get; }
    public bool IsMissing { get; }
    public bool CanJump => !IsMissing && !string.IsNullOrEmpty(TargetKey);

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string KindLabel => Kind switch
    {
        RelationKind.ExplicitDependency => IsMissing ? "필수/Uses (미설치)" : "명시적 의존",
        RelationKind.BodyReference => "본문 참조",
        RelationKind.BundleCompanion => "번들 패키지",
        _ => "연관"
    };

    public string StatusText => IsMissing ? "미설치" : (IsActive ? "활성" : "비활성");
}

public sealed class SkillItemViewModel : ObservableObject
{
    public SkillInfo Model { get; }

    public SkillItemViewModel(
        SkillInfo model,
        Action<SkillItemViewModel, AgentToggleItemViewModel, bool> onAgentToggle,
        Action<SkillItemViewModel, RuleSectionItemViewModel, bool> onRuleToggle,
        Action<SkillItemViewModel, SkillFileItemViewModel, bool> onFileToggle)
    {
        Model = model;
        AgentToggles = new ObservableCollection<AgentToggleItemViewModel>(
            AgentRegistry.Agents.Select(def =>
            {
                var state = model.AgentLinks[def.Id];
                return new AgentToggleItemViewModel(def, state, (toggleVm, enable) => onAgentToggle(this, toggleVm, enable));
            })
        );
        RuleSections = new ObservableCollection<RuleSectionItemViewModel>(
            model.Rules.Select(r => new RuleSectionItemViewModel(r, (ruleVm, enable) => onRuleToggle(this, ruleVm, enable)))
        );
        Files = new ObservableCollection<SkillFileItemViewModel>(
            model.Files.Select(f => new SkillFileItemViewModel(f, (fileVm, enable) => onFileToggle(this, fileVm, enable)))
        );
        OutgoingRelations = new ObservableCollection<SkillRelationItemViewModel>(
            model.OutgoingRelations.Select(r => new SkillRelationItemViewModel(r.TargetSkillName, r.TargetSkillKey, r.Kind, r.IsMissing, r.IsTargetActive))
        );
        IncomingRelations = new ObservableCollection<SkillRelationItemViewModel>(
            model.IncomingRelations.Select(r => new SkillRelationItemViewModel(r.SourceSkillName, r.SourceSkillKey, r.Kind, isMissing: false, r.IsTargetActive))
        );
        BundleCompanions = new ObservableCollection<SkillRelationItemViewModel>(
            model.BundleCompanions.Select(r => new SkillRelationItemViewModel(r.TargetSkillName, r.TargetSkillKey, r.Kind, isMissing: false, r.IsTargetActive))
        );
        RefreshActiveAgentChips();
    }

    public string Key => Model.Key;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string Author => Model.Author;
    public string Source => Model.Source;
    public SkillScope Scope => Model.Scope;
    public string? WorkspaceRoot => Model.WorkspaceRoot;
    public string CanonicalPath => Model.CanonicalPath;
    public string SkillFilePath => Model.SkillFilePath;
    public DateTime InstalledAt => Model.InstalledAt;
    public string InstalledAtText => Model.InstalledAt.ToString("yyyy-MM-dd HH:mm");
    public string InstalledDateShort => Model.InstalledAt.ToString("yyyy-MM-dd");
    public DateTime LastModified => Model.LastModified;
    public string LastModifiedText => Model.LastModified.ToString("yyyy-MM-dd HH:mm");
    public string DetailDatesText => $"설치: {InstalledAtText}  ·  수정: {LastModifiedText}";
    public long TotalSizeBytes => Model.TotalSizeBytes;
    public int EstimatedTokens => Model.EstimatedTokens;
    public int ActiveEstimatedTokens => Model.ActiveEstimatedTokens;
    public string TokenSummary => $"~{Model.ActiveEstimatedTokens:N0} tok";
    public bool HasOriginalBackup => Model.HasOriginalBackup;
    public bool IsActive => Model.ActiveAgentCount > 0;
    public int ActiveAgentCount => Model.ActiveAgentCount;
    public bool IsCustomized => Model.IsCustomized;
    public string RuleRatioText => $"규칙 {Model.EnabledRuleCount}/{Model.Rules.Count}";
    public string ActiveAgentsSummary => ActiveAgentNames.Count > 0 ? string.Join(", ", ActiveAgentNames) : "비활성 (보관소)";
    public string AuthorAndDate => $"{Author} · 설치 {Model.InstalledAt:yyyy-MM-dd}";

    public ObservableCollection<AgentToggleItemViewModel> AgentToggles { get; }
    public ObservableCollection<RuleSectionItemViewModel> RuleSections { get; }
    public ObservableCollection<SkillFileItemViewModel> Files { get; }
    public ObservableCollection<string> ActiveAgentNames { get; } = new();
    public ObservableCollection<SkillRelationItemViewModel> OutgoingRelations { get; }
    public ObservableCollection<SkillRelationItemViewModel> IncomingRelations { get; }
    public ObservableCollection<SkillRelationItemViewModel> BundleCompanions { get; }

    public int InstalledRelationCount => Model.InstalledRelationCount;
    public int MissingDependencyCount => Model.MissingDependencyCount;
    public bool HasRelations => InstalledRelationCount > 0;
    public bool HasMissingDependencies => MissingDependencyCount > 0;
    public bool HasOutgoingRelations => OutgoingRelations.Count > 0;
    public bool HasIncomingRelations => IncomingRelations.Count > 0;
    public bool HasBundleCompanions => BundleCompanions.Count > 0;
    public bool HasInstalledOutgoingDependencies => OutgoingRelations.Any(r => !r.IsMissing);
    public string RelatedBadgeText => $"연관 {InstalledRelationCount}";
    public string MissingBadgeText => $"누락 {MissingDependencyCount}";

    public void RefreshActiveAgentChips()
    {
        ActiveAgentNames.Clear();
        foreach (var toggle in AgentToggles.Where(t => t.IsEnabled))
        {
            ActiveAgentNames.Add(toggle.ShortName);
        }
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ActiveAgentCount));
        OnPropertyChanged(nameof(ActiveAgentsSummary));
        OnPropertyChanged(nameof(CanonicalPath));
    }

    public void NotifyMetadataChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ActiveEstimatedTokens));
        OnPropertyChanged(nameof(TokenSummary));
        OnPropertyChanged(nameof(HasOriginalBackup));
        OnPropertyChanged(nameof(IsCustomized));
        OnPropertyChanged(nameof(RuleRatioText));
        OnPropertyChanged(nameof(LastModifiedText));
    }
}

public sealed class AgentFilterItemViewModel : ObservableObject
{
    private int _count;
    private bool _isSelected;

    public required string Id { get; init; }
    public required string DisplayName { get; init; }

    public int Count
    {
        get => _count;
        set => SetProperty(ref _count, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

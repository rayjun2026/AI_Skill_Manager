using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using SkillManager.Core.Config;
using SkillManager.Core.Models;
using SkillManager.Core.Services;
using SkillManager.Wpf.Infrastructure;

namespace SkillManager.Wpf.ViewModels;

public sealed class ColorPresetItemViewModel : ObservableObject
{
    private bool _isSelected;
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string PreviewAccentHex { get; init; }
    public required string PreviewBaseHex { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly SkillLinkService _linkService;
    private readonly SkillScanner _scanner;
    private readonly SettingsStore _settingsStore;
    private readonly Action<AppSettings> _applyTheme;
    private AppSettings _settings;

    private List<SkillItemViewModel> _allSkills = new();
    private SkillItemViewModel? _selectedSkill;
    private string _searchQuery = string.Empty;
    private string _selectedScope = "All"; // All, Global, Local
    private string _selectedAgentId = "all";
    private string _selectedStatus = "All"; // All, Active, Inactive
    private string _selectedWorkspace = "전체 워크스페이스";
    private string _viewMode = "Card"; // Card, Table, Graph
    private bool _isDarkTheme = true;
    private bool _isSettingsOpen;
    private bool _useCustomColors;
    private string _customAccentHex = "#3B82F6";
    private string _customBaseHex = "#0F1117";
    private string _customSurfaceHex = "#191E2B";
    private bool _isScanning;
    private string _editorMarkdown = string.Empty;
    private bool _isEditorDirty;
    private string _statusMessage = "준비 완료";

    public MainViewModel(Action<AppSettings> applyTheme)
    {
        _applyTheme = applyTheme;
        _linkService = new SkillLinkService();
        _scanner = new SkillScanner(_linkService);
        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();

        EnsureDefaultWorkspaceDetected();

        _isDarkTheme = _settings.IsDarkTheme;
        _viewMode = _settings.PreferredViewMode is "Table" or "Graph" ? _settings.PreferredViewMode : "Card";
        _useCustomColors = _settings.UseCustomColors;
        _customAccentHex = _settings.CustomAccentHex;
        _customBaseHex = _settings.CustomBaseHex;
        _customSurfaceHex = _settings.CustomSurfaceHex;

        AgentFilters = new ObservableCollection<AgentFilterItemViewModel>
        {
            new() { Id = "all", DisplayName = "전체 에이전트", IsSelected = true }
        };
        foreach (var agent in AgentRegistry.Agents)
        {
            AgentFilters.Add(new AgentFilterItemViewModel
            {
                Id = agent.Id,
                DisplayName = agent.DisplayName
            });
        }

        ColorPresets = new ObservableCollection<ColorPresetItemViewModel>(
            ThemeEngine.Presets.Select(p => new ColorPresetItemViewModel
            {
                Id = p.Id,
                DisplayName = p.DisplayName,
                PreviewAccentHex = p.DarkAccentHex,
                PreviewBaseHex = p.DarkBaseHex,
                IsSelected = !_settings.UseCustomColors && p.Id.Equals(_settings.ColorPreset, StringComparison.OrdinalIgnoreCase)
            })
        );

        RefreshWorkspaceOptions();

        RescanCommand = new AsyncRelayCommand(RescanAsync);
        OpenSettingsCommand = new RelayCommand(() => IsSettingsOpen = true);
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        SetDarkThemeCommand = new RelayCommand<string>(mode =>
        {
            bool dark = string.Equals(mode, "Dark", StringComparison.OrdinalIgnoreCase);
            SetThemeMode(dark);
        });
        SelectColorPresetCommand = new RelayCommand<string>(SelectColorPreset);
        ResetThemeDefaultsCommand = new RelayCommand(ResetThemeDefaults);

        SelectScopeCommand = new RelayCommand<string>(scope =>
        {
            if (!string.IsNullOrEmpty(scope))
            {
                SelectedScope = scope;
            }
        });
        SelectAgentFilterCommand = new RelayCommand<string>(agentId =>
        {
            if (!string.IsNullOrEmpty(agentId))
            {
                SelectedAgentId = agentId;
            }
        });
        SelectSkillCommand = new RelayCommand<SkillItemViewModel>(skill =>
        {
            if (skill != null)
            {
                SelectedSkill = skill;
            }
        });
        SaveEditorCommand = new RelayCommand(SaveEditorMarkdown, () => SelectedSkill != null && IsEditorDirty);
        RestoreOriginalCommand = new RelayCommand(RestoreOriginalMarkdown, () => SelectedSkill != null && SelectedSkill.HasOriginalBackup);
        OpenFolderCommand = new RelayCommand(OpenSelectedSkillFolder, () => SelectedSkill != null);
        RemoveWorkspaceCommand = new RelayCommand(RemoveCurrentWorkspace, () => SelectedWorkspace != "전체 워크스페이스");
        JumpToSkillCommand = new RelayCommand<string>(JumpToSkill);
        EnableDependenciesCommand = new RelayCommand(EnableInstalledDependencies, () => SelectedSkill != null && SelectedSkill.HasInstalledOutgoingDependencies);
    }

    public event EventHandler? GraphStateChanged;

    public ObservableCollection<SkillItemViewModel> FilteredSkills { get; } = new();
    public IReadOnlyList<SkillItemViewModel> AllSkills => _allSkills;
    public ObservableCollection<AgentFilterItemViewModel> AgentFilters { get; }
    public ObservableCollection<string> WorkspaceOptions { get; } = new();
    public ObservableCollection<ColorPresetItemViewModel> ColorPresets { get; }

    public AsyncRelayCommand RescanCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }
    public RelayCommand<string> SetDarkThemeCommand { get; }
    public RelayCommand<string> SelectColorPresetCommand { get; }
    public RelayCommand ResetThemeDefaultsCommand { get; }
    public RelayCommand<string> SelectScopeCommand { get; }
    public RelayCommand<string> SelectAgentFilterCommand { get; }
    public RelayCommand<SkillItemViewModel> SelectSkillCommand { get; }
    public RelayCommand SaveEditorCommand { get; }
    public RelayCommand RestoreOriginalCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand RemoveWorkspaceCommand { get; }
    public RelayCommand<string> JumpToSkillCommand { get; }
    public RelayCommand EnableDependenciesCommand { get; }

    public SkillItemViewModel? SelectedSkill
    {
        get => _selectedSkill;
        set
        {
            if (SetProperty(ref _selectedSkill, value))
            {
                _editorMarkdown = value?.Model.RawMarkdown ?? string.Empty;
                OnPropertyChanged(nameof(EditorMarkdown));
                IsEditorDirty = false;
                SaveEditorCommand.NotifyCanExecuteChanged();
                RestoreOriginalCommand.NotifyCanExecuteChanged();
                OpenFolderCommand.NotifyCanExecuteChanged();
                EnableDependenciesCommand.NotifyCanExecuteChanged();
                GraphStateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedScope
    {
        get => _selectedScope;
        set
        {
            if (SetProperty(ref _selectedScope, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedAgentId
    {
        get => _selectedAgentId;
        set
        {
            if (SetProperty(ref _selectedAgentId, value))
            {
                foreach (var item in AgentFilters)
                {
                    item.IsSelected = item.Id == value;
                }
                ApplyFilters();
            }
        }
    }

    public string SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (SetProperty(ref _selectedStatus, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedWorkspace
    {
        get => _selectedWorkspace;
        set
        {
            if (SetProperty(ref _selectedWorkspace, value))
            {
                RemoveWorkspaceCommand.NotifyCanExecuteChanged();
                ApplyFilters();
            }
        }
    }

    public bool IsCardView
    {
        get => _viewMode == "Card";
        set { if (value) SetViewMode("Card"); }
    }

    public bool IsTableView
    {
        get => _viewMode == "Table";
        set { if (value) SetViewMode("Table"); }
    }

    public bool IsGraphView
    {
        get => _viewMode == "Graph";
        set { if (value) SetViewMode("Graph"); }
    }

    private void SetViewMode(string mode)
    {
        if (_viewMode == mode) return;
        _viewMode = mode;
        OnPropertyChanged(nameof(IsCardView));
        OnPropertyChanged(nameof(IsTableView));
        OnPropertyChanged(nameof(IsGraphView));
        _settings.PreferredViewMode = mode;
        _settingsStore.Save(_settings);
        if (mode == "Graph")
        {
            GraphStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
            {
                OnPropertyChanged(nameof(IsLightTheme));
            }
        }
    }

    public bool IsLightTheme => !_isDarkTheme;

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetProperty(ref _isSettingsOpen, value);
    }

    public bool UseCustomColors
    {
        get => _useCustomColors;
        set
        {
            if (SetProperty(ref _useCustomColors, value))
            {
                _settings.UseCustomColors = value;
                if (value)
                {
                    foreach (var p in ColorPresets) p.IsSelected = false;
                }
                else
                {
                    foreach (var p in ColorPresets)
                        p.IsSelected = p.Id.Equals(_settings.ColorPreset, StringComparison.OrdinalIgnoreCase);
                }
                SaveAndApplyTheme();
            }
        }
    }

    public string CustomAccentHex
    {
        get => _customAccentHex;
        set
        {
            if (SetProperty(ref _customAccentHex, value) && ThemeEngine.IsValidHex(value))
            {
                _settings.CustomAccentHex = NormalizeHex(value);
                if (_useCustomColors) SaveAndApplyTheme();
            }
        }
    }

    public string CustomBaseHex
    {
        get => _customBaseHex;
        set
        {
            if (SetProperty(ref _customBaseHex, value) && ThemeEngine.IsValidHex(value))
            {
                _settings.CustomBaseHex = NormalizeHex(value);
                if (_useCustomColors) SaveAndApplyTheme();
            }
        }
    }

    public string CustomSurfaceHex
    {
        get => _customSurfaceHex;
        set
        {
            if (SetProperty(ref _customSurfaceHex, value) && ThemeEngine.IsValidHex(value))
            {
                _settings.CustomSurfaceHex = NormalizeHex(value);
                if (_useCustomColors) SaveAndApplyTheme();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        set => SetProperty(ref _isScanning, value);
    }

    public string EditorMarkdown
    {
        get => _editorMarkdown;
        set
        {
            if (SetProperty(ref _editorMarkdown, value))
            {
                IsEditorDirty = SelectedSkill != null && value != SelectedSkill.Model.RawMarkdown;
            }
        }
    }

    public bool IsEditorDirty
    {
        get => _isEditorDirty;
        set
        {
            if (SetProperty(ref _isEditorDirty, value))
            {
                SaveEditorCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    // KPI Properties
    public int TotalSkillCount => _allSkills.Count;
    public int GlobalSkillCount => _allSkills.Count(s => s.Scope == SkillScope.Global);
    public int LocalSkillCount => _allSkills.Count(s => s.Scope == SkillScope.Local);
    public int TotalActiveLinks => _allSkills.Sum(s => s.ActiveAgentCount);
    public string TotalActiveTokensText => $"~{_allSkills.Where(s => s.IsActive).Sum(s => s.ActiveEstimatedTokens):N0}";
    public int CustomizedSkillCount => _allSkills.Count(s => s.IsCustomized);
    public string VaultPathDisplay => AgentRegistry.GetVaultDirectory();
    public bool HasFilteredSkills => FilteredSkills.Count > 0;

    public async Task InitializeAsync()
    {
        _applyTheme(_settings);
        await RescanAsync();
    }

    public async Task RescanAsync()
    {
        IsScanning = true;
        StatusMessage = "전역 및 로컬 프로젝트 스킬 폴더를 스캔하는 중...";
        var previousKey = SelectedSkill?.Key;

        try
        {
            var workspaces = _settings.WorkspacePaths.ToList();
            var scanned = await Task.Run(() => _scanner.ScanAll(workspaces));

            _allSkills = scanned
                .Select(s => new SkillItemViewModel(s, HandleAgentToggle, HandleRuleToggle, HandleFileToggle))
                .ToList();

            UpdateCounts();
            ApplyFilters();

            if (!string.IsNullOrEmpty(previousKey))
            {
                SelectedSkill = FilteredSkills.FirstOrDefault(s => s.Key == previousKey)
                    ?? FilteredSkills.FirstOrDefault();
            }
            else if (SelectedSkill == null)
            {
                SelectedSkill = FilteredSkills.FirstOrDefault();
            }

            StatusMessage = $"스캔 완료 — 총 {_allSkills.Count}개 스킬 감지 ({TotalActiveLinks}개 에이전트 연결 활성)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"스캔 중 오류 발생: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    public async Task AddWorkspaceAsync(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        var full = Path.GetFullPath(folderPath);
        if (!_settings.WorkspacePaths.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.WorkspacePaths.Add(full);
            _settingsStore.Save(_settings);
            RefreshWorkspaceOptions();
        }

        SelectedWorkspace = full;
        await RescanAsync();
    }

    private void SetThemeMode(bool isDark)
    {
        IsDarkTheme = isDark;
        _settings.IsDarkTheme = isDark;

        // If custom colors are active and user flips Dark/Light, adjust base/surface gently only if not custom
        if (!_useCustomColors)
        {
            var preset = ThemeEngine.Presets.FirstOrDefault(p => p.Id.Equals(_settings.ColorPreset, StringComparison.OrdinalIgnoreCase))
                ?? ThemeEngine.Presets[0];
            _customAccentHex = isDark ? preset.DarkAccentHex : preset.LightAccentHex;
            _customBaseHex = isDark ? preset.DarkBaseHex : preset.LightBaseHex;
            _customSurfaceHex = isDark ? preset.DarkSurfaceHex : preset.LightSurfaceHex;
            OnPropertyChanged(nameof(CustomAccentHex));
            OnPropertyChanged(nameof(CustomBaseHex));
            OnPropertyChanged(nameof(CustomSurfaceHex));
        }

        SaveAndApplyTheme();
        StatusMessage = isDark ? "다크 모드로 전환되었습니다." : "라이트 모드로 전환되었습니다.";
    }

    private void SelectColorPreset(string? presetId)
    {
        if (string.IsNullOrEmpty(presetId)) return;
        var preset = ThemeEngine.Presets.FirstOrDefault(p => p.Id.Equals(presetId, StringComparison.OrdinalIgnoreCase));
        if (preset == null) return;

        _settings.ColorPreset = preset.Id;
        _settings.UseCustomColors = false;
        SetProperty(ref _useCustomColors, false, nameof(UseCustomColors));

        _customAccentHex = IsDarkTheme ? preset.DarkAccentHex : preset.LightAccentHex;
        _customBaseHex = IsDarkTheme ? preset.DarkBaseHex : preset.LightBaseHex;
        _customSurfaceHex = IsDarkTheme ? preset.DarkSurfaceHex : preset.LightSurfaceHex;
        _settings.CustomAccentHex = _customAccentHex;
        _settings.CustomBaseHex = _customBaseHex;
        _settings.CustomSurfaceHex = _customSurfaceHex;
        OnPropertyChanged(nameof(CustomAccentHex));
        OnPropertyChanged(nameof(CustomBaseHex));
        OnPropertyChanged(nameof(CustomSurfaceHex));

        foreach (var item in ColorPresets)
        {
            item.IsSelected = item.Id == preset.Id;
        }

        SaveAndApplyTheme();
        StatusMessage = $"테마 색감 \"{preset.DisplayName}\" 적용됨";
    }

    private void ResetThemeDefaults()
    {
        IsDarkTheme = true;
        _settings.IsDarkTheme = true;
        SelectColorPreset("OceanBlue");
        StatusMessage = "테마가 기본 다크 / 오션 블루로 초기화되었습니다.";
    }

    private void SaveAndApplyTheme()
    {
        _settingsStore.Save(_settings);
        _applyTheme(_settings);
        GraphStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void JumpToSkill(string? skillKey)
    {
        if (string.IsNullOrEmpty(skillKey)) return;
        var target = FilteredSkills.FirstOrDefault(s => s.Key == skillKey);
        if (target == null)
        {
            target = _allSkills.FirstOrDefault(s => s.Key == skillKey);
            if (target == null) return;

            // Clear filters so the jumped skill becomes visible
            _searchQuery = string.Empty;
            _selectedScope = "All";
            _selectedAgentId = "all";
            _selectedStatus = "All";
            OnPropertyChanged(nameof(SearchQuery));
            OnPropertyChanged(nameof(SelectedScope));
            OnPropertyChanged(nameof(SelectedAgentId));
            OnPropertyChanged(nameof(SelectedStatus));
            foreach (var item in AgentFilters) item.IsSelected = item.Id == "all";
            ApplyFilters();
        }

        SelectedSkill = target;
        StatusMessage = $"연관 스킬 [{target.Name}]으로 이동했습니다.";
    }

    private void EnableInstalledDependencies()
    {
        if (SelectedSkill == null) return;
        var activeAgentIds = SelectedSkill.AgentToggles.Where(t => t.IsEnabled).Select(t => t.AgentId).ToList();
        if (activeAgentIds.Count == 0)
        {
            StatusMessage = "현재 스킬에 연결된 에이전트가 없어 의존 스킬을 동기화할 대상을 찾을 수 없습니다.";
            return;
        }

        int linkedCount = 0;
        foreach (var rel in SelectedSkill.OutgoingRelations.Where(r => !r.IsMissing && !string.IsNullOrEmpty(r.TargetKey)))
        {
            var depSkill = _allSkills.FirstOrDefault(s => s.Key == rel.TargetKey);
            if (depSkill == null) continue;

            foreach (var agentId in activeAgentIds)
            {
                var toggle = depSkill.AgentToggles.FirstOrDefault(t => t.AgentId == agentId);
                if (toggle != null && !toggle.IsEnabled)
                {
                    toggle.IsEnabled = true;
                    linkedCount++;
                }
            }
        }

        RefreshAllRelationStatuses();
        StatusMessage = linkedCount > 0
            ? $"[{SelectedSkill.Name}]의 의존 스킬 {linkedCount}개 에이전트 연결을 일괄 활성화했습니다."
            : $"[{SelectedSkill.Name}]의 모든 설치된 의존 스킬이 이미 동일 에이전트에 연결되어 있습니다.";
    }

    private void RefreshAllRelationStatuses()
    {
        var activeByKey = _allSkills.ToDictionary(s => s.Key, s => s.IsActive, StringComparer.Ordinal);
        foreach (var skill in _allSkills)
        {
            foreach (var r in skill.OutgoingRelations.Concat(skill.IncomingRelations).Concat(skill.BundleCompanions))
            {
                if (!r.IsMissing && r.TargetKey != null && activeByKey.TryGetValue(r.TargetKey, out var active))
                {
                    r.IsActive = active;
                }
            }
        }
        GraphStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string NormalizeHex(string hex)
    {
        var t = hex.Trim();
        return t.StartsWith('#') ? t.ToUpperInvariant() : "#" + t.ToUpperInvariant();
    }

    private void RemoveCurrentWorkspace()
    {
        if (SelectedWorkspace == "전체 워크스페이스") return;
        _settings.WorkspacePaths.RemoveAll(p => string.Equals(p, SelectedWorkspace, StringComparison.OrdinalIgnoreCase));
        _settingsStore.Save(_settings);
        RefreshWorkspaceOptions();
        SelectedWorkspace = "전체 워크스페이스";
        _ = RescanAsync();
    }

    private void HandleAgentToggle(SkillItemViewModel skillVm, AgentToggleItemViewModel toggleVm, bool enable)
    {
        try
        {
            if (enable)
            {
                var status = _linkService.EnableSkillForAgent(skillVm.Model, toggleVm.Definition);
                var state = skillVm.Model.AgentLinks[toggleVm.AgentId];
                state.Status = status;
                state.TargetPath = Path.Combine(
                    AgentRegistry.ResolvePrimaryAgentSkillsDir(toggleVm.Definition, skillVm.Scope, skillVm.WorkspaceRoot),
                    skillVm.Model.FolderName);
                toggleVm.SyncFromState(state);
                StatusMessage = $"[{skillVm.Name}] → {toggleVm.DisplayName} 연결됨 ({state.StatusLabel})";
            }
            else
            {
                var newCanonical = _linkService.DisableSkillForAgent(skillVm.Model, toggleVm.Definition);
                var state = skillVm.Model.AgentLinks[toggleVm.AgentId];
                state.Status = LinkStatus.Disconnected;
                toggleVm.SyncFromState(state);
                StatusMessage = $"[{skillVm.Name}] ← {toggleVm.DisplayName} 연결 해제됨 (원본 안전 보관: {Path.GetFileName(newCanonical)})";
            }

            skillVm.RefreshActiveAgentChips();
            RefreshAllRelationStatuses();
            UpdateCounts();
        }
        catch (Exception ex)
        {
            toggleVm.SyncFromState(skillVm.Model.AgentLinks[toggleVm.AgentId]);
            StatusMessage = $"에이전트 연결 변경 실패: {ex.Message}";
        }
    }

    private void HandleRuleToggle(SkillItemViewModel skillVm, RuleSectionItemViewModel ruleVm, bool enable)
    {
        try
        {
            var updatedMd = SkillMarkdownParser.ToggleRuleSection(skillVm.Model.RawMarkdown, ruleVm.Id, enable);
            _linkService.SaveSkillMarkdown(skillVm.Model, updatedMd);

            ReloadSkillMarkdownInMemory(skillVm, updatedMd);
            StatusMessage = enable
                ? $"규칙 \"{ruleVm.Heading}\" 활성화됨"
                : $"규칙 \"{ruleVm.Heading}\" 비활성화됨 (~{ruleVm.EstimatedTokens:N0} 토큰 절약, 원본 백업됨)";
        }
        catch (Exception ex)
        {
            ruleVm.SetEnabledSilent(!enable);
            StatusMessage = $"규칙 토글 저장 실패: {ex.Message}";
        }
    }

    private void HandleFileToggle(SkillItemViewModel skillVm, SkillFileItemViewModel fileVm, bool enable)
    {
        try
        {
            _linkService.ToggleAuxiliaryFile(skillVm.Model, fileVm.Model, enable);
            StatusMessage = enable
                ? $"하위 파일 \"{fileVm.RelativePath}\" 활성화됨"
                : $"하위 파일 \"{fileVm.RelativePath}\" 비활성화됨 (.disabled 처리)";
            _ = RescanAsync();
        }
        catch (Exception ex)
        {
            fileVm.SetEnabledSilent(!enable);
            StatusMessage = $"파일 상태 변경 실패: {ex.Message}";
        }
    }

    private void SaveEditorMarkdown()
    {
        if (SelectedSkill == null) return;
        try
        {
            _linkService.SaveSkillMarkdown(SelectedSkill.Model, EditorMarkdown);
            ReloadSkillMarkdownInMemory(SelectedSkill, EditorMarkdown);
            IsEditorDirty = false;
            StatusMessage = $"[{SelectedSkill.Name}] SKILL.md 저장 완료 (최초 원본은 안전하게 백업됨)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"저장 실패: {ex.Message}";
        }
    }

    private void RestoreOriginalMarkdown()
    {
        if (SelectedSkill == null) return;
        try
        {
            if (_linkService.RestoreOriginalMarkdown(SelectedSkill.Model))
            {
                var restored = File.ReadAllText(SelectedSkill.Model.SkillFilePath);
                ReloadSkillMarkdownInMemory(SelectedSkill, restored);
                IsEditorDirty = false;
                StatusMessage = $"[{SelectedSkill.Name}] 원본 SKILL.md로 복원되었습니다.";
            }
            else
            {
                StatusMessage = "복원할 원본 백업이 없습니다.";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"원본 복원 실패: {ex.Message}";
        }
    }

    private void ReloadSkillMarkdownInMemory(SkillItemViewModel skillVm, string updatedMd)
    {
        var parsed = SkillMarkdownParser.Parse(updatedMd, skillVm.Model.FolderName);
        skillVm.Model.RawMarkdown = updatedMd;
        skillVm.Model.Name = parsed.Name;
        skillVm.Model.Description = parsed.Description;
        skillVm.Model.EstimatedTokens = parsed.TotalTokens;
        skillVm.Model.ActiveEstimatedTokens = parsed.ActiveTokens;
        skillVm.Model.HasOriginalBackup = _linkService.HasOriginalBackup(skillVm.Model.CanonicalPath);
        skillVm.Model.LastModified = DateTime.Now;
        skillVm.Model.Rules = parsed.Rules;

        skillVm.RuleSections.Clear();
        foreach (var r in parsed.Rules)
        {
            skillVm.RuleSections.Add(new RuleSectionItemViewModel(r, (rv, en) => HandleRuleToggle(skillVm, rv, en)));
        }

        if (SelectedSkill == skillVm)
        {
            _editorMarkdown = updatedMd;
            OnPropertyChanged(nameof(EditorMarkdown));
            RestoreOriginalCommand.NotifyCanExecuteChanged();
        }

        skillVm.NotifyMetadataChanged();
        UpdateCounts();
    }

    private void OpenSelectedSkillFolder()
    {
        if (SelectedSkill == null || !Directory.Exists(SelectedSkill.CanonicalPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = SelectedSkill.CanonicalPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"폴더 열기 실패: {ex.Message}";
        }
    }

    private void ApplyFilters()
    {
        var query = _searchQuery.Trim();
        var filtered = _allSkills.Where(s =>
        {
            if (_selectedScope == "Global" && s.Scope != SkillScope.Global) return false;
            if (_selectedScope == "Local" && s.Scope != SkillScope.Local) return false;

            if (_selectedWorkspace != "전체 워크스페이스" && s.Scope == SkillScope.Local)
            {
                if (!string.Equals(s.WorkspaceRoot, _selectedWorkspace, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (_selectedAgentId != "all")
            {
                if (!s.Model.AgentLinks.TryGetValue(_selectedAgentId, out var link) || !link.IsEnabled)
                {
                    return false;
                }
            }

            if (_selectedStatus == "Active" && !s.IsActive) return false;
            if (_selectedStatus == "Inactive" && s.IsActive) return false;

            if (!string.IsNullOrEmpty(query))
            {
                bool match = s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.Source.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.Model.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
                if (!match) return false;
            }

            return true;
        }).ToList();

        FilteredSkills.Clear();
        foreach (var item in filtered)
        {
            FilteredSkills.Add(item);
        }

        OnPropertyChanged(nameof(HasFilteredSkills));

        if (SelectedSkill != null && !FilteredSkills.Contains(SelectedSkill))
        {
            SelectedSkill = FilteredSkills.FirstOrDefault();
        }

        GraphStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateCounts()
    {
        foreach (var filter in AgentFilters)
        {
            filter.Count = filter.Id == "all"
                ? _allSkills.Count
                : _allSkills.Count(s => s.Model.AgentLinks.TryGetValue(filter.Id, out var l) && l.IsEnabled);
        }

        OnPropertyChanged(nameof(TotalSkillCount));
        OnPropertyChanged(nameof(GlobalSkillCount));
        OnPropertyChanged(nameof(LocalSkillCount));
        OnPropertyChanged(nameof(TotalActiveLinks));
        OnPropertyChanged(nameof(TotalActiveTokensText));
        OnPropertyChanged(nameof(CustomizedSkillCount));
    }

    private void RefreshWorkspaceOptions()
    {
        WorkspaceOptions.Clear();
        WorkspaceOptions.Add("전체 워크스페이스");
        foreach (var ws in _settings.WorkspacePaths)
        {
            WorkspaceOptions.Add(ws);
        }
    }

    private void EnsureDefaultWorkspaceDetected()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (int i = 0; i < 6 && dir != null; i++)
        {
            bool hasSkills = AgentRegistry.Agents.Any(a =>
                a.LocalRelativePaths.Any(rel => Directory.Exists(Path.Combine(dir.FullName, rel))));
            if (hasSkills)
            {
                if (!_settings.WorkspacePaths.Any(p => string.Equals(p, dir.FullName, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.WorkspacePaths.Add(dir.FullName);
                    _settingsStore.Save(_settings);
                }
                break;
            }
            dir = dir.Parent;
        }
    }
}

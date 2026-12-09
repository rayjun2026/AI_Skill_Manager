using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using SkillManager.Wpf.ViewModels;

namespace SkillManager.Wpf;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.GraphStateChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() => RelationGraph.UpdateGraph(_viewModel.FilteredSkills, _viewModel.AllSkills, _viewModel.SelectedSkill));
        };
        RelationGraph.NodeSelected += skill => _viewModel.JumpToSkillCommand.Execute(skill.Key);
    }

    private async void OnAddWorkspaceClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "스킬이 포함된 로컬 프로젝트 폴더 선택",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            await _viewModel.AddWorkspaceAsync(dialog.FolderName);
        }
    }

    private void OnSettingsBackdropClick(object sender, MouseButtonEventArgs e)
    {
        _viewModel.IsSettingsOpen = false;
    }
}

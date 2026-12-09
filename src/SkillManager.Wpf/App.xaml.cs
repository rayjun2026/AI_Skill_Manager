using System.IO;
using System.Windows;
using System.Windows.Threading;
using SkillManager.Core.Models;
using SkillManager.Wpf.Infrastructure;
using SkillManager.Wpf.ViewModels;

namespace SkillManager.Wpf;

public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(Path.GetTempPath(), "ai-skill-manager-crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                WriteCrashLog(ex);
            }
        };

        try
        {
            var viewModel = new MainViewModel(ApplyTheme);
            var window = new MainWindow(viewModel);
            MainWindow = window;
            window.Show();
            _ = viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex);
            MessageBox.Show(
                $"앱 시작 중 오류가 발생했습니다:\n{ex.Message}\n\n로그: {CrashLogPath}",
                "AI Skill Manager",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    public void ApplyTheme(AppSettings settings)
    {
        ThemeEngine.Apply(Resources, settings);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);
        MessageBox.Show(
            $"예기치 않은 오류가 발생했습니다:\n{e.Exception.Message}\n\n로그: {CrashLogPath}",
            "AI Skill Manager",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void WriteCrashLog(Exception ex)
    {
        try
        {
            File.WriteAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n{ex}\n");
        }
        catch
        {
            // Ignore logging failures
        }
    }
}

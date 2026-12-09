namespace SkillManager.Core.Models;

public sealed class AppSettings
{
    public List<string> WorkspacePaths { get; set; } = new();
    public bool IsDarkTheme { get; set; } = true;
    public string PreferredViewMode { get; set; } = "Card";

    // UI Color Customization
    public string ColorPreset { get; set; } = "OceanBlue"; // OceanBlue, Emerald, Violet, Amber, Rose, Custom
    public bool UseCustomColors { get; set; } = false;
    public string CustomAccentHex { get; set; } = "#3B82F6";
    public string CustomBaseHex { get; set; } = "#0F1117";
    public string CustomSurfaceHex { get; set; } = "#191E2B";
}

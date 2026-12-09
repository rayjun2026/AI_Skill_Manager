using System.Windows;
using System.Windows.Media;
using SkillManager.Core.Models;

namespace SkillManager.Wpf.Infrastructure;

public sealed record ColorPresetOption(
    string Id,
    string DisplayName,
    string DarkAccentHex,
    string LightAccentHex,
    string DarkBaseHex,
    string DarkSurfaceHex,
    string LightBaseHex,
    string LightSurfaceHex
);

public static class ThemeEngine
{
    public static IReadOnlyList<ColorPresetOption> Presets { get; } =
    [
        new("OceanBlue", "오션 블루", "#3B82F6", "#2563EB", "#0F1117", "#191E2B", "#F4F6FA", "#FFFFFF"),
        new("Emerald", "에메랄드 민트", "#10B981", "#059669", "#0D1412", "#15211E", "#F2F8F6", "#FFFFFF"),
        new("Violet", "바이올렛", "#8B5CF6", "#7C3AED", "#110F1A", "#1B1829", "#F6F4FB", "#FFFFFF"),
        new("Amber", "웜 앰버", "#F59E0B", "#D97706", "#14110D", "#201B14", "#FAF7F2", "#FFFFFF"),
        new("Rose", "로즈 코랄", "#F43F5E", "#E11D48", "#160F13", "#23171E", "#FBF4F6", "#FFFFFF"),
        new("NordicSlate", "노르딕 슬레이트", "#38BDF8", "#0284C7", "#0F172A", "#1E293B", "#F1F5F9", "#FFFFFF")
    ];

    public static void Apply(ResourceDictionary appResources, AppSettings settings)
    {
        var isDark = settings.IsDarkTheme;
        var baseUri = new Uri(isDark ? "Themes/ColorsDark.xaml" : "Themes/ColorsLight.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = baseUri };

        var preset = Presets.FirstOrDefault(p => p.Id.Equals(settings.ColorPreset, StringComparison.OrdinalIgnoreCase))
            ?? Presets[0];

        Color accent;
        Color bgBase;
        Color bgSurface;

        if (settings.UseCustomColors)
        {
            accent = TryParseColor(settings.CustomAccentHex) ?? ParseColor(isDark ? preset.DarkAccentHex : preset.LightAccentHex);
            bgBase = TryParseColor(settings.CustomBaseHex) ?? ParseColor(isDark ? preset.DarkBaseHex : preset.LightBaseHex);
            bgSurface = TryParseColor(settings.CustomSurfaceHex) ?? ParseColor(isDark ? preset.DarkSurfaceHex : preset.LightSurfaceHex);
        }
        else
        {
            accent = ParseColor(isDark ? preset.DarkAccentHex : preset.LightAccentHex);
            bgBase = ParseColor(isDark ? preset.DarkBaseHex : preset.LightBaseHex);
            bgSurface = ParseColor(isDark ? preset.DarkSurfaceHex : preset.LightSurfaceHex);
        }

        // Compute harmonious derived tokens from base, surface, and accent
        var effectiveDark = RelativeLuminance(bgBase) < 0.45;
        var bgSidebar = effectiveDark ? Blend(bgBase, bgSurface, 0.45) : bgSurface;
        var bgElevated = effectiveDark ? Lighten(bgSurface, 0.05) : Darken(bgSurface, 0.03);
        var bgHover = effectiveDark ? Lighten(bgSurface, 0.10) : Darken(bgSurface, 0.06);
        var bgSelected = effectiveDark ? Blend(bgSurface, accent, 0.24) : Blend(bgSurface, accent, 0.15);
        var accentHover = effectiveDark ? Darken(accent, 0.12) : Darken(accent, 0.14);
        var accentFg = RelativeLuminance(accent) > 0.55 ? Color.FromRgb(15, 23, 42) : Colors.White;
        var borderSubtle = effectiveDark ? Lighten(bgSurface, 0.12) : Darken(bgBase, 0.10);
        var borderStrong = effectiveDark ? Lighten(bgSurface, 0.22) : Darken(bgBase, 0.18);

        SetBrush(dict, "BgBaseBrush", bgBase);
        SetBrush(dict, "BgSidebarBrush", bgSidebar);
        SetBrush(dict, "BgSurfaceBrush", bgSurface);
        SetBrush(dict, "BgElevatedBrush", bgElevated);
        SetBrush(dict, "BgHoverBrush", bgHover);
        SetBrush(dict, "BgSelectedBrush", bgSelected);
        SetBrush(dict, "BorderSubtleBrush", borderSubtle);
        SetBrush(dict, "BorderStrongBrush", borderStrong);
        SetBrush(dict, "AccentPrimaryBrush", accent);
        SetBrush(dict, "AccentHoverBrush", accentHover);
        SetBrush(dict, "AccentForegroundBrush", accentFg);

        // Ensure high-contrast text tokens match actual base luminance even in custom mode
        SetBrush(dict, "TextPrimaryBrush", effectiveDark ? ParseColor("#F1F5F9") : ParseColor("#0F172A"));
        SetBrush(dict, "TextSecondaryBrush", effectiveDark ? ParseColor("#B6C2D6") : ParseColor("#334155"));
        SetBrush(dict, "TextMutedBrush", effectiveDark ? ParseColor("#8896AE") : ParseColor("#64748B"));

        var merged = appResources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = dict;
        }
        else
        {
            merged.Add(dict);
        }
    }

    public static bool IsValidHex(string? hex) => TryParseColor(hex).HasValue;

    public static Color? TryParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var trimmed = hex.Trim();
        if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
        if (trimmed.Length != 7) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(trimmed);
        }
        catch
        {
            return null;
        }
    }

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static void SetBrush(ResourceDictionary dict, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        dict[key] = brush;
    }

    private static Color Blend(Color a, Color b, double ratio)
    {
        byte r = (byte)Math.Clamp(a.R * (1 - ratio) + b.R * ratio, 0, 255);
        byte g = (byte)Math.Clamp(a.G * (1 - ratio) + b.G * ratio, 0, 255);
        byte bl = (byte)Math.Clamp(a.B * (1 - ratio) + b.B * ratio, 0, 255);
        return Color.FromRgb(r, g, bl);
    }

    private static Color Lighten(Color c, double amount) => Blend(c, Colors.White, amount);
    private static Color Darken(Color c, double amount) => Blend(c, Colors.Black, amount);

    private static double RelativeLuminance(Color c)
    {
        static double Linear(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}

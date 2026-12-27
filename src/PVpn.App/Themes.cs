using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PVpn.App;

public sealed record PalettePreset(
    string Key,
    string Title,
    Color Accent,
    Color Accent2,
    Color Bg,
    Color Side,
    Color Surface,
    Color Surface2,
    Color Surface3,
    Color Line,
    Color Up,
    Color OnAccent);

/// <summary>
/// Оформление Obsidian Monochrome Liquid Glass: строго Dark / Light / System (AppsUseLightTheme) + опциональный
/// сезонный зимний режим. Стили (Theme.xaml) читают цвета через StaticResource при создании окна, поэтому при смене
/// темы Theme.xaml загружается заново, а MainWindow переоткрывается.
/// </summary>
public static class Themes
{
    public const string DarkMode = "dark";
    public const string LightMode = "light";
    public const string SystemMode = "system";

    private const string Component = "pack://application:,,,/CupOfTea;component/";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static readonly string[] Ours = ["Palette.xaml", "LightPalette.xaml", "WinterTheme.xaml", "Theme.xaml"];
    private static ResourceDictionary? dynamicOverlay;

    /// <summary>Сохранено для обратной совместимости со старыми настройками и биндингами.</summary>
    public static IReadOnlyList<PalettePreset> Presets { get; } =
    [
        new("mono", "Монохром",
            Rgb(0xF5, 0xF5, 0xF5), Rgb(0xB3, 0xB3, 0xB3),
            Rgb(0x06, 0x06, 0x06), Rgb(0x06, 0x06, 0x06), Rgb(0x17, 0x17, 0x17),
            Rgb(0x19, 0x19, 0x19), Rgb(0x24, 0x24, 0x24), Rgb(0x24, 0x24, 0x24),
            Rgb(0xA3, 0xA3, 0xA3), Rgb(0x06, 0x06, 0x06)),
        new("mint", "Мята",
            Rgb(0x34, 0xD3, 0x99), Rgb(0xA3, 0xE6, 0x35),
            Rgb(0x08, 0x0A, 0x09), Rgb(0x0C, 0x0F, 0x0D), Rgb(0x11, 0x15, 0x13),
            Rgb(0x17, 0x1D, 0x1A), Rgb(0x20, 0x28, 0x24), Rgb(0x1E, 0x26, 0x22),
            Rgb(0x7A, 0xA7, 0xFF), Rgb(0x08, 0x10, 0x0B)),
        new("ocean", "Океан",
            Rgb(0x38, 0xBD, 0xF8), Rgb(0x81, 0x8C, 0xF8),
            Rgb(0x07, 0x0A, 0x0F), Rgb(0x0B, 0x0F, 0x17), Rgb(0x10, 0x16, 0x20),
            Rgb(0x16, 0x1F, 0x2D), Rgb(0x1F, 0x2B, 0x3D), Rgb(0x1C, 0x27, 0x36),
            Rgb(0xA5, 0xB4, 0xFC), Rgb(0x06, 0x10, 0x18)),
        new("amber", "Янтарный чай",
            Rgb(0xF5, 0x9E, 0x0B), Rgb(0xFB, 0x92, 0x3C),
            Rgb(0x0B, 0x09, 0x07), Rgb(0x10, 0x0D, 0x0A), Rgb(0x16, 0x12, 0x0E),
            Rgb(0x1F, 0x19, 0x13), Rgb(0x2A, 0x22, 0x1A), Rgb(0x29, 0x21, 0x1A),
            Rgb(0xFC, 0xD3, 0x4D), Rgb(0x16, 0x0D, 0x04)),
        new("violet", "Аметист",
            Rgb(0xA7, 0x8B, 0xFA), Rgb(0xF4, 0x72, 0xB6),
            Rgb(0x09, 0x08, 0x0E), Rgb(0x0E, 0x0C, 0x16), Rgb(0x14, 0x11, 0x1F),
            Rgb(0x1C, 0x18, 0x2B), Rgb(0x26, 0x20, 0x3A), Rgb(0x24, 0x1F, 0x36),
            Rgb(0x67, 0xE8, 0xF9), Rgb(0x12, 0x0A, 0x1E)),
        new("crimson", "Рубин",
            Rgb(0xFB, 0x71, 0x85), Rgb(0xF4, 0x3F, 0x5E),
            Rgb(0x0C, 0x08, 0x09), Rgb(0x12, 0x0C, 0x0E), Rgb(0x18, 0x10, 0x13),
            Rgb(0x22, 0x16, 0x1B), Rgb(0x2E, 0x1E, 0x24), Rgb(0x2C, 0x1D, 0x22),
            Rgb(0xFD, 0xA4, 0xAF), Rgb(0x1A, 0x06, 0x0B)),
    ];

    /// <summary>Какое оформление сейчас загружено (null — ещё никакое не применялось).</summary>
    public static bool? Winter { get; private set; }
    public static bool? IsLight { get; private set; }
    public static string? ThemeMode { get; private set; }
    public static string? PaletteKey { get; private set; }

    public static string NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        LightMode => LightMode,
        SystemMode => SystemMode,
        _ => DarkMode,
    };

    public static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool ResolveIsLight(string? mode) => NormalizeMode(mode) switch
    {
        LightMode => true,
        SystemMode => IsSystemLightTheme(),
        _ => false,
    };

    public static PalettePreset FindPreset(string? key) =>
        Presets.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];

    public static void Apply(Application app, bool winter, string? paletteKey = null) =>
        Apply(app, DarkMode, winter, paletteKey);

    public static void Apply(Application app, string? themeMode, bool winter, string? paletteKey = null)
    {
        var normalizedMode = NormalizeMode(themeMode);
        var isLight = ResolveIsLight(normalizedMode);
        var resolvedPalette = FindPreset(paletteKey).Key;
        if (IsLight == isLight && Winter == winter && ThemeMode == normalizedMode)
            return;

        // 1. Сначала применяем базовую тему WPF-UI (без Mica/Acrylic и без системного цветного акцента).
        ApplicationThemeManager.Apply(
            isLight ? ApplicationTheme.Light : ApplicationTheme.Dark,
            WindowBackdropType.None,
            updateAccent: false);

        // 2. Затем удаляем наши словари и вставляем их в конец, чтобы канонические токены и стили всегда побеждали.
        var dictionaries = app.Resources.MergedDictionaries;
        for (var i = dictionaries.Count - 1; i >= 0; i--)
        {
            var isDynamic = ReferenceEquals(dictionaries[i], dynamicOverlay);
            var isOurFile = dictionaries[i].Source is { } s && Ours.Any(name => s.OriginalString.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (isDynamic || isOurFile)
                dictionaries.RemoveAt(i);
        }
        dynamicOverlay = null;

        var at = dictionaries.Count;
        // Всегда начинаем с базового Palette.xaml (Dark), чтобы все ключи гарантированно существовали.
        InsertFile(dictionaries, ref at, "Palette.xaml");
        if (isLight)
        {
            InsertFile(dictionaries, ref at, "LightPalette.xaml");
            if (winter)
            {
                dynamicOverlay = BuildLightWinterOverlay();
                dictionaries.Insert(at++, dynamicOverlay);
            }
        }
        else if (winter)
        {
            InsertFile(dictionaries, ref at, "WinterTheme.xaml");
        }
        InsertFile(dictionaries, ref at, "Theme.xaml");

        // 3. Синхронизируем семантические кисти и строго монохромный акцент WPF-UI.
        StatusBrushes.ApplyTheme(isLight);
        if (isLight)
        {
            ApplicationAccentColorManager.Apply(
                Rgb(0x17, 0x17, 0x17),
                Rgb(0x26, 0x26, 0x26),
                Rgb(0x3B, 0x3B, 0x3B),
                Rgb(0x52, 0x52, 0x52));
        }
        else
        {
            ApplicationAccentColorManager.Apply(
                Rgb(0xF5, 0xF5, 0xF5),
                Rgb(0xDC, 0xDC, 0xDC),
                Rgb(0xE5, 0xE5, 0xE5),
                Rgb(0xB3, 0xB3, 0xB3));
        }

        IsLight = isLight;
        Winter = winter;
        ThemeMode = normalizedMode;
        PaletteKey = resolvedPalette;
    }

    private static void InsertFile(IList<ResourceDictionary> dictionaries, ref int at, string fileName)
    {
        var dictionary = new ResourceDictionary();
        dictionaries.Insert(at++, dictionary);
        dictionary.Source = new Uri(Component + fileName);
    }

    /// <summary>Деликатный морозный оттенок для светлой темы зимой: сохраняет высокую контрастность и светлый фон.</summary>
    private static ResourceDictionary BuildLightWinterOverlay()
    {
        var d = new ResourceDictionary();
        d["BgPaperBrush"] = FreezeBrush(Rgb(0xF1, 0xF5, 0xF9));
        d["Bg"] = FreezeBrush(Rgb(0xF1, 0xF5, 0xF9));
        d["Side"] = FreezeBrush(Rgb(0xF1, 0xF5, 0xF9));
        d["BgRecessedBrush"] = FreezeBrush(Rgb(0xE8, 0xEE, 0xF5));
        d["BgSurfaceElevatedBrush"] = FreezeBrush(Rgb(0xE8, 0xEE, 0xF5));
        d["Surface3"] = FreezeBrush(Rgb(0xE8, 0xEE, 0xF5));
        d["BorderGlassBrush"] = FreezeBrush(Color.FromArgb(0x16, 0x14, 0x23, 0x34));
        d["Line"] = FreezeBrush(Color.FromArgb(0x16, 0x14, 0x23, 0x34));

        var glow = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.42),
            GradientOrigin = new Point(0.5, 0.42),
            RadiusX = 0.62,
            RadiusY = 0.62,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x14, 0x0E, 0xA5, 0xE9), 0),
                new GradientStop(Color.FromArgb(0x06, 0x0E, 0xA5, 0xE9), 0.52),
                new GradientStop(Color.FromArgb(0x00, 0x0E, 0xA5, 0xE9), 1),
            },
        };
        glow.Freeze();
        d["HeroGlowOff"] = glow;
        return d;
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static SolidColorBrush FreezeBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

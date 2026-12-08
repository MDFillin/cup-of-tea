using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Wpf.Ui.Appearance;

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
/// Оформление: обычная выбранная палитра или зимняя тема поверх неё. Цвета — в Palette.xaml + динамический
/// словарь выбранной палитры (или WinterTheme.xaml зимой); стили (Theme.xaml) берут цвета через StaticResource
/// при создании, поэтому Theme.xaml загружается заново, и оформление меняется для окон, созданных после <see cref="Apply"/>.
/// </summary>
public static class Themes
{
    private const string Component = "pack://application:,,,/CupOfTea;component/";
    private static readonly string[] Ours = ["Palette.xaml", "WinterTheme.xaml", "Theme.xaml"];
    private static ResourceDictionary? dynamicPalette;

    public static IReadOnlyList<PalettePreset> Presets { get; } =
    [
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
        new("mono", "Графит",
            Rgb(0xE4, 0xE4, 0xE7), Rgb(0xA1, 0xA1, 0xAA),
            Rgb(0x09, 0x09, 0x0B), Rgb(0x0E, 0x0E, 0x11), Rgb(0x14, 0x14, 0x18),
            Rgb(0x1C, 0x1C, 0x22), Rgb(0x27, 0x27, 0x2F), Rgb(0x24, 0x24, 0x2B),
            Rgb(0x93, 0xC5, 0xFD), Rgb(0x09, 0x09, 0x0B)),
    ];

    /// <summary>Какое оформление сейчас загружено (null — ещё никакое не применялось).</summary>
    public static bool? Winter { get; private set; }
    public static string? PaletteKey { get; private set; }

    public static PalettePreset FindPreset(string? key) =>
        Presets.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];

    public static void Apply(Application app, bool winter, string? paletteKey = null)
    {
        var preset = FindPreset(paletteKey);
        if (Winter == winter && PaletteKey == preset.Key)
            return;

        var dictionaries = app.Resources.MergedDictionaries;
        var at = dictionaries.Count;
        for (var i = dictionaries.Count - 1; i >= 0; i--)
        {
            var isDynamic = ReferenceEquals(dictionaries[i], dynamicPalette);
            var isOurFile = dictionaries[i].Source is { } s && Ours.Any(name => s.OriginalString.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (isDynamic || isOurFile)
            {
                dictionaries.RemoveAt(i);
                at = i;
            }
        }
        dynamicPalette = null;

        // Словарь сначала встаёт на место, потом загружается: так StaticResource в Theme.xaml находит цвета палитры.
        InsertFile(dictionaries, ref at, "Palette.xaml");
        if (winter)
        {
            InsertFile(dictionaries, ref at, "WinterTheme.xaml");
        }
        else
        {
            dynamicPalette = BuildPaletteDictionary(preset);
            dictionaries.Insert(at++, dynamicPalette);
        }
        InsertFile(dictionaries, ref at, "Theme.xaml");

        var accent = (Color)app.FindResource("AccentColor");
        StatusBrushes.Apply(accent);

        if (winter)
        {
            ApplicationAccentColorManager.Apply(accent, Rgb(0x2A, 0x9F, 0xD0), accent, Rgb(0x9E, 0xE0, 0xFA));
        }
        else
        {
            ApplicationAccentColorManager.Apply(
                preset.Accent,
                Blend(preset.Accent, Rgb(0x00, 0x00, 0x00), 0.15),
                preset.Accent,
                preset.Accent2);
        }

        Winter = winter;
        PaletteKey = preset.Key;
    }

    private static void InsertFile(IList<ResourceDictionary> dictionaries, ref int at, string fileName)
    {
        var dictionary = new ResourceDictionary();
        dictionaries.Insert(at++, dictionary);
        dictionary.Source = new Uri(Component + fileName);
    }

    private static ResourceDictionary BuildPaletteDictionary(PalettePreset p)
    {
        var d = new ResourceDictionary();
        d["AccentColor"] = p.Accent;
        d["Bg"] = FreezeBrush(p.Bg);
        d["Side"] = FreezeBrush(p.Side);
        d["Surface"] = FreezeBrush(p.Surface);
        d["Surface2"] = FreezeBrush(p.Surface2);
        d["Surface3"] = FreezeBrush(p.Surface3);
        d["Line"] = FreezeBrush(p.Line);
        d["Accent"] = FreezeBrush(p.Accent);
        d["AccentSoft"] = FreezeBrush(Color.FromArgb(0x20, p.Accent.R, p.Accent.G, p.Accent.B));
        d["AccentBorder"] = FreezeBrush(Color.FromArgb(0x60, p.Accent.R, p.Accent.G, p.Accent.B));
        d["HeroCardBg"] = FreezeGradientVertical(Blend(p.Surface2, p.Accent, 0.06), p.Surface);
        d["Up"] = FreezeBrush(p.Up);
        d["OnAccent"] = FreezeBrush(p.OnAccent);
        d["AccentGradient"] = FreezeGradient(p.Accent, p.Accent2);
        d["RingOn1"] = FreezeBrush(Color.FromArgb(0x33, p.Accent.R, p.Accent.G, p.Accent.B));
        d["RingOn2"] = FreezeBrush(Color.FromArgb(0x77, p.Accent2.R, p.Accent2.G, p.Accent2.B));
        d["HeroOff"] = FreezeGradient(p.Surface3, p.Surface);
        d["HeroOn"] = FreezeGradient(p.Accent2, p.Accent, Blend(p.Accent, Rgb(0x00, 0x00, 0x00), 0.28));
        var glow = new DropShadowEffect { Color = p.Accent, BlurRadius = 56, ShadowDepth = 0, Opacity = 0.45 };
        glow.Freeze();
        d["HeroOnGlow"] = glow;
        return d;
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255),
        (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255),
        (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));

    private static SolidColorBrush FreezeBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush FreezeGradient(Color c1, Color c2)
    {
        var g = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1));
        g.Freeze();
        return g;
    }

    private static LinearGradientBrush FreezeGradientVertical(Color c1, Color c2)
    {
        var g = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(0, 1));
        g.Freeze();
        return g;
    }

    private static LinearGradientBrush FreezeGradient(Color c1, Color c2, Color c3)
    {
        var g = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(c1, 0),
                new GradientStop(c2, 0.55),
                new GradientStop(c3, 1),
            },
        };
        g.Freeze();
        return g;
    }
}

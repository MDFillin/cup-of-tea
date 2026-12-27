using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PVpn.Core.Diagnostics;
using PVpn.Core.Profiles;

namespace PVpn.App;

/// <summary>Сервер в списке: профиль и результат последней проверки задержки.</summary>
public sealed partial class ProfileItem(Profile profile, string? subscription = null, int order = 0, bool isAuto = false) : ObservableObject
{
    public Profile Profile { get; } = profile;

    /// <summary>Автовыбор из серверов группы по ссылкам (см. MainViewModel.Auto): всегда первый в группе.</summary>
    public bool IsAuto { get; } = isAuto;

    /// <summary>Обычный прокси (SOCKS5/HTTP/HTTPS) — живёт на отдельной вкладке «Прокси».</summary>
    public bool IsProxy => Profile is ProxyProfile;

    /// <summary>Для сортировки: автовыбор выше остальных серверов группы.</summary>
    public int SortTop => IsAuto ? 0 : 1;

    /// <summary>Имя без флага-эмодзи: Windows рисует флаги буквами («NL»).</summary>
    public string Name => ProfileData.PlainName(Profile.Name) is { Length: > 0 } plain ? plain : Profile.Name;
    public string Details => IsAuto && Profile is XrayConfigProfile auto
        ? $"Лучший по пингу из {auto.ServerCount} серверов группы"
        : Profile is XrayConfigProfile { Description: { } d }
        ? $"{Profile.ProtocolLabel} · {Flags.Strip(d)}"
        : Profile is ProxyProfile px
        ? $"{px.ProtocolLabel} · {px.Host}:{px.Port}" + (!string.IsNullOrEmpty(px.Username) || !string.IsNullOrEmpty(px.Password) ? " · с авторизацией" : "")
        : $"{Profile.ProtocolLabel} · {Profile.Host}:{Profile.Port}";

    /// <summary>Имя как в подписке, с флагами (их рисует <see cref="FlagText"/> картинками).</summary>
    public string DisplayName => Profile.Name.Trim();

    /// <summary>Группа в списке: имя подписки, «Прокси» или «Свои» (добавленные вручную).</summary>
    public string Group => Profile is ProxyProfile ? "Прокси" : (subscription ?? "Свои");

    /// <summary>Значок сервера: картинка флага из имени, а без флага — коротко протокол.</summary>
    public object Badge => (object?)FlagText.Image(Flags.FirstCountry(Profile.Name)) ?? Profile switch
    {
        ProxyProfile { Scheme: ProxyScheme.Socks5 } => "S5",
        ProxyProfile { Scheme: ProxyScheme.Https } => "HTTPS",
        ProxyProfile { Scheme: ProxyScheme.Http } => "HTTP",
        Hysteria2Profile => "HY2",
        VlessProfile { Network: "xhttp" } => "XH",
        VlessProfile { Flow: "xtls-rprx-vision" } => "VIS",
        TrojanProfile => "TRJ",
        VmessProfile => "VM",
        ShadowsocksProfile => "SS",
        XrayConfigProfile { ServerCount: > 1 } => "AUTO",
        XrayConfigProfile c when c.MainProtocol.StartsWith("Hysteria", StringComparison.Ordinal) => "HY2",
        XrayConfigProfile c when c.MainProtocol.StartsWith("Trojan", StringComparison.Ordinal) => "TRJ",
        XrayConfigProfile c when c.MainProtocol.Contains("XHTTP", StringComparison.Ordinal) => "XH",
        XrayConfigProfile c when c.MainProtocol.Contains("Vision", StringComparison.Ordinal) => "VIS",
        _ => "VL",
    };

    /// <summary>Место в списке, как пришло из подписки (сортировка «как в подписке»).</summary>
    public int Order { get; } = order;

    /// <summary>Для сортировки по пингу: без ответа и непроверенные — в конце.</summary>
    public int SortDelay => Delay is { Milliseconds: { } ms } ? ms : Delay == null ? int.MaxValue : int.MaxValue - 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DelayText), nameof(DelayBrush), nameof(SortDelay))]
    private DelayResult? delay;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DelayText))]
    private bool checking;

    public string DelayText => Checking ? "пинг…" : Delay switch
    {
        null => "",
        { Ok: true } d => $"{d.Milliseconds} мс",
        _ => "нет связи",
    };

    public Brush DelayBrush => Delay switch
    {
        { Ok: false } => StatusBrushes.Error,
        { Milliseconds: < 150 } => StatusBrushes.On,
        { Milliseconds: < 400 } => StatusBrushes.Busy,
        { Ok: true } => StatusBrushes.Error,
        _ => StatusBrushes.Off,
    };
}

public static class StatusBrushes
{
    // Dark theme semantic brushes (Obsidian Monochrome Liquid Glass)
    private static readonly Brush DarkOn = Freeze(0x4A, 0xDE, 0x80);
    private static readonly Brush DarkBusy = Freeze(0xFB, 0xBF, 0x24);
    private static readonly Brush DarkError = Freeze(0xF8, 0x71, 0x71);
    private static readonly Brush DarkOff = Freeze(0x73, 0x73, 0x73);
    private static readonly Brush DarkOnSoft = Freeze(0x24, 0x4A, 0xDE, 0x80);
    private static readonly Brush DarkBusySoft = Freeze(0x24, 0xFB, 0xBF, 0x24);
    private static readonly Brush DarkErrorSoft = Freeze(0x26, 0xF8, 0x71, 0x71);
    private static readonly Brush DarkOffSoft = Freeze(0x14, 0xF5, 0xF5, 0xF5);

    // Light theme semantic brushes (WCAG AA+ contrast on #FFFFFF / #F5F5F5)
    private static readonly Brush LightOn = Freeze(0x15, 0x80, 0x3D);
    private static readonly Brush LightBusy = Freeze(0xB4, 0x53, 0x09);
    private static readonly Brush LightError = Freeze(0xDC, 0x26, 0x26);
    private static readonly Brush LightOff = Freeze(0x77, 0x77, 0x77);
    private static readonly Brush LightOnSoft = Freeze(0x1F, 0x15, 0x80, 0x3D);
    private static readonly Brush LightBusySoft = Freeze(0x1F, 0xB4, 0x53, 0x09);
    private static readonly Brush LightErrorSoft = Freeze(0x1F, 0xDC, 0x26, 0x26);
    private static readonly Brush LightOffSoft = Freeze(0x12, 0x17, 0x17, 0x17);

    public static Brush Off { get; private set; } = DarkOff;
    public static Brush Busy { get; private set; } = DarkBusy;
    public static Brush On { get; private set; } = DarkOn;
    public static Brush Error { get; private set; } = DarkError;

    public static Brush OffSoft { get; private set; } = DarkOffSoft;
    public static Brush BusySoft { get; private set; } = DarkBusySoft;
    public static Brush OnSoft { get; private set; } = DarkOnSoft;
    public static Brush ErrorSoft { get; private set; } = DarkErrorSoft;

    /// <summary>До создания окна: x:Static читает значения при загрузке разметки.</summary>
    public static void ApplyTheme(bool isLight)
    {
        On = isLight ? LightOn : DarkOn;
        Busy = isLight ? LightBusy : DarkBusy;
        Error = isLight ? LightError : DarkError;
        Off = isLight ? LightOff : DarkOff;
        OnSoft = isLight ? LightOnSoft : DarkOnSoft;
        BusySoft = isLight ? LightBusySoft : DarkBusySoft;
        ErrorSoft = isLight ? LightErrorSoft : DarkErrorSoft;
        OffSoft = isLight ? LightOffSoft : DarkOffSoft;
    }

    public static void Apply(bool winter) => ApplyTheme(isLight: false);

    public static void Apply(Color accent) => ApplyTheme(isLight: false);

    private static Brush Freeze(byte r, byte g, byte b) => Freeze(0xFF, r, g, b);

    private static Brush Freeze(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

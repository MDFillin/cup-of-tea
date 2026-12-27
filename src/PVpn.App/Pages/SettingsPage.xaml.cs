using System.Windows;
using System.Windows.Controls;

namespace PVpn.App.Pages;

public partial class SettingsPage : UserControl
{
    public SettingsPage() => InitializeComponent();

    private void SidebarNav_Click(object sender, RoutedEventArgs e) => SettingsScroll.ScrollToTop();

    private void SettingsSearchClear_Click(object sender, RoutedEventArgs e)
    {
        SettingsSearchBox.Text = "";
        SettingsSearchBox.Focus();
    }

    /// <summary>Временный фильтр по разделам сайдбара и карточкам основных настроек (без сохранения состояния).</summary>
    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var q = SettingsSearchBox.Text?.Trim() ?? "";
        var empty = q.Length == 0;
        SettingsSearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SettingsSearchClear.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        var showGeneral = empty || Matches(q, "основные", "общее", "оформление", "тема", "темная", "тёмная", "светлая", "системная", "dark", "light", "system", "навигац", "панел", "верхн", "боков", "nav", "rail", "top", "зима", "зимнее", "снег", "kill", "switch", "авто", "перезагруз", "вход", "доверен", "автозапуск", "windows", "трей", "уведомлен", "горяч", "клавиш", "hotkey", "обновлен", "версия");
        var showDns = empty || Matches(q, "dns", "днс", "doh", "утечк", "leak", "cloudflare", "google", "quad9", "adguard");
        var showBypass = empty || Matches(q, "обход", "блокиров", "bypass", "tls", "отпечаток", "xhttp", "фрагмент", "fragment", "mux", "xmux", "шум", "noise", "hysteria", "порт", "hop");
        var showTun = empty || Matches(q, "tun", "тун", "quic", "mtu", "мту", "стек", "stack", "gvisor", "system", "mixed");
        var showTrusted = empty || Matches(q, "доверен", "trusted", "сеть", "сети", "wi-fi", "wifi", "дом", "работа");
        var showSubs = empty || Matches(q, "подписк", "sub", "remnawave", "3x-ui", "marzban", "hwid", "пинг", "ping", "трафик");
        var showCores = empty || Matches(q, "ядр", "core", "xray", "sing-box", "singbox", "geoip", "geosite", "базы", "откат", "rollback", "runetfreedom");

        NavGeneral.Visibility = showGeneral ? Visibility.Visible : Visibility.Collapsed;
        CatGeneral.Visibility = showGeneral ? Visibility.Visible : Visibility.Collapsed;

        NavDns.Visibility = showDns ? Visibility.Visible : Visibility.Collapsed;
        NavBypass.Visibility = showBypass ? Visibility.Visible : Visibility.Collapsed;
        NavTun.Visibility = showTun ? Visibility.Visible : Visibility.Collapsed;
        NavTrusted.Visibility = showTrusted ? Visibility.Visible : Visibility.Collapsed;
        CatConnection.Visibility = (showDns || showBypass || showTun || showTrusted) ? Visibility.Visible : Visibility.Collapsed;

        NavSubs.Visibility = showSubs ? Visibility.Visible : Visibility.Collapsed;
        NavCores.Visibility = showCores ? Visibility.Visible : Visibility.Collapsed;
        CatServers.Visibility = (showSubs || showCores) ? Visibility.Visible : Visibility.Collapsed;

        var anyNav = showGeneral || showDns || showBypass || showTun || showTrusted || showSubs || showCores;
        SidebarNoMatch.Visibility = anyNav ? Visibility.Collapsed : Visibility.Visible;

        var showAppearance = empty || Matches(q, "оформлен", "тема", "темная", "тёмная", "светлая", "системная", "dark", "light", "system", "навигац", "панел", "верхн", "боков", "nav", "rail", "top", "зима", "зимнее", "снег", "appearance", "theme");
        var showConnCard = empty || Matches(q, "подключен", "kill", "switch", "туннел", "tun", "radmin", "virtualbox");
        var showAutoCard = empty || Matches(q, "автомат", "подключаться", "перезагруз", "защита", "вход", "windows", "доверен", "отключать");
        var showAppCard = empty || Matches(q, "приложен", "запускать", "windows", "трей", "уведомлен", "горяч", "клавиш", "hotkey", "обновлен", "версия", "github");

        CardAppearance.Visibility = showAppearance ? Visibility.Visible : Visibility.Collapsed;
        CardConnection.Visibility = showConnCard ? Visibility.Visible : Visibility.Collapsed;
        CardAutomation.Visibility = showAutoCard ? Visibility.Visible : Visibility.Collapsed;
        CardApp.Visibility = showAppCard ? Visibility.Visible : Visibility.Collapsed;
        GeneralNoMatch.Visibility = (!empty && !showAppearance && !showConnCard && !showAutoCard && !showAppCard)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static bool Matches(string query, params string[] keywords)
    {
        foreach (var k in keywords)
        {
            if (k.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                query.Contains(k, StringComparison.CurrentCultureIgnoreCase))
                return true;
        }
        return false;
    }
}

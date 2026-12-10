using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PVpn.Core.Profiles;

namespace PVpn.App;

public sealed record ProxySchemeChoice(ProxyScheme Scheme, string Title);

/// <summary>Вкладка «Прокси»: добавление SOCKS5 / HTTP / HTTPS, массовый импорт, поиск и пинг.</summary>
public sealed partial class MainViewModel
{
    public IReadOnlyList<ProxySchemeChoice> ProxySchemeChoices { get; } =
    [
        new(ProxyScheme.Socks5, "SOCKS5"),
        new(ProxyScheme.Http, "HTTP"),
        new(ProxyScheme.Https, "HTTPS"),
    ];

    [ObservableProperty] private ProxyScheme newProxyScheme = ProxyScheme.Socks5;
    [ObservableProperty] private string newProxyHost = "";
    [ObservableProperty] private string newProxyPort = "";
    [ObservableProperty] private string newProxyUsername = "";
    [ObservableProperty] private string newProxyPassword = "";
    [ObservableProperty] private string newProxyName = "";

    [ObservableProperty] private string proxyFilter = "";

    private ListCollectionView? proxiesView;

    public ICollectionView ProxiesView
    {
        get
        {
            if (proxiesView == null)
            {
                proxiesView = new ListCollectionView(Profiles)
                {
                    Filter = o => o is ProfileItem p && p.IsProxy
                        && (string.IsNullOrWhiteSpace(ProxyFilter)
                            || p.Name.Contains(ProxyFilter.Trim(), StringComparison.CurrentCultureIgnoreCase)
                            || p.Details.Contains(ProxyFilter.Trim(), StringComparison.CurrentCultureIgnoreCase)),
                };
            }
            return proxiesView;
        }
    }

    partial void OnProxyFilterChanged(string value) => proxiesView?.Refresh();

    /// <summary>Пока VPN выключен, выбор строки на вкладке «Прокси» сразу ставит её активным узлом для «Подключить».</summary>
    partial void OnSelectedProxyChanged(ProfileItem? value)
    {
        if (!loadingProfiles && !movingSelection && value != null && State == UiState.Off)
            SelectedProfile = value;
    }

    private bool CanActOnProxy() => SelectedProxy is { IsProxy: true, IsAuto: false };

    [RelayCommand(CanExecute = nameof(CanActOnProxy))]
    private void EditProxy() => EditProfileItem(SelectedProxy);

    [RelayCommand(CanExecute = nameof(CanActOnProxy))]
    private void ShowProxyQr() => ShowQrFor(SelectedProxy);

    [RelayCommand(CanExecute = nameof(CanActOnProxy))]
    private void DeleteProxy() => DeleteProfileItem(SelectedProxy);

    [RelayCommand]
    private void AddProxy()
    {
        var host = NewProxyHost.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            Notice = "Укажите адрес (хост или IP) прокси.";
            return;
        }
        if (!int.TryParse(NewProxyPort.Trim(), out var port) || port is < 1 or > 65535)
        {
            Notice = "Укажите корректный порт (от 1 до 65535).";
            return;
        }
        try
        {
            var link = LinkParser.BuildProxyLink(
                NewProxyScheme,
                host,
                port,
                string.IsNullOrEmpty(NewProxyUsername) ? null : NewProxyUsername.Trim(),
                string.IsNullOrEmpty(NewProxyPassword) ? null : NewProxyPassword,
                string.IsNullOrWhiteSpace(NewProxyName) ? null : NewProxyName.Trim());
            var profile = LinkParser.Parse(link);
            var added = data.Upsert(profile);
            if (!TrySaveProfiles())
                return;
            LoadProfiles();
            var item = Profiles.FirstOrDefault(i => i.Profile.Id == profile.Id)
                       ?? Profiles.FirstOrDefault(i => i.IsProxy && string.Equals(i.Profile.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                SelectedProxy = item;
                if (State == UiState.Off)
                    SelectedProfile = item;
            }
            NewProxyHost = "";
            NewProxyPort = "";
            NewProxyUsername = "";
            NewProxyPassword = "";
            NewProxyName = "";
            Notice = added ? $"Прокси «{profile.Name}» добавлен." : $"Прокси «{profile.Name}» обновлён.";
        }
        catch (LinkParseException e)
        {
            Notice = e.Message;
        }
    }

    [RelayCommand]
    private void ImportProxiesClipboard()
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            text = "";
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            Notice = "В буфере обмена нет текста. Скопируйте ссылки socks5://, http://, https:// или строки вида host:port:user:pass.";
            return;
        }
        ImportProxies(text);
    }

    [RelayCommand]
    private void ImportProxiesFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Файл со списком прокси",
            Filter = "Текстовые файлы (*.txt)|*.txt|Все файлы|*.*",
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            ImportProxies(File.ReadAllText(dialog.FileName));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            Notice = $"Не удалось прочитать файл: {e.Message}";
        }
    }

    private void ImportProxies(string text)
    {
        var result = LinkParser.ParseProxyLines(text, NewProxyScheme);
        var added = 0;
        Profile? last = null;
        foreach (var p in result.Profiles)
        {
            if (data.Upsert(p))
                added++;
            last = p;
        }
        if (result.Profiles.Count > 0 && !TrySaveProfiles())
            return;
        LoadProfiles();
        if (last != null)
        {
            var item = Profiles.FirstOrDefault(i => i.Profile.Id == last.Id)
                       ?? Profiles.FirstOrDefault(i => i.IsProxy && string.Equals(i.Profile.Name, last.Name, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                SelectedProxy = item;
                if (State == UiState.Off)
                    SelectedProfile = item;
            }
        }

        var sb = new StringBuilder();
        sb.Append(result.Profiles.Count == 0
            ? "Прокси не найдены."
            : $"Прокси: новых {added}, обновлено {result.Profiles.Count - added}.");
        foreach (var e in result.Errors.Take(3))
            sb.Append($" Строка {e.Line}: {e.Message}.");
        if (result.Errors.Count > 3)
            sb.Append($" И ещё ошибок: {result.Errors.Count - 3}.");
        Notice = sb.ToString();
    }

    [RelayCommand]
    private Task CheckProxyDelaysAsync() => CheckDelaysForAsync(Profiles.Where(p => p.IsProxy).ToList());

    [RelayCommand(CanExecute = nameof(CanActOnProxy))]
    private void CopyProxyLink()
    {
        if (SelectedProxy is not { Profile: ProxyProfile p })
            return;
        try
        {
            Clipboard.SetText(p.SourceLink);
            Notice = $"Ссылка прокси «{p.Name}» скопирована.";
        }
        catch (System.Runtime.InteropServices.ExternalException e)
        {
            Notice = $"Не удалось скопировать: {e.Message}";
        }
    }
}

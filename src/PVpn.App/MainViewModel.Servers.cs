using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PVpn.Core.Config;
using PVpn.Core.Cores;
using PVpn.Core.Diagnostics;
using PVpn.Core.Ipc;
using PVpn.Core.Net;
using PVpn.Core.Profiles;
using PVpn.Core.Sessions;
using PVpn.Core.SystemProxy;

namespace PVpn.App;

public sealed partial class MainViewModel
{
    // ───────────── Серверы ─────────────

    private bool loadingProfiles;

    private void LoadProfiles()
    {
        try
        {
            data = store.Load();
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or IOException)
        {
            Notice = $"Не удалось прочитать список серверов: {e.Message}";
            data = new ProfileData();
        }
        var selectedId = SelectedProfile?.Profile.Id ?? data.SelectedId;
        var selectedServerId = SelectedServer?.Profile.Id;
        var selectedProxyId = SelectedProxy?.Profile.Id;

        loadingProfiles = true;
        try
        {
            Profiles.Clear();
            for (var i = 0; i < data.Profiles.Count; i++)
            {
                var p = data.Profiles[i];
                Profiles.Add(new ProfileItem(p, data.Subscriptions.FirstOrDefault(s => s.Id == p.SubscriptionId)?.Name, i));
            }
            foreach (var auto in BuildAutoItems())
                Profiles.Add(auto);

            SelectedProfile = Profiles.FirstOrDefault(p => p.Profile.Id == selectedId) ?? Profiles.FirstOrDefault();
            SelectedServer = (selectedServerId != null ? Profiles.FirstOrDefault(p => !p.IsProxy && p.Profile.Id == selectedServerId) : null)
                             ?? (SelectedProfile is { IsProxy: false } sp ? sp : Profiles.FirstOrDefault(p => !p.IsProxy));
            SelectedProxy = (selectedProxyId != null ? Profiles.FirstOrDefault(p => p.IsProxy && p.Profile.Id == selectedProxyId) : null)
                            ?? (SelectedProfile is { IsProxy: true } pp ? pp : Profiles.FirstOrDefault(p => p.IsProxy));
        }
        finally
        {
            loadingProfiles = false;
        }
        OnPropertyChanged(nameof(ServerCount));
        OnPropertyChanged(nameof(ProxyCount));
        proxiesView?.Refresh();
        LoadSubscriptions();
        RefreshHomeGroup();
    }

    partial void OnSelectedProfileChanged(ProfileItem? oldValue, ProfileItem? newValue) =>
        OnSelectedProfileChangedCore(newValue);

    /// <summary>
    /// Пока VPN выключен, выбор строки на вкладке «Серверы» сразу ставит её активным узлом для «Подключить».
    /// Пока VPN включён — выделение в списке свободно (можно удалить или поправить другой сервер), а активный узел не сбивается.
    /// </summary>
    partial void OnSelectedServerChanged(ProfileItem? value)
    {
        if (!loadingProfiles && !movingSelection && value != null && State == UiState.Off)
            SelectedProfile = value;
    }

    private bool movingSelection;

    private void MoveSelection(ProfileItem item)
    {
        movingSelection = true;
        try
        {
            SelectedProfile = item;
            if (item.IsProxy)
                SelectedProxy = item;
            else
                SelectedServer = item;
        }
        finally
        {
            movingSelection = false;
        }
    }

    private void OnSelectedProfileChangedCore(ProfileItem? value)
    {
        OnPropertyChanged(nameof(CurrentServer));
        RefreshHomeGroup();
        UpdateAnnounce();
        if (value == null || data.SelectedId == value.Profile.Id)
            return;
        data.SelectedId = value.Profile.Id;
        TrySaveProfiles();
    }

    [RelayCommand]
    private void ImportClipboard()
    {
        string text;
        try
        {
            // Картинка в буфере (снимок экрана с QR-кодом) — читаем коды с неё.
            text = Clipboard.ContainsImage() && Clipboard.GetImage() is { } image
                ? string.Join(Environment.NewLine, QrCodes.Decode(image))
                : Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            text = "";
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            Notice = "В буфере обмена нет ссылок или QR-кода. Скопируйте ссылки vless:// или hy2:// (или картинку с QR) и нажмите ещё раз.";
            return;
        }
        // Ссылка действия от панели или бота (…://onadd/…, …://routing/onadd/…).
        if (IsAppLink(text))
        {
            _ = HandleLinkAsync(text.Trim(), fromOutside: false);
            return;
        }
        // Одна ссылка https:// — это ссылка подписки.
        if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            _ = AddSubscriptionAsync(text.Trim());
            return;
        }
        Import(text);
    }

    [RelayCommand]
    private void ImportFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Файл со ссылками или картинка с QR-кодом",
            Filter = "Ссылки или QR (*.txt;*.png;*.jpg;*.jpeg;*.bmp)|*.txt;*.png;*.jpg;*.jpeg;*.bmp|Все файлы|*.*",
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            var ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp")
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(dialog.FileName);
                image.EndInit();
                ImportQr(QrCodes.Decode(image), "на картинке");
            }
            else
            {
                var content = File.ReadAllText(dialog.FileName);
                if (IsAppLink(content))
                    _ = HandleLinkAsync(content.Trim(), fromOutside: false);
                else
                    Import(content);
            }
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            Notice = $"Не удалось прочитать файл: {e.Message}";
        }
    }

    /// <summary>QR-коды на экране: окно PVpn сворачивается, чтобы не закрывать код.</summary>
    [RelayCommand]
    private async Task ImportQrScreenAsync()
    {
        var window = Application.Current.MainWindow;
        var restore = window is { IsVisible: true, WindowState: not WindowState.Minimized };
        if (restore)
        {
            window!.WindowState = WindowState.Minimized;
            await Task.Delay(400);
        }
        try
        {
            ImportQr(QrCodes.DecodeScreens(), "на экране");
        }
        finally
        {
            if (restore)
            {
                window!.WindowState = WindowState.Normal;
                window.Activate();
            }
        }
    }

    private void ImportQr(IReadOnlyList<string> codes, string where)
    {
        if (codes.Count == 0)
        {
            Notice = $"QR-код {where} не найден. Откройте код крупнее и попробуйте ещё раз.";
            return;
        }
        // В коде может быть ссылка действия (в том числе зашифрованная) или ссылка подписки.
        if (codes.Count == 1 && IsAppLink(codes[0]))
        {
            _ = HandleLinkAsync(codes[0].Trim(), fromOutside: false);
            return;
        }
        if (codes.Count == 1 && Uri.TryCreate(codes[0].Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            _ = AddSubscriptionAsync(codes[0].Trim());
            return;
        }
        Import(string.Join(Environment.NewLine, codes));
    }

    // У сервера с полным конфигом из подписки ссылки нет — ни QR, ни правки ссылки.
    private bool CanEditServer() => SelectedServer is { IsProxy: false, Profile: not XrayConfigProfile };

    [RelayCommand(CanExecute = nameof(CanEditServer))]
    private void EditServer() => EditProfileItem(SelectedServer);

    [RelayCommand(CanExecute = nameof(CanEditServer))]
    private void ShowServerQr() => ShowQrFor(SelectedServer);

    private bool CanDeleteServer() => SelectedServer is { IsProxy: false, IsAuto: false };

    [RelayCommand(CanExecute = nameof(CanDeleteServer))]
    private void DeleteServer() => DeleteProfileItem(SelectedServer);

    private void EditProfileItem(ProfileItem? item)
    {
        if (item == null || item.IsAuto)
            return;
        var dialog = new EditProfileWindow(item.Profile, item.Profile.SubscriptionId != null) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true || dialog.Result is not { } edited)
            return;
        var index = data.Profiles.FindIndex(p => p.Id == edited.Id);
        if (index < 0)
            return;
        data.Profiles[index] = edited;
        if (TrySaveProfiles())
        {
            var what = edited is ProxyProfile ? "Прокси изменён" : "Сервер изменён";
            Notice = State == UiState.On && ConnectedServer == item.Name ? $"{what}. Новая ссылка подействует при следующем подключении." : $"{what}.";
        }
        LoadProfiles();
    }

    private void ShowQrFor(ProfileItem? item)
    {
        if (item == null || item.Profile is XrayConfigProfile)
            return;
        new QrWindow(item.Name, item.Profile.SourceLink) { Owner = Application.Current.MainWindow }.ShowDialog();
    }

    private void Import(string text)
    {
        var result = LinkParser.ParseMany(text);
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
                       ?? Profiles.FirstOrDefault(i => !i.IsProxy && string.Equals(i.Profile.Name, last.Name, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                if (item.IsProxy)
                    SelectedProxy = item;
                else
                    SelectedServer = item;
                if (State == UiState.Off)
                    SelectedProfile = item;
            }
        }

        var sb = new StringBuilder();
        sb.Append(result.Profiles.Count == 0 ? "Ссылок не найдено." : $"Серверов: новых {added}, обновлено {result.Profiles.Count - added}.");
        foreach (var e in result.Errors.Take(3))
            sb.Append($" Строка {e.Line}: {e.Message}.");
        if (result.Errors.Count > 3)
            sb.Append($" И ещё ошибок: {result.Errors.Count - 3}.");
        Notice = sb.ToString();
    }

    internal void DeleteProfileItem(ProfileItem? item)
    {
        if (item == null || item.IsAuto)
            return;
        var kind = item.IsProxy ? "прокси" : "сервер";
        var activeWarn = IsActive && ConnectedServer == item.Name ? "\n\nСейчас вы к нему подключены." : "";
        if (MessageBox.Show($"Удалить {kind} «{item.Name}»?{activeWarn}", Brand.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        data.Profiles.RemoveAll(p => p.Id == item.Profile.Id);
        if (data.SelectedId == item.Profile.Id)
            data.SelectedId = null;
        if (SelectedProfile?.Profile.Id == item.Profile.Id)
            SelectedProfile = null;
        if (SelectedServer?.Profile.Id == item.Profile.Id)
            SelectedServer = null;
        if (SelectedProxy?.Profile.Id == item.Profile.Id)
            SelectedProxy = null;
        TrySaveProfiles();
        LoadProfiles();
    }

    private bool TrySaveProfiles()
    {
        try
        {
            store.Save(data);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Notice = $"Не удалось сохранить список серверов: {e.Message}";
            return false;
        }
    }

    /// <summary>Сколько серверов проверяется одновременно (у каждого свой временный xray).</summary>
    private const int ParallelDelayChecks = 4;

    /// <summary>
    /// Настоящая задержка: временный xray и запрос generate_204 через сервер (как у браузера).
    /// Серверы проверяются по несколько сразу: по одному подписка на 20 серверов проверялась бы минуты.
    /// </summary>
    [RelayCommand]
    private Task CheckDelaysAsync() => CheckDelaysForAsync(Profiles.Where(p => !p.IsProxy).ToList());

    /// <param name="items">Какие серверы проверить (на главной — только группу текущего).</param>
    private async Task CheckDelaysForAsync(List<ProfileItem> items)
    {
        if (IsPinging || items.Count == 0)
            return;
        CorePaths cores;
        try
        {
            cores = CorePaths.Resolve(allowDevFallback: true);
        }
        catch (FileNotFoundException e)
        {
            Notice = e.Message;
            return;
        }
        IsPinging = true;
        foreach (var item in items)
            item.Checking = true;
        try
        {
            // Один xray на все серверы; не запустился (например, из-за одного кривого сервера) — по одному, как раньше.
            var byId = items.ToDictionary(i => i.Profile.Id);
            try
            {
                // Автовыбор не пингуется сам: его задержка — лучшая из его серверов (ShowAutoDelays).
                await BatchPing.MeasureAsync(items.Where(i => !i.IsAuto).Select(i => new PingTarget(i.Profile, BypassFor(i.Profile, settings.Bypass))).ToList(), cores,
                    (id, delay) => Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (byId.TryGetValue(id, out var item))
                        {
                            item.Delay = delay;
                            item.Checking = false;
                        }
                    }));
                return;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                AppendLog("app", $"Пинг одним процессом не вышел ({e.Message.Split('\n')[0]}), проверяю по одному");
            }
            await PingOneByOneAsync(items.Where(i => i.Checking && !i.IsAuto).ToList(), cores);
        }
        finally
        {
            foreach (var item in items)
                item.Checking = false;
            ShowAutoDelays();
            IsPinging = false;
        }
    }

    private async Task PingOneByOneAsync(IReadOnlyList<ProfileItem> items, CorePaths cores)
    {
        using var limit = new SemaphoreSlim(ParallelDelayChecks);
        {
            await Task.WhenAll(items.Select(async item =>
            {
                await limit.WaitAsync();
                try
                {
                    await using var session = await ProxySession.StartAsync(item.Profile, cores,
                        new ProxySessionOptions { SocksPort = 0, HttpPort = -1, Bypass = BypassFor(item.Profile, settings.Bypass), UseServerRouting = settings.UseServerRouting }, (_, _) => { });
                    item.Delay = await DelayTester.HttpDelayViaSocksAsync(session.SocksPort, TimeSpan.FromSeconds(10));
                }
                catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or ConfigException)
                {
                    item.Delay = new DelayResult(null, e.Message);
                }
                finally
                {
                    item.Checking = false;
                    limit.Release();
                }
            }));
        }
    }
}

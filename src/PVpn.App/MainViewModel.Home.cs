using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PVpn.Core;

namespace PVpn.App;

public sealed record PaletteChoice(string Key, string Title, Brush AccentBrush, Brush Accent2Brush);

/// <summary>Главная: быстрый список серверов текущей подписки, командная палитра (Ctrl+K), зимнее оформление и цветовые палитры.</summary>
public sealed partial class MainViewModel
{
    // ───────────── Серверы на главной (группы, фильтр и быстрые действия) ─────────────

    public const string AllServersGroup = "Все серверы";
    public const string ProxiesGroup = "Прокси";

    /// <summary>Панель с серверами (совместимость со стартовыми аргументами).</summary>
    [ObservableProperty] private bool homeServersOpen;

    /// <summary>Выбранная на главной вкладка/группа серверов.</summary>
    [ObservableProperty] private string? selectedHomeGroup;

    /// <summary>Фильтр быстрого списка серверов на главной.</summary>
    [ObservableProperty] private string homeServerFilter = "";

    private ListCollectionView? groupServers;
    private bool userPickedHomeGroup;
    private bool syncingHomeGroup;

    /// <summary>Список групп для переключателя на главной: «Все серверы» (если несколько групп/есть прокси), подписки, «Свои», «Прокси».</summary>
    public IReadOnlyList<string> HomeGroups
    {
        get
        {
            var serverGroups = Profiles.Where(p => !p.IsProxy).Select(p => p.Group).Distinct().ToList();
            List<string> groups = [];
            if (serverGroups.Count >= 2 || (serverGroups.Count >= 1 && ProxyCount > 0))
                groups.Add(AllServersGroup);
            groups.AddRange(serverGroups);
            if (ProxyCount > 0)
                groups.Add(ProxiesGroup);
            return groups;
        }
    }

    public bool HasMultipleHomeGroups => HomeGroups.Count > 1;

    /// <summary>Серверы выбранной группы на главной — в том же порядке, что на странице «Серверы».</summary>
    public ICollectionView GroupServers
    {
        get
        {
            if (groupServers == null)
            {
                groupServers = new ListCollectionView(Profiles)
                {
                    Filter = o => o is ProfileItem p && MatchesHomeGroup(p, SelectedHomeGroup) && MatchesFilter(p, HomeServerFilter)
                };
                SortLikeServerList(groupServers);
            }
            return groupServers;
        }
    }

    private static bool MatchesHomeGroup(ProfileItem p, string? group) => group switch
    {
        null => false,
        AllServersGroup => !p.IsProxy,
        ProxiesGroup => p.IsProxy,
        _ => !p.IsProxy && p.Group == group,
    };

    private static bool MatchesFilter(ProfileItem p, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return true;
        var q = filter.Trim();
        return p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || p.Details.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || p.Group.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    partial void OnHomeServerFilterChanged(string value) => groupServers?.Refresh();

    partial void OnSelectedHomeGroupChanged(string? value)
    {
        if (!syncingHomeGroup)
            userPickedHomeGroup = true;
        groupServers?.Refresh();
        OnPropertyChanged(nameof(HomeGroupCount));
        OnPropertyChanged(nameof(SelectedHomeSubscription));
        PingCurrentGroupCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Имя группы текущего сервера: подписка или «Свои».</summary>
    public string? CurrentGroup => CurrentServer?.Group;

    public int CurrentGroupCount => CurrentGroup is { } g ? Profiles.Count(p => p.Group == g) : 0;

    public int HomeGroupCount => SelectedHomeGroup switch
    {
        AllServersGroup => ServerCount,
        ProxiesGroup => ProxyCount,
        { } g => Profiles.Count(p => !p.IsProxy && p.Group == g),
        _ => 0,
    };

    /// <summary>Подписка текущего сервера (у своих серверов и прокси её нет).</summary>
    public SubscriptionItem? CurrentSubscription =>
        CurrentServer?.Profile.SubscriptionId is { } id ? Subscriptions.FirstOrDefault(s => s.Subscription.Id == id)
        : CurrentGroup is { } g ? Subscriptions.FirstOrDefault(s => s.Name == g) : null;

    /// <summary>Подписка выбранной на главной группы (для кнопки обновления ↻).</summary>
    public SubscriptionItem? SelectedHomeSubscription =>
        SelectedHomeGroup == CurrentGroup ? CurrentSubscription
        : SelectedHomeGroup is { } g and not AllServersGroup and not ProxiesGroup ? Subscriptions.FirstOrDefault(s => s.Name == g)
        : null;

    /// <summary>Краткая метка сортировки для кнопки на главной.</summary>
    public string HomeSortLabel => ServerSort == "ping" ? "Пинг" : "Порядок";

    /// <summary>Идёт проверка задержки (кнопка «Пинг» неактивна).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PingCurrentGroupCommand))]
    [NotifyCanExecuteChangedFor(nameof(CommandPingCurrentGroupCommand))]
    private bool isPinging;

    /// <summary>Сменился текущий сервер или список: обновляет группы и список на главной.</summary>
    private void RefreshHomeGroup()
    {
        var groups = HomeGroups;
        if (SelectedHomeGroup == null || !groups.Contains(SelectedHomeGroup))
            userPickedHomeGroup = false;

        var preferred = CurrentServer?.IsProxy == true
            ? ProxiesGroup
            : CurrentServer?.Group ?? groups.FirstOrDefault();

        if (!userPickedHomeGroup || SelectedHomeGroup == null || !groups.Contains(SelectedHomeGroup))
        {
            syncingHomeGroup = true;
            try
            {
                SelectedHomeGroup = preferred;
            }
            finally
            {
                syncingHomeGroup = false;
            }
        }

        groupServers?.Refresh();
        OnPropertyChanged(nameof(HomeGroups));
        OnPropertyChanged(nameof(HasMultipleHomeGroups));
        OnPropertyChanged(nameof(HomeGroupCount));
        OnPropertyChanged(nameof(SelectedHomeSubscription));
        OnPropertyChanged(nameof(CurrentGroup));
        OnPropertyChanged(nameof(CurrentGroupCount));
        OnPropertyChanged(nameof(CurrentSubscription));
        OnPropertyChanged(nameof(CommandServers));
        PingCurrentGroupCommand.NotifyCanExecuteChanged();
        if (CurrentGroup == null)
            HomeServersOpen = false;
    }

    [RelayCommand]
    private void ToggleHomeServers() => HomeServersOpen = !HomeServersOpen && CurrentServer != null;

    [RelayCommand]
    private void CloseHomeServers() => HomeServersOpen = false;

    [RelayCommand]
    private void ClearHomeServerFilter() => HomeServerFilter = "";

    [RelayCommand]
    private void ToggleHomeSort() => ServerSort = ServerSort == "ping" ? "order" : "ping";

    [RelayCommand]
    private void OpenSettingsSection(string? section)
    {
        Page = SettingsPageIndex;
        SettingsPage = section;
    }

    [RelayCommand]
    private void CopyPublicIp()
    {
        if (string.IsNullOrWhiteSpace(PublicIp) || !System.Net.IPAddress.TryParse(PublicIp, out _))
            return;
        System.Windows.Clipboard.SetText(PublicIp);
        Notice = $"Внешний IP скопирован: {PublicIp}";
    }

    /// <summary>Щелчок по серверу на главной или в Ctrl+K: выбрать его, а если VPN включён — переключиться.</summary>
    [RelayCommand]
    private async Task PickServerAsync(ProfileItem? item)
    {
        if (item == null)
            return;
        CommandPaletteOpen = false;
        if (item == CurrentServer)
        {
            HomeServersOpen = false;
            return;
        }
        await SwitchServerAsync(item.Profile.Id);
        HomeServersOpen = false;
    }

    /// <summary>Двойной щелчок по серверу на главной: выбрать и сразу подключиться (если выключен).</summary>
    [RelayCommand]
    private async Task PickAndConnectServerAsync(ProfileItem? item)
    {
        if (item == null)
            return;
        var wasOff = State == UiState.Off;
        await PickServerAsync(item);
        if (wasOff && State == UiState.Off && CurrentServer == item)
            await ToggleConnectAsync();
    }

    // ───────────── Командная палитра (Ctrl+K) ─────────────

    [ObservableProperty] private bool commandPaletteOpen;
    [ObservableProperty] private string commandQuery = "";
    [ObservableProperty] private int commandSelectedIndex;

    public IEnumerable<ProfileItem> CommandServers =>
        Profiles.Where(p => MatchesFilter(p, CommandQuery)).Take(8);

    partial void OnCommandQueryChanged(string value)
    {
        CommandSelectedIndex = 0;
        OnPropertyChanged(nameof(CommandServers));
    }

    partial void OnCommandPaletteOpenChanged(bool value)
    {
        if (value)
        {
            CommandQuery = "";
            CommandSelectedIndex = 0;
            OnPropertyChanged(nameof(CommandServers));
        }
    }

    public void MoveCommandSelection(int delta)
    {
        var count = CommandServers.Count();
        if (count == 0)
        {
            CommandSelectedIndex = -1;
            return;
        }
        var next = CommandSelectedIndex + delta;
        if (next < 0)
            next = count - 1;
        else if (next >= count)
            next = 0;
        CommandSelectedIndex = next;
    }

    public Task PickSelectedCommandServerAsync()
    {
        var item = CommandServers.ElementAtOrDefault(CommandSelectedIndex) ?? CommandServers.FirstOrDefault();
        return PickServerAsync(item);
    }

    [RelayCommand]
    private void ToggleCommandPalette() => CommandPaletteOpen = !CommandPaletteOpen;

    [RelayCommand]
    private void CloseCommandPalette() => CommandPaletteOpen = false;

    [RelayCommand]
    private void CommandGoTo(string index)
    {
        CommandPaletteOpen = false;
        GoTo(index);
    }

    [RelayCommand]
    private async Task CommandToggleConnectAsync()
    {
        CommandPaletteOpen = false;
        await ToggleConnectAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPingCurrentGroup))]
    private Task CommandPingCurrentGroupAsync()
    {
        CommandPaletteOpen = false;
        return PingCurrentGroupAsync();
    }

    private bool CanPingCurrentGroup() => !IsPinging && HomeGroupCount > 0;

    /// <summary>Пинг серверов выбранной на главной группы — быстрее, чем всех подряд.</summary>
    [RelayCommand(CanExecute = nameof(CanPingCurrentGroup))]
    private Task PingCurrentGroupAsync()
    {
        var list = Profiles.Where(p => MatchesHomeGroup(p, SelectedHomeGroup)).ToList();
        return list.Count > 0 ? CheckDelaysForAsync(list) : Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanUpdateAll))]
    private Task UpdateCurrentSubscriptionAsync() =>
        SelectedHomeSubscription is { } s ? UpdateSubscriptionsAsync([s.Subscription], quiet: false) : Task.CompletedTask;

    /// <summary>Тот же порядок внутри группы, что на странице «Серверы» (см. ApplySort).</summary>
    private void SortLikeServerList(ListCollectionView view)
    {
        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(nameof(ProfileItem.SortTop), ListSortDirection.Ascending));
            view.SortDescriptions.Add(new SortDescription(ServerSort switch
            {
                "ping" => nameof(ProfileItem.SortDelay),
                "name" => nameof(ProfileItem.Name),
                _ => nameof(ProfileItem.Order),
            }, ListSortDirection.Ascending));
        }
        view.LiveSortingProperties.Clear();
        view.LiveSortingProperties.Add(nameof(ProfileItem.SortDelay));
        view.IsLiveSorting = ServerSort == "ping";
    }

    // ───────────── Зимнее оформление и цветовые палитры ─────────────

    public IReadOnlyList<SortChoice> WinterChoices { get; } =
    [
        new(Season.Auto, "Само: 1 декабря – 28 февраля"),
        new(Season.Always, "Всегда"),
        new(Season.Never, "Выключено"),
    ];

    public IReadOnlyList<PaletteChoice> PaletteChoices { get; } = Themes.Presets
        .Select(p => new PaletteChoice(p.Key, p.Title, FreezeSwatch(p.Accent), FreezeSwatch(p.Accent2)))
        .ToList();

    private static Brush FreezeSwatch(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    [ObservableProperty] private string winterMode = Season.Auto;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActivePalette))]
    private string colorPalette = "mint";

    /// <summary>Сейчас загружено зимнее оформление (снег на главной, значок у названия).</summary>
    [ObservableProperty] private bool isWinter;

    /// <summary>(Разработка) снимок окна в зимнем оформлении: <c>--snapshot … --winter</c>.</summary>
    public bool? SeasonOverride { get; set; }

    /// <summary>(Разработка) снимок окна в заданной палитре: <c>--snapshot … --palette …</c>.</summary>
    public string? PaletteOverride { get; set; }

    /// <summary>Какое оформление нужно сейчас (по настройке и дате).</summary>
    public bool WantsWinter => SeasonOverride ?? Season.WinterThemeFor(WinterMode, DateTime.Now);

    public string ActivePalette => PaletteOverride ?? ColorPalette;

    /// <summary>Выбор оформления или палитры в настройках сменился: окно откроется заново.</summary>
    public event Action? ThemeChanged;

    partial void OnWinterModeChanged(string value)
    {
        if (loadingSettings)
            return;
        settings.WinterTheme = value;
        SaveSettings();
        ThemeChanged?.Invoke();
    }

    partial void OnColorPaletteChanged(string value)
    {
        if (loadingSettings)
            return;
        settings.ColorPalette = value;
        SaveSettings();
        ThemeChanged?.Invoke();
    }

    [RelayCommand]
    private void SelectPalette(string? key)
    {
        if (!string.IsNullOrEmpty(key))
            ColorPalette = key;
    }
}

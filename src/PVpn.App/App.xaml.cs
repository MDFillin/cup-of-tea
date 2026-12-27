using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PVpn.Core.SystemProxy;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PVpn.App;

// CupOfTea.exe                            — окно и значок в трее
// CupOfTea.exe --tray                     — сразу в трей (автозапуск)
// CupOfTea.exe --snapshot <png> [--tab N] [--sub dns|bypass|tun|trusted|subs|cores] [--theme dark|light|system] [--nav top|rail] [--summer|--winter] [--width N] [--height N]
//                                           — (разработка) отрисовать окно в PNG и выйти
public partial class App : Application
{
    private const string InstanceName = @"Local\" + Product.Id + ".App";
    private const int UceErrRenderThreadFailure = unchecked((int)0x88980406);
    private const int UceErrChannelClosed = unchecked((int)0x88980403);
    private const int UceErrMilGeneric = unchecked((int)0x88980405);

    private Mutex? instance;
    private EventWaitHandle? showSignal;
    private MainViewModel? vm;
    private MainWindow? window;
    private TrayIcon? tray;
    private GlobalHotkey? hotkey;
    private bool trayHintShown;
    private bool exiting;
    private bool themeReopenPending;
    private bool snapshotMode;
    private bool recoveredFromRenderCrash;
    private bool systemThemeHooked;

    static App()
    {
        // Программная отрисовка WPF: исключает падения потока рендеринга Direct3D 9 (UCEERR_RENDERTHREADFAILURE /
        // 0x88980406) и «белое окно» при сбросе видеодрайвера, выходе из сна, полноэкранных играх и оверлеях.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        var snapshot = ArgValue(e.Args, "--snapshot");
        snapshotMode = snapshot != null;
        recoveredFromRenderCrash = e.Args.Contains("--recovered");
        // Ссылка cupoftea://… (с сайта, из бота): Windows запускает программу с ней в аргументе.
        var link = e.Args.FirstOrDefault(MainViewModel.IsAppLink);

        if (snapshot == null && !BecomeSingleInstance(link))
        {
            Shutdown();
            return;
        }

        vm = new MainViewModel { SnapshotMode = snapshot != null };
        // Снимок окна в нужном оформлении: --theme dark|light|system, --nav top|rail, --winter / --summer, --palette <key>.
        if (snapshot != null && ArgValue(e.Args, "--theme") is { } snapTheme)
            vm.ThemeModeOverride = snapTheme;
        if (snapshot != null && ArgValue(e.Args, "--nav") is { } snapNav)
            vm.NavLayoutOverride = snapNav;
        if (snapshot != null && (e.Args.Contains("--winter") || e.Args.Contains("--summer")))
            vm.SeasonOverride = e.Args.Contains("--winter");
        if (snapshot != null && ArgValue(e.Args, "--palette") is { } snapPalette)
            vm.PaletteOverride = snapPalette;
        await vm.InitializeAsync();
        vm.LoadThemeSettings();
        if (snapshot != null && e.Args.Contains("--home-servers"))
            vm.HomeServersOpen = true;
        // Оформление — до первого окна: стили читают цвета один раз, при создании.
        ApplyTheme();
        vm.ThemeChanged += ReopenWithTheme;

        if (snapshot != null)
        {
            await SnapshotAsync(EnsureWindow(), snapshot, ArgValue(e.Args, "--tab"), ArgValue(e.Args, "--sub"), ArgValue(e.Args, "--width"), ArgValue(e.Args, "--height"));
            return;
        }

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        systemThemeHooked = true;

        tray = new TrayIcon(vm, ShowMainWindow, () => _ = ExitAsync());
        // Пока пользователь смотрит на окно, всплывающие уведомления не нужны: всё видно и так.
        vm.Notification += (title, text) =>
        {
            if (window is not { IsActive: true })
                tray.ShowBalloon(title, text);
        };
        // Новая версия обязательна: окно с требованием обновиться выходит на передний план.
        vm.UpdateRequiredShown += ShowMainWindow;
        vm.ExitRequested += () => _ = ExitAsync();
        releaseTimer = new DispatcherTimer { Interval = ReleaseDelay };
        releaseTimer.Tick += (_, _) => ReleaseHiddenWindow();
        // Закрыли окно, не обновившись, — через некоторое время оно появится снова.
        nagTimer = new DispatcherTimer { Interval = NagInterval };
        nagTimer.Tick += (_, _) =>
        {
            if (vm.RequiredUpdate != null && window is not { IsVisible: true })
                ShowMainWindow();
        };
        nagTimer.Start();
        hotkey = new GlobalHotkey(() => _ = vm.ToggleConnectCommand.ExecuteAsync(null));
        ApplyHotkey();
        vm.HotkeyChanged += ApplyHotkey;
        if (!e.Args.Contains("--tray"))
            ShowMainWindow();
        MainViewModel.RegisterLinkScheme();
        _ = vm.CheckUpdateOnStartAsync();
        if (link != null)
            await vm.HandleLinkAsync(link, fromOutside: true);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || exiting || vm == null)
            return;
        Dispatcher.BeginInvoke(() => vm?.NotifySystemThemeChanged(), DispatcherPriority.Background);
    }

    private void ApplyHotkey()
    {
        if (hotkey == null || vm == null)
            return;
        try
        {
            if (!hotkey.Set(GlobalHotkey.Parse(vm.HotkeyText)))
                vm.HotkeyError = $"Сочетание {vm.HotkeyText} уже занято другой программой — выберите другое.";
        }
        catch (FormatException ex)
        {
            vm.HotkeyError = ex.Message;
        }
    }

    /// <summary>Ссылка от второго запуска для первого (файл рядом с данными; живёт секунды).</summary>
    private static string PendingLinkPath => Path.Combine(Product.DataDir(Environment.SpecialFolder.LocalApplicationData), "pending-link.txt");

    /// <summary>Второй запуск не открывает второе окно, а показывает окно первого (и передаёт ему ссылку).</summary>
    private bool BecomeSingleInstance(string? link)
    {
        instance = new Mutex(true, InstanceName, out var first);
        if (!first)
        {
            if (link != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(PendingLinkPath)!);
                    File.WriteAllText(PendingLinkPath, link);
                }
                catch (IOException)
                {
                }
            }
            try
            {
                using var other = EventWaitHandle.OpenExisting(InstanceName + ".Show");
                other.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }
            instance.Dispose();
            instance = null;
            return false;
        }
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
        var signal = showSignal;
        new Thread(() =>
        {
            while (signal.WaitOne())
                Dispatcher.BeginInvoke(async () =>
                {
                    ShowMainWindow();
                    if (TakePendingLink() is { } pending && vm != null)
                        await vm.HandleLinkAsync(pending, fromOutside: true);
                });
        }) { IsBackground = true, Name = "Show signal" }.Start();
        return true;
    }

    private static string? TakePendingLink()
    {
        try
        {
            if (!File.Exists(PendingLinkPath))
                return null;
            var text = File.ReadAllText(PendingLinkPath).Trim();
            File.Delete(PendingLinkPath);
            return MainViewModel.IsAppLink(text) ? text : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void ShowMainWindow()
    {
        if (vm == null || exiting)
            return;
        releaseTimer?.Stop();
        var w = EnsureWindow();
        w.Show();
        if (w.WindowState == WindowState.Minimized)
            w.WindowState = WindowState.Normal;
        w.Activate();
    }

    /// <summary>Сколько окно живёт спрятанным, прежде чем освободить его (быстро открыть снова — без задержки).</summary>
    private static readonly TimeSpan ReleaseDelay = TimeSpan.FromSeconds(30);

    /// <summary>Как часто возвращать окно «Нужно обновить», если его закрыли, не обновившись.</summary>
    private static readonly TimeSpan NagInterval = TimeSpan.FromMinutes(15);

    private DispatcherTimer? releaseTimer;
    private DispatcherTimer? nagTimer;

    /// <summary>
    /// Окно создаётся, только когда его показывают (запуск в трей — без окна вовсе). Всё состояние — в MainViewModel,
    /// так что новое окно открывается на той же странице.
    /// </summary>
    private MainWindow EnsureWindow()
    {
        if (window != null)
            return window;
        // Программа неделями живёт в трее: 1 декабря зимнее оформление появится в следующем открытом окне.
        ApplyTheme();
        window = new MainWindow(vm!);
        MainWindow = window;
        window.HiddenToTray += OnHiddenToTray;
        return window;
    }

    private void ApplyTheme()
    {
        if (vm == null)
            return;
        Themes.Apply(this, vm.ActiveThemeMode, vm.WantsWinter, vm.ActivePalette);
        vm.IsWinter = Themes.Winter == true;
    }

    /// <summary>Тему или зимний режим сменили: откладываем переоткрытие за пределы обработчика клика/списка.</summary>
    private void ReopenWithTheme()
    {
        if (vm == null || exiting || themeReopenPending)
            return;
        themeReopenPending = true;
        Dispatcher.BeginInvoke(ApplyReopenWithTheme, DispatcherPriority.Background);
    }

    private void ApplyReopenWithTheme()
    {
        themeReopenPending = false;
        if (vm == null || exiting)
            return;
        var wantsLight = Themes.ResolveIsLight(vm.ActiveThemeMode);
        if (Themes.IsLight == wantsLight && Themes.Winter == vm.WantsWinter && Themes.ThemeMode == vm.ActiveThemeMode)
            return;
        if (window is not { } old)
        {
            ApplyTheme();
            return;
        }
        var (left, top, width, height, maximized, visible) = (old.Left, old.Top, old.Width, old.Height, old.WindowState == WindowState.Maximized, old.IsVisible);
        // Закрываем и отвязываем старое окно от vm ДО создания нового, чтобы в одном процессе не жили два MainWindow с одним DataContext.
        window = null;
        old.HiddenToTray -= OnHiddenToTray;
        old.AllowClose = true;
        old.DataContext = null;
        if (ReferenceEquals(MainWindow, old))
            MainWindow = null;
        old.Close();

        var w = EnsureWindow();
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        (w.Left, w.Top, w.Width, w.Height) = (left, top, width, height);
        if (maximized)
            w.WindowState = WindowState.Maximized;
        if (visible)
            ShowMainWindow();
    }

    private void OnHiddenToTray()
    {
        releaseTimer?.Stop();
        releaseTimer?.Start();
        if (trayHintShown || tray == null)
            return;
        trayHintShown = true;
        tray.ShowBalloon($"{Brand.Name} работает в трее", "Подключение не прерывается. Открыть окно — щелчок по значку.");
    }

    /// <summary>
    /// Окно спрятано в трей: освобождаем его целиком — дерево элементов, картинки флагов, ресурсы отрисовки. Скрытое
    /// окно держало в памяти около 200 МБ; без него программа в трее занимает в разы меньше.
    /// </summary>
    private void ReleaseHiddenWindow()
    {
        releaseTimer?.Stop();
        if (window is not { } w || w.IsVisible || exiting)
            return;
        window = null;
        w.HiddenToTray -= OnHiddenToTray;
        w.AllowClose = true;
        w.DataContext = null;
        w.Close();
        if (ReferenceEquals(MainWindow, w))
            MainWindow = null;
        // Сборка мусора — когда окно действительно закрылось и интерфейс ничем не занят.
        Dispatcher.BeginInvoke(MemoryTrim.Run, DispatcherPriority.ApplicationIdle);
    }

    private async Task ExitAsync()
    {
        if (exiting)
            return;
        exiting = true;
        if (systemThemeHooked)
        {
            systemThemeHooked = false;
            Try(() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged);
        }
        releaseTimer?.Stop();
        nagTimer?.Stop();
        // Каждый шаг — отдельно: ошибка в одном (вызов из меню трея уходит в «_ =», исключение никто не увидит)
        // не должна оставить процесс без значка и без окна, но живым.
        Try(() => tray?.Dispose());
        if (vm != null)
        {
            try
            {
                await vm.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20));
            }
            catch (Exception e)
            {
                LogError("выход", e);
            }
        }
        Try(() => hotkey?.Dispose());
        Try(() =>
        {
            if (window != null)
            {
                window.AllowClose = true;
                window.DataContext = null;
                window.Close();
            }
        });
        Try(() => instance?.ReleaseMutex());
        Try(() => instance?.Dispose());
        Shutdown();
        // Страховка: если что-то ещё держит процесс (поток, окно), через несколько секунд он завершается сам.
        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ => Environment.Exit(0), TaskScheduler.Default);

        static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                LogError("выход", e);
            }
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Выход из Windows: режим прокси живёт в этом процессе — вернуть системный прокси прямо сейчас.
        if (WinInetProxy.HasPendingRestore)
            WinInetProxy.Restore();
        base.OnSessionEnding(e);
    }

    private async Task SnapshotAsync(MainWindow w, string path, string? tab, string? sub, string? width, string? height)
    {
        // Рисуем вне экрана.
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -20000;
        w.Top = 0;
        w.ShowActivated = false;
        if (int.TryParse(tab, out var index))
            w.SelectPage(index, sub);
        // Другой размер — проверить масштаб интерфейса.
        if (int.TryParse(width, out var wd))
            w.Width = wd;
        if (int.TryParse(height, out var h))
            w.Height = h;
        w.Show();
        await Task.Delay(TimeSpan.FromSeconds(2));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

        var content = (FrameworkElement)w.Content;
        var dpi = VisualTreeHelper.GetDpi(w);
        var size = new Size(content.ActualWidth, content.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(size));
        }
        var bitmap = new RenderTargetBitmap((int)(size.Width * dpi.DpiScaleX), (int)(size.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path))
            encoder.Save(file);
        await ExitAsync();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (IsRenderThreadFailure(e.Exception))
        {
            LogError("отрисовка", e.Exception);
            e.Handled = true;
            RecoverFromRenderFailure(e.Exception);
            return;
        }
        LogError("интерфейс", e.Exception);
        System.Windows.MessageBox.Show($"Ошибка в интерфейсе {Brand.Name}: {e.Exception.Message}", Brand.Name,
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        e.Handled = true;
    }

    /// <summary>
    /// Поток отрисовки WPF упал (0x88980406 и соседние коды MIL): в этом процессе он уже не восстановится.
    /// Перезапускаем только UI-процесс без отключения службы TUN, чтобы окно не зависало белым.
    /// </summary>
    private void RecoverFromRenderFailure(Exception ex)
    {
        if (exiting || snapshotMode)
        {
            Environment.Exit(1);
            return;
        }
        exiting = true;
        var wasVisible = window is { IsVisible: true };
        if (systemThemeHooked)
        {
            systemThemeHooked = false;
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
        }
        releaseTimer?.Stop();
        nagTimer?.Stop();
        if (WinInetProxy.HasPendingRestore)
        {
            try { WinInetProxy.Restore(); }
            catch (Exception e) { LogError("восстановление-прокси", e); }
        }
        try { tray?.Dispose(); } catch { }
        try { hotkey?.Dispose(); } catch { }
        try { instance?.ReleaseMutex(); } catch { }
        try { instance?.Dispose(); } catch { }
        instance = null;

        if (!recoveredFromRenderCrash && Environment.ProcessPath is { Length: > 0 } exe)
        {
            try
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false };
                start.ArgumentList.Add("--recovered");
                if (!wasVisible)
                    start.ArgumentList.Add("--tray");
                Process.Start(start);
                Environment.Exit(1);
                return;
            }
            catch (Exception restartError)
            {
                LogError("перезапуск-ui", restartError);
            }
        }

        System.Windows.MessageBox.Show(
            $"Сбой отрисовки окна {Brand.Name}: {ex.Message}\n\nПриложение будет закрыто (VPN в режиме службы продолжит работу).",
            Brand.Name, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        Environment.Exit(1);
    }

    internal static bool IsRenderThreadFailure(Exception? ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is AggregateException agg)
            {
                if (agg.InnerExceptions.Any(IsRenderThreadFailure))
                    return true;
            }
            if (current is COMException && current.HResult is UceErrRenderThreadFailure or UceErrChannelClosed or UceErrMilGeneric)
                return true;
            if (current.HResult is UceErrRenderThreadFailure or UceErrChannelClosed or UceErrMilGeneric)
                return true;
        }
        return false;
    }

    /// <summary>Ошибка в app-errors.log (%LOCALAPPDATA%\CupOfTea) — попадает в диагностику.</summary>
    private static void LogError(string where, Exception e)
    {
        try
        {
            var dir = Product.DataDir(Environment.SpecialFolder.LocalApplicationData);
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "app-errors.log"), $"{DateTime.Now:O} [{where}] {e}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

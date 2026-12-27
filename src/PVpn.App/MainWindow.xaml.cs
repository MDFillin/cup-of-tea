using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace PVpn.App;

/// <summary>
/// Окно: верхний заголовок с капсулой управления окном, левый вертикальный рельс навигации, командная палитра (Ctrl+K),
/// страницы (Pages\*), строка статуса и экран обязательного обновления. Состояние — в MainViewModel, поэтому окно можно
/// закрыть и создать заново при смене темы (см. App).
/// </summary>
public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel vm;

    /// <summary>true — закрыть окно по-настоящему (выход из приложения), иначе окно прячется в трей.</summary>
    public bool AllowClose { get; set; }

    /// <summary>Окно спрятали в трей.</summary>
    public event Action? HiddenToTray;

    public MainWindow(MainViewModel vm)
    {
        this.vm = vm;
        DataContext = vm;
        InitializeComponent();
        StateChanged += (_, _) => UpdateMaximizeGlyph();
        UpdateMaximizeGlyph();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
        }
        base.OnClosing(e);
    }

    /// <summary>Открыть страницу (для снимков окна): номер в меню и, для настроек, имя страницы.</summary>
    public void SelectPage(int index, string? settingsPage = null)
    {
        vm.Page = index;
        vm.SettingsPage = settingsPage;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximizeGlyph()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.ToolTip = maximized ? "Восстановить" : "Развернуть";
    }

    private void DismissNotice_Click(object sender, RoutedEventArgs e) => vm.Notice = null;

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsInsideInteractiveHeaderControl(e.OriginalSource as DependencyObject))
            return;
        if (e.ClickCount == 2 && ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            e.Handled = true;
            return;
        }
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            e.Handled = true;
        }
    }

    private bool IsInsideInteractiveHeaderControl(DependencyObject? source)
    {
        for (var current = source; current != null; current = GetParent(current))
        {
            if (ReferenceEquals(current, TopNavPill) || ReferenceEquals(current, TitleBar)
                || ReferenceEquals(current, Logo) || ReferenceEquals(current, SearchTriggerButton))
                return true;
        }
        return false;

        static DependencyObject? GetParent(DependencyObject obj) =>
            obj is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(obj)
                : LogicalTreeHelper.GetParent(obj);
    }

    private void CommandBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        vm.CloseCommandPaletteCommand.Execute(null);
        e.Handled = true;
    }

    private void CommandListItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _ = vm.PickSelectedCommandServerAsync();
        e.Handled = true;
    }

    // ───────────── Пасхалки и горячие клавиши окна ─────────────

    private void Logo_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (vm.LogoClicked())
            Wobble();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            vm.ToggleCommandPaletteCommand.Execute(null);
            if (vm.CommandPaletteOpen)
                Dispatcher.BeginInvoke(() => CommandSearchBox.Focus(), DispatcherPriority.Input);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && vm.CommandPaletteOpen)
        {
            vm.CloseCommandPaletteCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (vm.CommandPaletteOpen)
        {
            if (e.Key == Key.Down)
            {
                vm.MoveCommandSelection(1);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                vm.MoveCommandSelection(-1);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                _ = vm.PickSelectedCommandServerAsync();
                e.Handled = true;
                return;
            }
        }
        base.OnPreviewKeyDown(e);
        // В полях ввода код не ловим: стрелки и буквы там нужны для дела.
        if (e.OriginalSource is not System.Windows.Controls.Primitives.TextBoxBase && vm.SecretKey(e.Key))
            Wobble();
    }

    /// <summary>Логотип качается, как чашка на блюдце.</summary>
    private void Wobble()
    {
        if (!Motion.Enabled || Logo.RenderTransform is not RotateTransform rotate)
            return;
        var wobble = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(700) };
        foreach (var (angle, ms) in new[] { (-14.0, 90), (12.0, 200), (-8.0, 320), (5.0, 440), (-2.0, 560), (0.0, 700) })
            wobble.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(angle, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        rotate.BeginAnimation(RotateTransform.AngleProperty, wobble);
    }
}

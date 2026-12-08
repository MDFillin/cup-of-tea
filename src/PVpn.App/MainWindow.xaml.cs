using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace PVpn.App;

/// <summary>
/// Окно: верхняя панель навигации, командная палитра (Ctrl+K), страницы (Pages\*), строка сообщений и экран
/// обязательного обновления. Состояние — в MainViewModel, поэтому окно можно закрыть и создать заново (см. App).
/// </summary>
public partial class MainWindow : FluentWindow
{
    /// <summary>Размер, под который нарисован интерфейс: окно больше — всё крупнее.</summary>
    private const double BaseWidth = 1100, BaseHeight = 680;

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
        SizeChanged += (_, _) => ApplyScale();
    }

    /// <summary>Интерфейс растёт вместе с окном (одинаково по ширине и высоте), но не мельче 0,9.</summary>
    private void ApplyScale()
    {
        var scale = Math.Clamp(Math.Min(ActualWidth / BaseWidth, ActualHeight / BaseHeight), 0.9, 2.0);
        Scaled.LayoutTransform = Math.Abs(scale - 1) < 0.01 ? Transform.Identity : new ScaleTransform(scale, scale);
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

    private void DismissNotice_Click(object sender, RoutedEventArgs e) => vm.Notice = null;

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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PVpn.App.Pages;

public partial class HomePage : UserControl
{
    private MainViewModel? subscribed;

    public HomePage()
    {
        InitializeComponent();
        // Пасхалка: снег из середины главной (MainViewModel.Celebrate).
        Loaded += (_, _) => Subscribe(DataContext as MainViewModel);
        DataContextChanged += (_, _) => Subscribe(DataContext as MainViewModel);
        Unloaded += (_, _) => Unsubscribe();
    }

    private void Subscribe(MainViewModel? vm)
    {
        if (ReferenceEquals(subscribed, vm))
            return;
        Unsubscribe();
        subscribed = vm;
        if (subscribed != null)
            subscribed.Celebrate += OnCelebrate;
    }

    private void Unsubscribe()
    {
        if (subscribed != null)
            subscribed.Celebrate -= OnCelebrate;
        subscribed = null;
    }

    private void OnCelebrate()
    {
        if (Snow.IsVisible)
            Snow.Burst(new Point(Snow.ActualWidth / 2, Snow.ActualHeight * 0.4), 60);
    }

    /// <summary>Зимой щелчок по пустому месту главной — снежок.</summary>
    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Root) && Snow.IsVisible)
            Snow.Burst(e.GetPosition(Snow));
    }

    /// <summary>Двойной щелчок по серверу в быстром списке: выбрать и сразу подключиться.</summary>
    private void ServerRow_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileItem item })
        {
            subscribed?.PickAndConnectServerCommand.Execute(item);
            e.Handled = true;
        }
    }
}

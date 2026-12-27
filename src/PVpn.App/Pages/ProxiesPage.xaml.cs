using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PVpn.App.Pages;

public partial class ProxiesPage : UserControl
{
    private const int DoubleClickMs = 350;
    private ProfileItem? lastClickItem;
    private long lastClickAt;

    public ProxiesPage() => InitializeComponent();

    private MainViewModel Vm => (MainViewModel)DataContext;

    /// <summary>Двойной щелчок по прокси: подключиться к нему или переключиться, если соединение уже активно.</summary>
    private async void ProxyList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ProxyList, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: ProfileItem item })
            return;
        var now = Environment.TickCount64;
        if (item == lastClickItem && now - lastClickAt <= DoubleClickMs)
        {
            lastClickItem = null;
            await Vm.SwitchServerAsync(item.Profile.Id, connectIfOff: true);
            return;
        }
        lastClickItem = item;
        lastClickAt = now;
    }

    private void ClearProxySearch_Click(object sender, RoutedEventArgs e)
    {
        Vm.ProxyFilter = "";
        ProxySearchBox.Focus();
    }

    private void ProxySearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(Vm.ProxyFilter))
        {
            Vm.ProxyFilter = "";
            e.Handled = true;
        }
    }
}

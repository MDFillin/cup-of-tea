using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PVpn.Core.Profiles;
using UiBackdropType = Wpf.Ui.Controls.WindowBackdropType;
using UiCornerPreference = Wpf.Ui.Controls.WindowCornerPreference;
using UiFluentWindow = Wpf.Ui.Controls.FluentWindow;
using UiTextBox = Wpf.Ui.Controls.TextBox;
using UiTitleBar = Wpf.Ui.Controls.TitleBar;

namespace PVpn.App;

/// <summary>Правка сервера: имя и ссылка. Ссылка проверяется разбором; Id сервера сохраняется.</summary>
internal sealed class EditProfileWindow : UiFluentWindow
{
    private readonly UiTextBox nameBox;
    private readonly UiTextBox linkBox;
    private readonly TextBlock error;
    private readonly Profile original;

    /// <summary>Изменённый сервер (после «Сохранить»).</summary>
    public Profile? Result { get; private set; }

    public EditProfileWindow(Profile profile, bool fromSubscription)
    {
        original = profile;
        Title = profile is ProxyProfile ? "Изменить прокси" : "Изменить сервер";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = UiBackdropType.None;
        WindowCornerPreference = UiCornerPreference.Round;
        SetResourceReference(BackgroundProperty, "BgPaperBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        SetResourceReference(FontFamilyProperty, "FontUi");
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        var nameLabel = new TextBlock
        {
            Text = "Имя",
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 0, 0, 6),
        };
        nameLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        nameBox = new UiTextBox
        {
            Text = profile.Name,
            PlaceholderText = profile is ProxyProfile ? "Название прокси" : "Название сервера",
            Margin = new Thickness(0, 0, 0, 14),
        };

        var linkLabel = new TextBlock
        {
            Text = profile is ProxyProfile
                ? "Ссылка (socks5://, http:// или https://)"
                : "Ссылка (vless:// или hy2://) — например, после смены ключа на сервере",
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        linkLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        linkBox = new UiTextBox
        {
            Text = profile.SourceLink,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = false,
            Height = 96,
            FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 8),
        };
        linkBox.SetResourceReference(Control.FontFamilyProperty, "FontMono");

        error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Foreground = StatusBrushes.Error,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed,
        };

        var cardContent = new StackPanel();
        cardContent.Children.Add(nameLabel);
        cardContent.Children.Add(nameBox);
        cardContent.Children.Add(linkLabel);
        cardContent.Children.Add(linkBox);

        if (fromSubscription)
        {
            var warningBanner = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = StatusBrushes.BusySoft,
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 4, 0, 4),
                Child = new TextBlock
                {
                    Text = "Сервер из подписки: при её обновлении изменения ссылки заменятся данными панели, а переименованный сервер появится заново под прежним именем.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = StatusBrushes.Busy,
                },
            };
            cardContent.Children.Add(warningBanner);
        }

        cardContent.Children.Add(error);

        var card = new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20),
            Child = cardContent,
        };
        card.SetResourceReference(Border.BackgroundProperty, "BgSurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderGlassBrush");

        var cancel = new Button
        {
            Content = "Отмена",
            IsCancel = true,
            MinWidth = 100,
        };
        if (TryFindResource("SecondaryButton") is Style secondaryStyle)
            cancel.Style = secondaryStyle;

        var save = new Button
        {
            Content = "Сохранить",
            IsDefault = true,
            MinWidth = 118,
            Margin = new Thickness(8, 0, 0, 0),
        };
        if (TryFindResource("PrimaryButton") is Style primaryStyle)
            save.Style = primaryStyle;
        save.Click += (_, _) => Save();

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
            Children = { cancel, save },
        };

        var body = new StackPanel
        {
            Margin = new Thickness(20, 4, 20, 20),
            Children = { card, footer },
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new UiTitleBar
        {
            Title = Title,
            ShowMinimize = false,
            ShowMaximize = false,
        };
        Grid.SetRow(titleBar, 0);
        Grid.SetRow(body, 1);
        root.Children.Add(titleBar);
        root.Children.Add(body);
        Content = root;
    }

    private void Save()
    {
        try
        {
            var parsed = LinkParser.Parse(linkBox.Text.Trim());
            if (original is ProxyProfile && parsed is not ProxyProfile)
                throw new LinkParseException("Для прокси нужна ссылка socks5://, http:// или https://");
            if (original is not ProxyProfile && parsed is ProxyProfile)
                throw new LinkParseException("Ссылки прокси (socks5://, http://, https://) добавляются на вкладке «Прокси»");
            var name = string.IsNullOrWhiteSpace(nameBox.Text) ? parsed.Name : nameBox.Text.Trim();
            Result = parsed with
            {
                Id = original.Id,
                Name = name,
                SubscriptionId = original.SubscriptionId,
                // Имя в ссылке — то же, что в списке: так его увидит и тот, кому ссылку передадут (экспорт, QR).
                SourceLink = WithName(parsed.SourceLink, name),
            };
            DialogResult = true;
        }
        catch (LinkParseException e)
        {
            error.Text = e.Message;
            error.Visibility = Visibility.Visible;
        }
    }

    internal static string WithName(string link, string name)
    {
        var hash = link.IndexOf('#');
        return (hash < 0 ? link : link[..hash]) + "#" + Uri.EscapeDataString(name);
    }
}

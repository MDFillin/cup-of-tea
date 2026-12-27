using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using UiBackdropType = Wpf.Ui.Controls.WindowBackdropType;
using UiCornerPreference = Wpf.Ui.Controls.WindowCornerPreference;
using UiFluentWindow = Wpf.Ui.Controls.FluentWindow;
using UiTitleBar = Wpf.Ui.Controls.TitleBar;

namespace PVpn.App;

/// <summary>Ссылка сервера QR-кодом — перенести в клиент на телефоне или на другой ПК.</summary>
internal sealed class QrWindow : UiFluentWindow
{
    public QrWindow(string name, string link)
    {
        Title = $"QR — {name}";
        SizeToContent = SizeToContent.WidthAndHeight;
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

        var qrImage = new Image
        {
            Source = QrCodes.Encode(link),
            Width = 320,
            Height = 320,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(qrImage, BitmapScalingMode.NearestNeighbor);

        // Белая тихая зона вокруг QR гарантирует уверенное сканирование и в тёмной теме.
        var qrFrame = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = qrImage,
        };

        var hint = new TextBlock
        {
            Text = "В коде — ключ доступа к серверу. Не показывайте его посторонним и не выкладывайте снимок.",
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            FontSize = 12.5,
            Width = 348,
            Margin = new Thickness(0, 14, 0, 0),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        var copy = new Button
        {
            Content = "Скопировать ссылку",
            MinWidth = 170,
        };
        if (TryFindResource("PrimaryButton") is Style primaryStyle)
            copy.Style = primaryStyle;
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(link);
                copy.Content = "Скопировано";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                copy.Content = "Буфер обмена занят";
            }
        };

        var close = new Button
        {
            Content = "Закрыть",
            IsCancel = true,
            MinWidth = 96,
            Margin = new Thickness(8, 0, 0, 0),
        };
        if (TryFindResource("SecondaryButton") is Style secondaryStyle)
            close.Style = secondaryStyle;

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0),
            Children = { copy, close },
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20),
            Margin = new Thickness(20, 4, 20, 20),
            Child = new StackPanel
            {
                Children = { qrFrame, hint, actions },
            },
        };
        card.SetResourceReference(Border.BackgroundProperty, "BgSurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderGlassBrush");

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
        Grid.SetRow(card, 1);
        root.Children.Add(titleBar);
        root.Children.Add(card);
        Content = root;
    }
}

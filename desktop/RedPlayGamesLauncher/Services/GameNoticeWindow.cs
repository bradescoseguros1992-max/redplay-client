using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RedPlayGamesLauncher.Services;

internal sealed class GameNoticeWindow : Window
{
    public GameNoticeWindow(string title, string message)
    {
        Title = "Aviso Brasil Play Red";
        Width = 560;
        Height = 122;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var screen = Screens.Primary?.Bounds;
        if (screen is not null)
        {
            Position = new PixelPoint(
                screen.Value.X + Math.Max(0, (screen.Value.Width - 560) / 2),
                screen.Value.Y + 24);
        }

        var body = new StackPanel { Spacing = 5 };
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        body.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12,
            Foreground = Brush("#E2E4E9"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 62
        });
        Content = new Border
        {
            Background = Brush("#E0161014"),
            BorderBrush = Brush("#E5252A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(18, 13),
            Child = body
        };

        Opened += (_, _) => WindowsWindowEffects.ApplyNoActivate(this);
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}

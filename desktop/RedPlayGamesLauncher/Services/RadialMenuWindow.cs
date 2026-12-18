using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

internal sealed class RadialMenuWindow : Window
{
    private const double WindowSize = 360;
    private const double Center = WindowSize / 2;
    private const double SliceRadius = 112;
    private readonly IntPtr _gameWindow;
    private readonly Action _closed;
    private int _cursorShowCalls;
    private bool _hasOriginalCursorClip;
    private CursorClipRectangle _originalCursorClip;

    public RadialMenuWindow(
        IEnumerable<HotkeyBind> binds,
        Action<string> selectCommand,
        IntPtr gameWindow,
        Action closed)
    {
        _gameWindow = gameWindow;
        _closed = closed;
        Title = "Brasil Play Red — Menu Radial";
        Width = WindowSize;
        Height = WindowSize;
        MinWidth = WindowSize;
        MinHeight = WindowSize;
        MaxWidth = WindowSize;
        MaxHeight = WindowSize;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var canvas = new Canvas
        {
            Width = WindowSize,
            Height = WindowSize,
            Background = Brushes.Transparent
        };
        var circle = new Border
        {
            Width = 330,
            Height = 330,
            CornerRadius = new CornerRadius(165),
            Background = Brush("#E0161014"),
            BorderBrush = Brush("#E5252A"),
            BorderThickness = new Thickness(1.5)
        };
        Canvas.SetLeft(circle, 15);
        Canvas.SetTop(circle, 15);
        canvas.Children.Add(circle);

        var entries = binds
            .Where(bind => BindService.IsSupportedKeyName(bind.Key) &&
                           IsSafeCommand(bind.Command))
            .Take(6)
            .ToArray();

        if (entries.Length == 0)
        {
            var empty = new TextBlock
            {
                Text = "Cadastre comandos na aba Binds",
                Foreground = Brush("#E2E4E9"),
                FontSize = 12,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Canvas.SetLeft(empty, 75);
            Canvas.SetTop(empty, 123);
            canvas.Children.Add(empty);
        }

        for (var index = 0; index < entries.Length; index++)
        {
            var bind = entries[index];
            var command = NormalizeCommand(bind.Command);
            var angle = -Math.PI / 2 + index * Math.PI * 2 / entries.Length;
            var x = Center + Math.Cos(angle) * SliceRadius - 45;
            var y = Center + Math.Sin(angle) * SliceRadius - 39;
            var content = CreateSliceContent(command);
            var button = new Button
            {
                Width = 90,
                Height = 78,
                Padding = new Thickness(4),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = content,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Tag = command
            };
            button.Click += (_, _) => selectCommand((string)button.Tag!);
            Canvas.SetLeft(button, x);
            Canvas.SetTop(button, y);
            canvas.Children.Add(button);
        }

        var close = new Button
        {
            Content = "FECHAR",
            Width = 82,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = Brush("#E5252A"),
            BorderBrush = Brush("#FF5A5F"),
            Foreground = Brushes.White,
            FontWeight = FontWeight.Bold,
            FontSize = 11
        };
        close.Click += (_, _) => Close();
        Canvas.SetLeft(close, Center - 41);
        Canvas.SetTop(close, Center - 17);
        canvas.Children.Add(close);

        var closeX = new Button
        {
            Content = "×",
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Background = Brush("#E5252A"),
            BorderBrush = Brush("#FF5A5F"),
            Foreground = Brushes.White,
            FontWeight = FontWeight.Bold,
            FontSize = 18
        };
        closeX.Click += (_, _) => Close();
        Canvas.SetLeft(closeX, 292);
        Canvas.SetTop(closeX, 30);
        canvas.Children.Add(closeX);

        Content = canvas;
        Opened += (_, _) =>
        {
            WindowsWindowEffects.ApplyNoActivateToolWindow(this);
            WindowsWindowEffects.PositionLeftCenter(this, _gameWindow);
            _hasOriginalCursorClip =
                WindowsWindowEffects.ReleaseCursorClip(out _originalCursorClip);
            MakeCursorVisible();
        };
        Closed += (_, _) =>
        {
            RestoreCursorVisibility();
            if (_hasOriginalCursorClip)
                WindowsWindowEffects.RestoreCursorClip(_originalCursorClip);
            _closed();
        };
        PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            {
                args.Handled = true;
                Close();
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                Close();
                args.Handled = true;
            }
        };
    }

    private void MakeCursorVisible()
    {
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var count = WindowsWindowEffects.SetCursorVisible(visible: true);
            _cursorShowCalls++;
            if (count >= 0)
                break;
        }
    }

    private void RestoreCursorVisibility()
    {
        while (_cursorShowCalls > 0)
        {
            WindowsWindowEffects.SetCursorVisible(visible: false);
            _cursorShowCalls--;
        }
    }

    private static StackPanel CreateSliceContent(string command)
    {
        var iconPath = IconForCommand(command);
        var panel = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        if (iconPath is not null)
        {
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(iconPath),
                Width = 26,
                Height = 26,
                Stretch = Stretch.Uniform,
                Fill = Brush("#FFFFFF"),
                Stroke = Brush("#FFFFFF"),
                StrokeThickness = 1.6,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
            };
            panel.Children.Add(icon);
        }

        panel.Children.Add(new TextBlock
        {
            Text = ShortCommand(command),
            Foreground = Brushes.White,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        });
        return panel;
    }

    private static string? IconForCommand(string command)
    {
        var normalized = RemoveDiacritics(command.ToLowerInvariant());
        if (HasAny(normalized, "abastecer", "gasolina", "posto"))
            return "M 9,5 L 27,5 L 27,38 L 9,38 Z M 12,9 L 24,9 L 24,19 L 12,19 Z M 27,12 L 33,12 L 36,17 L 36,33 L 32,33 L 32,20 L 27,20 M 14,38 L 14,42 M 23,38 L 23,42";
        if (HasAny(normalized, "farol", "luz", "neon"))
            return "M 8,8 L 27,4 L 34,16 L 27,28 L 8,24 Z M 3,12 L 8,12 M 3,20 L 8,20 M 13,14 L 26,11 M 13,19 L 26,21";
        if (HasAny(normalized, "porta", "malas", "capo", "trancar", "carro"))
            return "M 4,26 L 8,15 L 14,10 L 30,10 L 36,16 L 39,26 L 39,32 L 4,32 Z M 9,25 L 34,25 M 12,32 L 12,36 M 31,32 L 31,36 M 10,17 L 33,17";
        var commandName = normalized.TrimStart('/').Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (commandName is "ab" or "aa" ||
            HasAny(normalized, "abordar", "policia", "render", "algemar"))
            return "M 20,2 L 37,8 L 36,23 C 35,33 28,40 20,44 C 12,40 5,33 4,23 L 3,8 Z M 20,10 L 20,33 M 10,19 L 30,19";
        if (HasAny(normalized, "loja", "comprar", "vip"))
            return "M 4,7 L 8,7 L 12,27 L 31,27 L 36,13 L 11,13 M 14,32 A 2,2 0 1 0 14,36 A 2,2 0 1 0 14,32 M 29,32 A 2,2 0 1 0 29,36 A 2,2 0 1 0 29,32";
        if (HasAny(normalized, "anim", "aa", "dancar"))
            return "M 20,5 A 5,5 0 1 0 20,15 A 5,5 0 1 0 20,5 M 20,16 L 20,29 M 20,19 L 9,26 M 20,19 L 31,26 M 20,29 L 11,41 M 20,29 L 29,41";
        return null;
    }

    private static bool HasAny(string value, params string[] keywords) =>
        keywords.Any(keyword => keyword.Length > 2 &&
                                value.Contains(keyword, StringComparison.Ordinal));

    private static string RemoveDiacritics(string value)
    {
        var decomposed = value.Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(character =>
            System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) !=
            System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    private static string NormalizeCommand(string command)
    {
        var trimmed = command.Trim();
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    private static string ShortCommand(string command)
    {
        var value = command.TrimStart('/');
        return value.Length > 13 ? value[..12] + "…" : value;
    }

    private static bool IsSafeCommand(string command)
    {
        var value = command.Trim().TrimStart('/');
        return value.Length is > 0 and <= 64 &&
               value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '/');
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using RedPlayGamesLauncher.Services;

namespace RedPlayGamesLauncher;

public partial class App : Application
{
    private TrayIcon? _trayIcon;

    internal void ShowNativeNotification(Window owner, string title, string message) =>
        NativeTrayNotificationService.Show(owner, title, message);

    public override void Initialize()
    {
        try
        {
            AvaloniaXamlLoader.Load(this);
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Falha ao carregar App.axaml e seus estilos", exception);
            Styles.Clear();
            try
            {
                Styles.Add(new FluentTheme());
            }
            catch (Exception fallbackException)
            {
                Program.ReportRecoverable("Falha ao carregar o tema Fluent de fallback", fallbackException);
            }
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = SettingsStore.Load();
            var window = new MainWindow(settings);
            desktop.MainWindow = window;
            window.Opened += (_, _) =>
            {
                InitializeShellAfterWindowVisible(window, desktop);
                _ = Task.Run(CreateDesktopShortcutSafely);
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void CreateDesktopShortcutSafely()
    {
        try
        {
            DesktopShortcutService.EnsureShortcut();
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Falha ao criar o atalho do Brasil Play Red", exception);
        }
    }

    private void InitializeShellAfterWindowVisible(
        MainWindow window,
        IClassicDesktopStyleApplicationLifetime desktop)
    {
        WindowIcon icon;
        try
        {
            using var iconStream = AssetLoader.Open(
                new Uri("avares://BrasilPlayRedLauncher/Assets/BrasilPlayRedLauncher.ico"));
            icon = new WindowIcon(iconStream);
            window.Icon = icon;
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Falha ao carregar o ícone da janela", exception);
            return;
        }

        try
        {
            _trayIcon = CreateTrayIcon(icon, window, desktop);
            TrayIcon.SetIcons(this, new TrayIcons { _trayIcon });
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Falha ao inicializar o ícone da bandeja", exception);
        }
    }

    private static TrayIcon CreateTrayIcon(
        WindowIcon icon,
        MainWindow window,
        IClassicDesktopStyleApplicationLifetime desktop)
    {
        var menu = new NativeMenu();
        var openItem = new NativeMenuItem("Abrir Brasil Play Red");
        openItem.Click += (_, _) =>
        {
            window.Show();
            window.ShowInTaskbar = true;
            window.WindowState = WindowState.Normal;
            window.Activate();
        };
        var exitItem = new NativeMenuItem("Sair totalmente");
        exitItem.Click += (_, _) =>
        {
            window.AllowExit();
            desktop.Shutdown();
        };
        menu.Items.Add(openItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        var tray = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "Brasil Play Red",
            Menu = menu,
            IsVisible = true
        };
        tray.Clicked += (_, _) =>
        {
            window.Show();
            window.ShowInTaskbar = true;
            window.WindowState = WindowState.Normal;
            window.Activate();
        };
        return tray;
    }
}

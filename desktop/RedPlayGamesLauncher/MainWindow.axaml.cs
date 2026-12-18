using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Input;
using RedPlayGamesLauncher.Models;
using RedPlayGamesLauncher.Services;

namespace RedPlayGamesLauncher;

public partial class MainWindow : Window
{
    private readonly LauncherSettings _settings;
    private readonly ServerQueryService _serverQuery = new();
    private readonly IntegrityService _integrity = new();
    private readonly BindService _bindService = new();
    private readonly RemoteVersionService _remoteVersionService = new();
    private readonly ObservableCollection<HotkeyBind> _binds = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _remoteUpdateSemaphore = new(1, 1);
    private CancellationTokenSource? _installCancellation;
    private CancellationTokenSource? _gameNoticeCancellation;
    private GameNoticeWindow? _gameNoticeWindow;
    private RadialMenuWindow? _radialMenuWindow;
    private RemoteVersionInfo? _latestRemoteInfo;
    private bool _allowExit;
    private bool _startupTasksStarted;
    private bool _launcherUpdateAttempted;
    private Process? _gameProcess;
    private string _voiceConfigurationNotice = "";
    private CancellationTokenSource? _toastCancellation;
    private bool _isCapturingBindKey;

    public MainWindow(LauncherSettings settings)
    {
        InitializeComponent();
        _ = Task.Run(LoadBackgroundImageSafelyAsync);
        _settings = settings;

        NicknameInput.Text = _settings.Nickname;
        PlayButton.IsEnabled = _settings.LegalDocumentsAccepted;
        InstallButton.IsEnabled = _settings.LegalDocumentsAccepted;
        OpenPackagePageButton.IsEnabled = _settings.LegalDocumentsAccepted;

        BindKeyInput.ItemsSource = BindService.SupportedKeyNames;
        BindKeyInput.SelectedItem = "F2";
        RadialMenuKeyInput.ItemsSource = BindService.SupportedKeyNames
            .Concat(["MiddleClick"])
            .ToArray();
        RadialMenuKeyInput.SelectedItem = BindService.IsSupportedRadialKeyName(_settings.RadialMenuKey)
            ? _settings.RadialMenuKey
            : "Z";
        BindCommandInput.Text = "/";
        foreach (var bind in _settings.Binds)
            _binds.Add(new HotkeyBind { Key = bind.Key, Command = bind.Command });
        BindsList.ItemsSource = _binds;

        Closing += HandleClosing;
        KeyDown += CaptureBindKeyDown;
        _bindService.RadialMenuRequested += HandleRadialMenuRequested;
        _bindService.RadialMenuCloseRequested += HandleRadialMenuCloseRequested;
        Opened += async (_, _) => await HandleLegalAcceptanceAsync();
        UpdateInstallButton();
        SetActivePage("Home");
    }

    public MainWindow() : this(SettingsStore.Load()) { }

    internal void AllowExit() => _allowExit = true;

    private async Task HandleLegalAcceptanceAsync()
    {
        if (!_settings.LegalDocumentsAccepted)
        {
            var accepted = await new LegalAcceptanceWindow().ShowDialog<bool>(this);
            if (!accepted)
            {
                _allowExit = true;
                Close();
                return;
            }

            try
            {
                _settings.LegalDocumentsAccepted = true;
                SettingsStore.Save(_settings);
            }
            catch (Exception exception)
            {
                Program.ReportRecoverable("Não foi possível salvar o aceite dos documentos legais", exception);
                await ConfirmAsync(
                    "Não foi possível continuar",
                    "O aceite não pôde ser salvo neste computador. O launcher será fechado.",
                    "Fechar",
                    showCancel: false);
                _allowExit = true;
                Close();
                return;
            }
        }

        PlayButton.IsEnabled = true;
        InstallButton.IsEnabled = true;
        OpenPackagePageButton.IsEnabled = true;
        StartBackgroundTasksAfterWindowIsVisible();
    }

    private async Task LoadBackgroundImageSafelyAsync()
    {
        try
        {
            using var stream = AssetLoader.Open(
                new Uri("avares://BrasilPlayRedLauncher/Assets/launcher-bg.jpg"));
            await using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer).ConfigureAwait(false);
            var bitmap = await Task.Run(() =>
            {
                buffer.Position = 0;
                return new Bitmap(buffer);
            }).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (_lifetime.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    return;
                }

                BackgroundImage.Source = bitmap;
            });
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Falha ao carregar a imagem de fundo; usando fundo sólido", exception);
            Dispatcher.UIThread.Post(() =>
            {
                BackgroundImage.Source = null;
                BackgroundImage.IsVisible = false;
            });
        }
    }

    private void StartBackgroundTasksAfterWindowIsVisible()
    {
        if (_startupTasksStarted)
            return;

        _startupTasksStarted = true;
        _ = Task.Run(() => PollServerAsync(_lifetime.Token), _lifetime.Token);
        _ = Task.Run(RefreshIntegrityStatusAsync, _lifetime.Token);
        _ = Task.Run(() => PollRemoteVersionsAsync(_lifetime.Token), _lifetime.Token);
    }

    private async Task PollRemoteVersionsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var info = await _remoteVersionService.FetchAsync(cancellationToken).ConfigureAwait(false);
                _latestRemoteInfo = info;
                await HandleRemoteVersionInfoAsync(info, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                Program.ReportRecoverable("Falha ao consultar avisos e atualizações remotas", exception);
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                    break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private Task HandleRemoteVersionInfoAsync(
        RemoteVersionInfo info,
        CancellationToken cancellationToken)
    {
        var noticeIdentity = info.GetNoticeIdentity();
        var isNewNotice = info.NoticeActive &&
                          !string.IsNullOrWhiteSpace(info.NoticeMessage) &&
                          !noticeIdentity.Equals(_settings.LastRemoteNoticeHash, StringComparison.Ordinal);

        Dispatcher.UIThread.Post(() =>
        {
            RemoteNoticeCard.IsVisible = info.NoticeActive &&
                                         (!string.IsNullOrWhiteSpace(info.NoticeTitle) ||
                                          !string.IsNullOrWhiteSpace(info.NoticeMessage));
            RemoteNoticeTitle.Text = string.IsNullOrWhiteSpace(info.NoticeTitle)
                ? "Aviso da equipe Brasil Play Red"
                : info.NoticeTitle.Trim();
            RemoteNoticeMessage.Text = info.NoticeMessage.Trim();
            if (!RemoteNoticeCard.IsVisible)
                RemoteUpdateStatus.Text = "";

            if (!isNewNotice)
                return;

            _settings.LastRemoteNoticeHash = noticeIdentity;
            SettingsStore.Save(_settings);
            var title = string.IsNullOrWhiteSpace(info.NoticeTitle)
                ? "Aviso da equipe Brasil Play Red"
                : info.NoticeTitle.Trim();
            var message = info.NoticeMessage.Trim();
            if (IsVisible)
                return;

            if (BindService.IsGameWindowForeground())
                ShowGameNotice(title, message);
            else if (Application.Current is App app)
                app.ShowNativeNotification(this, title, message);
        });

        return ApplyRemoteUpdatesAsync(info, cancellationToken);
    }

    private async Task ApplyRemoteUpdatesAsync(
        RemoteVersionInfo info,
        CancellationToken cancellationToken)
    {
        if (IsGameClientRunning() || _installCancellation is not null)
            return;

        if (!await _remoteUpdateSemaphore.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            if (IsGameClientRunning() || _installCancellation is not null)
                return;

            if (info.LauncherVersionCode > CurrentLauncherVersionCode && !_launcherUpdateAttempted)
            {
                _launcherUpdateAttempted = true;
                Dispatcher.UIThread.Post(() =>
                {
                    RemoteNoticeCard.IsVisible = true;
                    RemoteNoticeTitle.Text = "Atualização do launcher";
                    RemoteUpdateStatus.Text = "Baixando a nova versão…";
                });

                try
                {
                    var stagedPath = await LauncherUpdateService.DownloadUpdateAsync(
                        info.LauncherLink,
                        info.LauncherSha256,
                        cancellationToken).ConfigureAwait(false);
                    LauncherUpdateService.StartApplyHelper(stagedPath);
                    Dispatcher.UIThread.Post(() =>
                    {
                        RemoteUpdateStatus.Text = "Atualização pronta. Reiniciando o launcher…";
                        _allowExit = true;
                        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                            desktop.Shutdown();
                    });
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    Program.ReportRecoverable("Falha ao atualizar o executável do launcher", exception);
                    Dispatcher.UIThread.Post(() =>
                        RemoteUpdateStatus.Text = $"Atualização do launcher indisponível: {exception.Message}");
                }
            }

            if (!IsNewerDataVersion(info.DataVersion, _settings.InstalledDataVersion))
                return;
            if (!RemoteVersionService.IsAllowedReleaseUrl(info.DataLink))
            {
                Dispatcher.UIThread.Post(() =>
                    RemoteUpdateStatus.Text = "O link de atualização dos arquivos não é um release autorizado.");
                return;
            }

            _installCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Dispatcher.UIThread.Post(() =>
            {
                RemoteNoticeCard.IsVisible = true;
                RemoteNoticeTitle.Text = "Atualização dos arquivos do jogo";
                RemoteUpdateStatus.Text = $"Atualizando para a versão {info.DataVersion}…";
                InstallButton.IsEnabled = false;
                InstallProgressBar.IsVisible = true;
                InstallProgressBar.IsIndeterminate = true;
                InstallProgressText.Text = "Preparando atualização automática…";
            });

            try
            {
                var installer = new GameInstallerService(_integrity);
                await Task.Run(() => installer.InstallOrUpdateAsync(
                    _settings.GameDirectory,
                    CreateInstallProgress(),
                    _installCancellation.Token,
                    info.DataLink,
                    info.DataVersion,
                    info.DataSha256), _installCancellation.Token).ConfigureAwait(false);
                _settings.InstalledDataVersion = info.DataVersion;
                SettingsStore.Save(_settings);
                Dispatcher.UIThread.Post(() =>
                {
                    RemoteUpdateStatus.Text = $"Arquivos atualizados para a versão {info.DataVersion}.";
                    InstallProgressBar.Value = 100;
                    InstallProgressBar.IsIndeterminate = false;
                    InstallProgressText.Text = "Atualização concluída.";
                    HomeStatusText.Text = "Os arquivos do cliente foram atualizados automaticamente.";
                    UpdateInstallButton();
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                Program.ReportRecoverable("Falha ao atualizar os arquivos do jogo", exception);
                Dispatcher.UIThread.Post(() =>
                    RemoteUpdateStatus.Text = $"Não foi possível atualizar os arquivos: {exception.Message}");
            }
            finally
            {
                _installCancellation.Dispose();
                _installCancellation = null;
                Dispatcher.UIThread.Post(() => InstallButton.IsEnabled = true);
            }
        }
        finally
        {
            _remoteUpdateSemaphore.Release();
        }
    }

    private static bool IsNewerDataVersion(string remoteVersion, string installedVersion)
    {
        if (!TryParseVersion(remoteVersion, out var remote) ||
            !TryParseVersion(installedVersion, out var installed))
            return false;
        return remote > installed;
    }

    private static int CurrentLauncherVersionCode =>
        typeof(MainWindow).Assembly.GetName().Version?.Major ?? 2;

    private static bool TryParseVersion(string value, out Version version)
    {
        var normalized = value.Trim().TrimStart('v', 'V');
        var components = normalized.Split('.');
        if (components.Length is >= 1 and <= 4 &&
            components.All(component => int.TryParse(component, out var number) && number >= 0))
        {
            while (components.Length < 3)
                normalized += ".0";
            if (Version.TryParse(normalized, out version!))
                return true;
        }
        if (Version.TryParse(normalized, out version!))
            return true;
        if (int.TryParse(normalized, out var integer) && integer >= 0)
        {
            version = new Version(integer, 0, 0);
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    private void ShowGameNotice(string title, string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _gameNoticeCancellation?.Cancel();
            _gameNoticeCancellation?.Dispose();
            _gameNoticeWindow?.Close();

            var cancellation = new CancellationTokenSource();
            _gameNoticeCancellation = cancellation;
            var window = new GameNoticeWindow(title, message);
            _gameNoticeWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_gameNoticeWindow, window))
                    _gameNoticeWindow = null;
            };
            window.Show();
            WindowsWindowEffects.ApplyNoActivate(window);
            _ = CloseGameNoticeAfterDelayAsync(window, cancellation.Token);
        });
    }

    private async Task CloseGameNoticeAfterDelayAsync(
        GameNoticeWindow window,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6), cancellationToken).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_gameNoticeWindow, window))
                {
                    window.Close();
                    _gameNoticeWindow = null;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Um aviso mais novo substituiu este banner.
        }
    }

    private void HandleRadialMenuRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!BindService.IsGameWindowForeground() || _lifetime.IsCancellationRequested)
            {
                _bindService.SetRadialMenuVisible(false);
                return;
            }

            var gameWindow = WindowsWindowEffects.GetForegroundWindowHandle();
            _radialMenuWindow = new RadialMenuWindow(
                _settings.Binds,
                command =>
                {
                    if (_radialMenuWindow?.IsVisible == true)
                        _radialMenuWindow.Close();
                    _ = SendSelectedBindToGameAsync(command);
                },
                gameWindow,
                () =>
                {
                    _radialMenuWindow = null;
                    _bindService.SetRadialMenuVisible(false);
                });
            _radialMenuWindow.Show();
        });
    }

    private async Task SendSelectedBindToGameAsync(string command)
    {
        for (var attempt = 0; attempt < 20 && !BindService.IsGameWindowForeground(); attempt++)
            await Task.Delay(25, _lifetime.Token);
        if (BindService.IsGameWindowForeground())
            await _bindService.SendCommandToGameAsync(command, _lifetime.Token);
    }

    private void HandleRadialMenuCloseRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_radialMenuWindow?.IsVisible == true)
                _radialMenuWindow.Close();
            else
                _bindService.SetRadialMenuVisible(false);
        });
    }

    private static bool IsGameClientRunning() =>
        IsProcessNameRunning("gta_sa") || IsProcessNameRunning("samp");

    private async Task PollServerAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (!cancellationToken.IsCancellationRequested)
        {
            ServerStatus status;
            try
            {
                status = await _serverQuery.QueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                status = ServerStatus.Offline(exception.Message);
            }

            Dispatcher.UIThread.Post(() => RenderServerStatus(status));
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                    break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void RenderServerStatus(ServerStatus status)
    {
        if (status.Online)
        {
            OnlineText.Text = "● ONLINE";
            OnlineText.Foreground = Brush("#73E2A8");
            OnlineBadge.Background = Brush("#1F293327");
            PlayersText.Text = $"{status.Players} / {status.MaxPlayers}";
            PingText.Text = $"{status.PingMs} ms";
            PingText.Foreground = Brush(status.PingMs < 100 ? "#73E2A8" : status.PingMs < 220 ? "#F4C66A" : "#F06A6E");
            TopStatusText.Text = "SERVIDOR ONLINE";
            TopStatusText.Foreground = Brush("#73E2A8");
            ServerDetailsStatus.Text = $"ONLINE • {status.Players}/{status.MaxPlayers} jogadores • {status.PingMs} ms";
        }
        else
        {
            OnlineText.Text = "● OFFLINE";
            OnlineText.Foreground = Brush("#F06A6E");
            OnlineBadge.Background = Brush("#2632302F");
            PlayersText.Text = "— / —";
            PingText.Text = "— ms";
            PingText.Foreground = Brush("#F4C66A");
            TopStatusText.Text = "SERVIDOR OFFLINE";
            TopStatusText.Foreground = Brush("#F06A6E");
            ServerDetailsStatus.Text = $"OFFLINE • {status.Message}";
        }
    }

    private async Task RefreshIntegrityStatusAsync()
    {
        var gameDirectory = _settings.GameDirectory;
        if (!Directory.Exists(gameDirectory))
        {
            Dispatcher.UIThread.Post(() =>
                HomeStatusText.Text = "Selecione uma pasta do jogo ou use Instalar / Atualizar.");
            return;
        }

        try
        {
            var findings = await Task.Run(
                () => _integrity.ScanAsync(gameDirectory, _lifetime.Token),
                _lifetime.Token).ConfigureAwait(false);
            var visibleFindings = findings.Where(item =>
                item.CanQuarantine || item.IsIntegrityMismatch || item.Category == "Integridade").ToArray();
            Dispatcher.UIThread.Post(() =>
                HomeStatusText.Text = visibleFindings.Length == 0
                    ? "Verificação local concluída."
                    : string.Join(" ", visibleFindings.Take(2).Select(item => item.Message)));
        }
        catch (Exception exception)
        {
            Dispatcher.UIThread.Post(() =>
                HomeStatusText.Text = $"Não foi possível verificar a pasta do jogo: {exception.Message}");
        }
    }

    private void UpdateInstallButton()
    {
        var directory = _settings.GameDirectory;
        var installed = File.Exists(Path.Combine(directory, "gta_sa.exe")) &&
                        File.Exists(Path.Combine(directory, "samp.exe"));
        PlayButton.Content = installed ? "JOGAR" : "INSTALAR JOGO";
        InstallButton.Content = installed ? "INSTALAR / ATUALIZAR ARQUIVOS DO SERVIDOR" : "BAIXAR E INSTALAR O JOGO";
    }

    private void SetActivePage(string page)
    {
        HomePage.IsVisible = page == "Home";
        ServersPage.IsVisible = page == "Servers";
        NewsPage.IsVisible = page == "News";
        StorePage.IsVisible = page == "Store";
        BindsPage.IsVisible = page == "Binds";

        var buttons = new Dictionary<Button, string>
        {
            [NavHome] = "Home",
            [NavBinds] = "Binds"
        };
        foreach (var (button, name) in buttons)
        {
            button.Background = Brush(name == page ? "#332A282D" : "#00151216");
            button.BorderBrush = Brush(name == page ? "#493D4348" : "#00151216");
        }
    }

    private void NavigateHome_Click(object? sender, RoutedEventArgs e) => SetActivePage("Home");
    private void NavigateServers_Click(object? sender, RoutedEventArgs e) => SetActivePage("Servers");
    private void NavigateNews_Click(object? sender, RoutedEventArgs e) => SetActivePage("News");
    private void NavigateStore_Click(object? sender, RoutedEventArgs e) => SetActivePage("Store");
    private void NavigateBinds_Click(object? sender, RoutedEventArgs e) => SetActivePage("Binds");

    private async void SettingsComingSoon_Click(object? sender, RoutedEventArgs e) =>
        await ShowToastAsync("Configurações avançadas em breve.");

    private async void Social_Click(object? sender, RoutedEventArgs e)
    {
        var name = (sender as Button)?.Tag?.ToString() ?? "";
        var url = name switch
        {
            "Discord" => _settings.DiscordUrl,
            "Instagram" => _settings.InstagramUrl,
            "WhatsApp" => _settings.WhatsAppUrl,
            "Kwai" => _settings.KwaiUrl,
            "Facebook" => _settings.FacebookUrl,
            "TikTok" => _settings.TikTokUrl,
            "YouTube" => _settings.YouTubeUrl,
            _ => ""
        };
        await OpenConfiguredUrlAsync(name, url);
    }

    private async void Website_Click(object? sender, RoutedEventArgs e) =>
        await OpenConfiguredUrlAsync("Site oficial", _settings.WebsiteUrl);

    private async void DeveloperCredits_Click(object? sender, RoutedEventArgs e)
    {
        var url = _settings.DeveloperUrl.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            await ShowToastAsync("Acesse as redes sociais");
            return;
        }

        await OpenConfiguredUrlAsync("Sullver Design", url);
    }

    private async Task ShowToastAsync(string message)
    {
        _toastCancellation?.Cancel();
        _toastCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _toastCancellation = cancellation;
        InfoToastText.Text = message;
        InfoToast.IsVisible = true;

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2.5), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ReferenceEquals(_toastCancellation, cancellation))
        {
            InfoToast.IsVisible = false;
            _toastCancellation = null;
        }
        cancellation.Dispose();
    }

    private Task OpenConfiguredUrlAsync(string name, string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            HomeStatusText.Text = $"O link de {name} não está configurado.";
            return Task.CompletedTask;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            HomeStatusText.Text = $"Não foi possível abrir o link: {exception.Message}";
        }
        return Task.CompletedTask;
    }

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (!_settings.LegalDocumentsAccepted || _installCancellation is not null)
            return;

        var hasExistingFiles = Directory.Exists(_settings.GameDirectory) &&
                               Directory.EnumerateFileSystemEntries(_settings.GameDirectory).Any();
        var warning = hasExistingFiles
            ? "A instalação vai extrair um pacote completo nesta pasta e substituir arquivos com o mesmo nome. Faça backup dos arquivos pessoais antes de continuar."
            : "O launcher vai baixar e extrair um único pacote completo com GTA San Andreas, SA-MP e SampVoice nesta pasta.";
        var approved = await ConfirmAsync(
            "Instalar / atualizar arquivos",
            $"{warning}\n\nOs executáveis dentro do ZIP não serão iniciados.",
            "Continuar");
        if (!approved)
            return;

        SettingsStore.Save(_settings);
        _installCancellation = new CancellationTokenSource();
        InstallButton.IsEnabled = false;
        CancelInstallButton.IsVisible = true;
        InstallProgressBar.IsVisible = true;
        InstallProgressBar.IsIndeterminate = true;
        InstallProgressText.Text = "Preparando download…";
        OpenPackagePageButton.IsVisible = false;
        HomeStatusText.Text = "";
        var progress = CreateInstallProgress();

        try
        {
            var installer = new GameInstallerService(_integrity);
            await Task.Run(
                () => installer.InstallOrUpdateAsync(
                    _settings.GameDirectory,
                    progress,
                    _installCancellation.Token),
                _installCancellation.Token);
            _settings.InstalledDataVersion = "1.0.0";
            InstallProgressBar.Value = 100;
            InstallProgressBar.IsIndeterminate = false;
            InstallProgressText.Text = "Instalação concluída.";
            OpenPackagePageButton.IsVisible = false;
            HomeStatusText.Text = "Os arquivos foram instalados. O manifesto local registra alterações futuras; ele não substitui hashes oficiais publicados pelo servidor.";
            SettingsStore.Save(_settings);
            UpdateInstallButton();
            await RefreshIntegrityStatusAsync();
        }
        catch (OperationCanceledException)
        {
            InstallProgressText.Text = "Instalação cancelada.";
        }
        catch (Exception exception)
        {
            InstallProgressText.Text = "A instalação não foi concluída.";
            HomeStatusText.Text = exception.Message;
            OpenPackagePageButton.IsVisible =
                exception is GameInstallerService.PackageDownloadUnavailableException or HttpRequestException;
            await ConfirmAsync("Não foi possível instalar", exception.Message, "Fechar", showCancel: false);
        }
        finally
        {
            _installCancellation.Dispose();
            _installCancellation = null;
            InstallButton.IsEnabled = true;
            CancelInstallButton.IsVisible = false;
        }
    }

    private void CancelInstall_Click(object? sender, RoutedEventArgs e)
    {
        _installCancellation?.Cancel();
        InstallProgressText.Text = "Cancelando após a operação em andamento…";
    }

    private IProgress<InstallProgress> CreateInstallProgress() =>
        new Progress<InstallProgress>(item =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                InstallProgressBar.IsIndeterminate = item.TotalBytes is null;
                InstallProgressBar.Value = item.Percent;
                CancelInstallButton.IsVisible =
                    !item.Phase.StartsWith("Instalando", StringComparison.OrdinalIgnoreCase) &&
                    !item.Phase.StartsWith("Criando", StringComparison.OrdinalIgnoreCase) &&
                    !item.Phase.StartsWith("Instalação concluída", StringComparison.OrdinalIgnoreCase);
                var size = item.IsEntryProgress
                    ? ""
                    : item.TotalBytes is > 0
                    ? $"{ToMiB(item.BytesReceived):0.0} / {ToMiB(item.TotalBytes.Value):0.0} MB"
                    : "";
                var speed = !item.IsEntryProgress && item.BytesPerSecond > 0
                    ? $" • {ToMiB((long)item.BytesPerSecond):0.00} MB/s"
                    : "";
                InstallProgressText.Text = $"{item.Phase} {size}{speed}".Trim();
            });
        });

    private async void OpenPackagePage_Click(object? sender, RoutedEventArgs e)
    {
        if (_installCancellation is not null)
            return;

        await OpenConfiguredUrlAsync("pacote completo", GameInstallerService.CompletePackageUrl);

        var cancellation = new CancellationTokenSource();
        _installCancellation = cancellation;
        InstallButton.IsEnabled = false;
        OpenPackagePageButton.IsEnabled = false;
        InstallProgressBar.IsVisible = true;
        InstallProgressBar.IsIndeterminate = true;
        InstallProgressBar.Value = 0;
        CancelInstallButton.IsVisible = true;
        HomeStatusText.Text = "O link abriu no navegador. Quando data.zip terminar de baixar em Downloads, a instalação continuará automaticamente.";

        try
        {
            var installer = new GameInstallerService(_integrity);
            var progress = CreateInstallProgress();
            var archivePath = await Task.Run(
                () => installer.WaitForBrowserDownloadAsync(progress, cancellation.Token),
                cancellation.Token);
            await Task.Run(
                () => installer.InstallFromBrowserDownloadAsync(
                    archivePath,
                    _settings.GameDirectory,
                    progress,
                    cancellation.Token),
                cancellation.Token);

            InstallProgressBar.Value = 100;
            InstallProgressBar.IsIndeterminate = false;
            InstallProgressText.Text = "Instalação concluída.";
            OpenPackagePageButton.IsVisible = false;
            HomeStatusText.Text = "O ZIP do navegador foi instalado. gta_sa.exe e samp.exe foram validados na pasta escolhida.";
            SettingsStore.Save(_settings);
            UpdateInstallButton();
            await RefreshIntegrityStatusAsync();
        }
        catch (OperationCanceledException)
        {
            InstallProgressText.Text = "Aguardamento ou instalação cancelados.";
        }
        catch (Exception exception)
        {
            InstallProgressText.Text = "A instalação não foi concluída.";
            HomeStatusText.Text = exception.Message;
        }
        finally
        {
            cancellation.Dispose();
            _installCancellation = null;
            InstallButton.IsEnabled = true;
            OpenPackagePageButton.IsEnabled = true;
            CancelInstallButton.IsVisible = false;
        }
    }

    private async void Play_Click(object? sender, RoutedEventArgs e)
    {
        if (!_settings.LegalDocumentsAccepted || _installCancellation is not null)
            return;

        try
        {
            _settings.Nickname = NicknameInput.Text?.Trim() ?? "";
            SettingsStore.Save(_settings);
        }
        catch (Exception exception)
        {
            HomeStatusText.Text = exception.Message;
            return;
        }

        if (!File.Exists(Path.Combine(_settings.GameDirectory, "samp.exe")) ||
            !File.Exists(Path.Combine(_settings.GameDirectory, "gta_sa.exe")))
        {
            Install_Click(sender, e);
            return;
        }

        try
        {
            var findings = await Task.Run(
                () => _integrity.ScanAsync(_settings.GameDirectory, _lifetime.Token),
                _lifetime.Token);
            var suspicious = findings.Where(finding => finding.CanQuarantine).ToArray();
            if (suspicious.Length > 0)
            {
                var list = string.Join("\n", suspicious.Take(12).Select(finding => "• " + finding.RelativePath));
                var extra = suspicious.Length > 12 ? $"\n• e mais {suspicious.Length - 12} item(ns)" : "";
                var move = await ConfirmAsync(
                    "Arquivos incompatíveis detectados",
                    $"Foram encontrados arquivos/pastas que podem interferir com o servidor:\n\n{list}{extra}\n\nMover os itens listados para a quarentena reversível antes de abrir o jogo?",
                    "Mover para Quarentena");
                if (!move)
                    return;

                var destination = await Task.Run(
                    () => _integrity.QuarantineAsync(_settings.GameDirectory, suspicious, _lifetime.Token),
                    _lifetime.Token);
                HomeStatusText.Text = $"Itens movidos para a quarentena: {destination}";
                findings = await Task.Run(
                    () => _integrity.ScanAsync(_settings.GameDirectory, _lifetime.Token),
                    _lifetime.Token);
            }

            var integrityProblems = findings.Where(finding => finding.IsIntegrityMismatch).ToArray();
            if (integrityProblems.Length > 0)
            {
                var names = string.Join(", ", integrityProblems.Take(5).Select(finding => finding.RelativePath));
                HomeStatusText.Text = $"O hash local diverge em {names}. Use Instalar / Atualizar e verifique novamente antes de jogar.";
                return;
            }

            _voiceConfigurationNotice = SampVoiceConfigService.Configure(_settings.GameDirectory);
            var process = GameLauncherService.Start(_settings.GameDirectory, _settings.Nickname);
            _gameProcess = process;
            _bindService.Start(_settings.Binds, _settings.RadialMenuKey);
            HideToTray();
            _ = Task.Run(
                () => MonitorGameAsync(process, _settings.GameDirectory, _lifetime.Token),
                _lifetime.Token);
        }
        catch (Exception exception)
        {
            HomeStatusText.Text = exception.Message;
            await ConfirmAsync("Não foi possível iniciar", exception.Message, "Fechar", showCancel: false);
        }
    }

    private async Task MonitorGameAsync(Process process, string gameDirectory, CancellationToken cancellationToken)
    {
        DateTime? noGameProcessSince = null;
        var nextIntegrityScan = DateTime.UtcNow;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (IsGameSessionRunning(process))
                {
                    noGameProcessSince = null;
                    if (DateTime.UtcNow >= nextIntegrityScan)
                    {
                        try
                        {
                    _ = await Task.Run(
                        () => _integrity.ScanAsync(gameDirectory, cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                            // The background integrity monitor must never interrupt or surface UI over the game.
                        }

                        nextIntegrityScan = DateTime.UtcNow.AddSeconds(30);
                    }
                }
                else
                {
                    noGameProcessSince ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - noGameProcessSince.Value >= TimeSpan.FromSeconds(15))
                        break;
                }

                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The launcher is closing.
        }
        catch
        {
            // Keep the launcher silent and minimized if background monitoring fails.
        }
        finally
        {
            var gameStillRunning = IsGameSessionRunning(process);
            _bindService.Stop();
            if (_gameProcess is not null)
            {
                _gameProcess.Dispose();
                _gameProcess = null;
            }
            if (!cancellationToken.IsCancellationRequested && !gameStillRunning)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    HomeStatusText.Text = string.IsNullOrWhiteSpace(_voiceConfigurationNotice)
                        ? "O jogo foi fechado. O monitoramento de binds foi encerrado."
                        : $"O jogo foi fechado. {_voiceConfigurationNotice}";
                    _voiceConfigurationNotice = "";
                    Show();
                    ShowInTaskbar = true;
                    WindowState = WindowState.Normal;
                    Activate();
                });

                if (_latestRemoteInfo is not null)
                    _ = ApplyRemoteUpdatesAsync(_latestRemoteInfo, _lifetime.Token);
            }
        }
    }

    private static bool IsGameSessionRunning(Process launchedProcess)
    {
        try
        {
            if (!launchedProcess.HasExited)
                return true;
        }
        catch
        {
            return true;
        }

        return IsProcessNameRunning("gta_sa") || IsProcessNameRunning("samp");
    }

    private static bool IsProcessNameRunning(string processName)
    {
        try
        {
            var processes = Process.GetProcessesByName(processName);
            foreach (var process in processes)
                process.Dispose();
            return processes.Length > 0;
        }
        catch
        {
            // Fail closed: do not show or activate the launcher if process status is uncertain.
            return true;
        }
    }

    private void CaptureBindKey_Click(object? sender, RoutedEventArgs e)
    {
        _isCapturingBindKey = true;
        BindsStatusText.Text = "Pressione uma tecla permitida para capturá-la. Esc cancela.";
    }

    private void CaptureBindKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_isCapturingBindKey)
            return;

        if (e.Key == Key.Escape)
        {
            _isCapturingBindKey = false;
            BindsStatusText.Text = "Captura de tecla cancelada.";
            e.Handled = true;
            return;
        }

        var keyName = e.Key.ToString();
        if (keyName.Length == 2 && keyName[0] == 'D' && char.IsAsciiDigit(keyName[1]))
            keyName = keyName[1..];
        else if (keyName.Length == 1)
            keyName = keyName.ToUpperInvariant();

        if (BindService.IsSupportedKeyName(keyName))
        {
            BindKeyInput.SelectedItem = keyName;
            _isCapturingBindKey = false;
            BindsStatusText.Text = $"Tecla {keyName} capturada.";
        }
        else
        {
            BindsStatusText.Text = "Essa tecla não é permitida. Tente números, NumPad, F2–F12, as letras listadas ou Insert/Delete/Home/End.";
        }

        e.Handled = true;
    }

    private async void AddBind_Click(object? sender, RoutedEventArgs e)
    {
        var key = BindKeyInput.SelectedItem?.ToString() ?? "";
        var command = (BindCommandInput.Text ?? "").Trim();
        if (!BindService.IsSupportedKeyName(key) || !IsValidCommand(command))
        {
            BindsStatusText.Text = "Escolha uma tecla permitida e um comando como /ligar (letras, números, _, -, . ou /).";
            return;
        }

        if (_binds.Any(bind => bind.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
        {
            BindsStatusText.Text = $"A tecla {key} já está cadastrada. Remova o bind existente primeiro.";
            return;
        }

        _binds.Add(new HotkeyBind { Key = key, Command = command.StartsWith('/') ? command : "/" + command });
        BindCommandInput.Text = "/";
        BindsStatusText.Text = "Bind adicionado. Salve para manter na próxima execução.";
        await Task.CompletedTask;
    }

    private void RemoveBind_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is HotkeyBind bind)
            _binds.Remove(bind);
        BindsStatusText.Text = "Salve os binds para aplicar as alterações.";
    }

    private void SaveBinds_Click(object? sender, RoutedEventArgs e)
    {
        var radialKey = RadialMenuKeyInput.SelectedItem?.ToString() ?? "";
        if (!BindService.IsSupportedRadialKeyName(radialKey))
        {
            BindsStatusText.Text = "Escolha uma tecla permitida ou MiddleClick para o Menu Radial.";
            return;
        }

        _settings.RadialMenuKey = radialKey;
        _settings.Binds = _binds.Select(bind => new HotkeyBind { Key = bind.Key, Command = bind.Command }).ToList();
        SettingsStore.Save(_settings);
        _bindService.Start(_settings.Binds, _settings.RadialMenuKey);
        BindsStatusText.Text = "Binds salvos. O menu radial abre com a tecla escolhida; tudo pausa durante o chat.";
    }

    private void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
    }

    private void HandleClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowExit)
        {
            _lifetime.Cancel();
            _installCancellation?.Cancel();
            _toastCancellation?.Cancel();
            _toastCancellation?.Dispose();
            _toastCancellation = null;
            _gameNoticeCancellation?.Cancel();
            _gameNoticeCancellation?.Dispose();
            _gameNoticeWindow?.Close();
            _gameNoticeWindow = null;
            _bindService.Dispose();
            return;
        }

        e.Cancel = true;
        ShowInTaskbar = false;
        Hide();
    }

    private static async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmLabel,
        bool showCancel = true)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 510,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("#171317")
        };
        var body = new StackPanel { Margin = new Thickness(22), Spacing = 18 };
        body.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Foreground = Brush("#F5F1F2"),
            FontSize = 13
        });

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 10
        };
        if (showCancel)
        {
            var cancel = new Button { Content = "Cancelar" };
            cancel.Click += (_, _) => dialog.Close(false);
            buttons.Children.Add(cancel);
        }

        var confirm = new Button
        {
            Content = confirmLabel,
            Background = Brush("#E5252A"),
            BorderBrush = Brush("#FF5A5F")
        };
        confirm.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(confirm);
        body.Children.Add(buttons);
        dialog.Content = body;
        return await dialog.ShowDialog<bool>(Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow!
            : throw new InvalidOperationException("A janela principal ainda não está pronta."));
    }

    private static bool IsValidCommand(string command)
    {
        var value = command.StartsWith('/') ? command[1..] : command;
        return value.Length is > 0 and <= 64 &&
               value.All(character =>
                   char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '/');
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static double ToMiB(long bytes) => bytes / 1024d / 1024d;
}

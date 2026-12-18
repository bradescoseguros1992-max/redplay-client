using Avalonia;
using System.Runtime.InteropServices;
using RedPlayGamesLauncher.Services;

namespace RedPlayGamesLauncher;

internal static class Program
{
    private const uint MessageBoxError = 0x00000010;
    private static int _fatalReportStarted;

    [STAThread]
    public static void Main(string[] args)
    {
        if (LauncherUpdateService.ApplyUpdateFromArguments(args))
            return;

        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
        {
            var exception = eventArgs.ExceptionObject as Exception
                ?? new Exception($"Exceção não gerenciada: {eventArgs.ExceptionObject}");
            ReportFatal(exception);
        };

        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            WriteDiagnostic("Falha em tarefa assíncrona não observada", eventArgs.Exception);
            eventArgs.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            ReportFatal(exception);
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static void ReportRecoverable(string context, Exception exception) =>
        WriteDiagnostic(context, exception);

    public static void ReportFatal(Exception exception)
    {
        if (Interlocked.Exchange(ref _fatalReportStarted, 1) != 0)
            return;

        var logPath = WriteDiagnostic("Falha fatal ao iniciar ou executar o launcher", exception);
        var message = $"O launcher Brasil Play Red encontrou um erro e não pôde continuar.\n\n" +
                      $"{exception}\n\nLog: {logPath}";

        if (OperatingSystem.IsWindows())
        {
            try
            {
                MessageBoxW(IntPtr.Zero, message, "Erro — Brasil Play Red", MessageBoxError);
                return;
            }
            catch
            {
                // A gravação do log continua disponível mesmo se o diálogo nativo falhar.
            }
        }

        try
        {
            Console.Error.WriteLine(message);
        }
        catch
        {
            // Aplicativos GUI podem não ter um console anexado.
        }
    }

    private static string WriteDiagnostic(string context, Exception exception)
    {
        var entry = $"[{DateTimeOffset.Now:O}] {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}";
        var besideExecutable = Path.Combine(AppContext.BaseDirectory, "launcher_crash.txt");

        try
        {
            File.AppendAllText(besideExecutable, entry);
            return besideExecutable;
        }
        catch
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BrasilPlayRed",
                "launcher_crash.txt");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
                File.AppendAllText(fallback, entry);
                return fallback;
            }
            catch
            {
                return "não foi possível gravar o arquivo de log";
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW", SetLastError = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}

using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace HarrowStudio.Desktop;

public partial class App : Microsoft.UI.Xaml.Application
{
    /// <summary>Mientras exista, el instalador sabe que la app está abierta.</summary>
    public const string RunningMutexName = "HarrowStudio.Running";

    private static Mutex? _runningMutex;
    private Window? _window;
    private bool _showingError;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);

    public App()
    {
        // Instancia única: si ya hay una abierta, se trae al frente y esta sale. La demo no toca nada y puede convivir con ella.
        var createdNew = true;
        if (!Demo.IsEnabled) _runningMutex = new Mutex(false, RunningMutexName, out createdNew);
        if (!createdNew)
        {
            BringRunningInstanceToFront();
            Environment.Exit(0);
        }

        InitializeComponent();

        UnhandledException += (_, e) =>
        {
            ErrorLog.Write("UnhandledException", e.Exception);
            e.Handled = true;
            ShowError(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write("Task", e.Exception);
            e.SetObserved();
        };
    }

    // El argumento --uninstall ya no existe (desinstala el instalador): se ignora, igual que cualquier otro.
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = Demo.IsEnabled
                ? new MainWindow(new DemoControllerInput(), new InMemoryProfileRepository())
                : new MainWindow();
            _window.Activate();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Inicio", exception);
            MessageBoxW(IntPtr.Zero, $"Harrow Studio no pudo iniciar.\n\n{exception.Message}",
                "Error al iniciar Harrow Studio", 0x10);
            Environment.Exit(-1);
        }
    }

    private static void BringRunningInstanceToFront()
    {
        var window = FindWindowW(null, MainWindow.WindowTitle);
        if (window == IntPtr.Zero) return;
        if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
        SetForegroundWindow(window);
    }

    /// <summary>Avisa con un diálogo si la ventana ya está lista; si no, queda solo en el registro.</summary>
    private void ShowError(Exception exception)
    {
        if (_showingError || !DialogHost.IsAvailable) return;
        _showingError = true;
        _ = Task.Run(async () =>
        {
            try
            {
                var queue = _window?.DispatcherQueue;
                if (queue is null) return;
                var done = new TaskCompletionSource();
                queue.TryEnqueue(async () =>
                {
                    try
                    {
                        await DialogHost.MessageAsync(
                            "Ha ocurrido un error",
                            $"Harrow Studio ha tenido un problema inesperado, pero puedes seguir usándolo.\n\n{exception.Message}\n\n" +
                            $"Los detalles se han guardado en {ErrorLog.FilePath}");
                    }
                    catch (Exception inner) { ErrorLog.Write("Aviso de error", inner); }
                    finally { done.TrySetResult(); }
                });
                await done.Task;
            }
            finally { _showingError = false; }
        });
    }
}

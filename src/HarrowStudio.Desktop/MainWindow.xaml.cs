using System.Diagnostics;
using System.Runtime.InteropServices;
using HarrowStudio.Application;
using HarrowStudio.Infrastructure;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;

namespace HarrowStudio.Desktop;

public sealed partial class MainWindow : Window
{
    public const string WindowTitle = "Harrow Studio";

    private const double InitialWidth = 1280;
    private const double InitialHeight = 800;
    private const double MinimumWidth = 900;
    private const double MinimumHeight = 600;
    private const int IdlePollEveryTicks = 12;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _controllerTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _regionsTimer;
    private bool _closingAfterSave;
    private bool _loaded;
    private int _idleTicks;
    private readonly VibrationModel _vibration;

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _noticeTimer;

    public MainViewModel ViewModel { get; }
    public UpdateManager Updates { get; }

    public MainWindow(IControllerInput? controllerInput = null, IProfileRepository? profileRepository = null)
    {
        controllerInput ??= new XInputControllerInput();
        ViewModel = new MainViewModel(
            new ProfileService(profileRepository ?? new JsonProfileRepository()),
            controllerInput);
        _vibration = new VibrationModel(ViewModel, (IControllerVibration)controllerInput);
        // Último recurso si la app termina sin pasar por el cierre de la ventana.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _vibration.StopMotors();

        InitializeComponent();
        Title = WindowTitle;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "harrow-studio.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "harrow-studio.png");
        if (File.Exists(logoPath)) BrandImage.Source = new BitmapImage(new Uri(logoPath));

        ConfigureTitleBar();
        ConfigureSizeAndPosition();

        ControllerPage.Initialize(ViewModel, _vibration);
        MacrosPage.Initialize(ViewModel);
        Updates = new UpdateManager(ViewModel.FlushAsync);
        Updates.PropertyChanged += Updates_PropertyChanged;
        ProfilePage.Initialize(ViewModel, Updates);

        _noticeTimer = DispatcherQueue.CreateTimer();
        _noticeTimer.Interval = TimeSpan.FromSeconds(8);
        _noticeTimer.IsRepeating = false;
        _noticeTimer.Tick += (_, _) => UpdatedBar.IsOpen = false;

        _controllerTimer = DispatcherQueue.CreateTimer();
        _controllerTimer.Interval = TimeSpan.FromMilliseconds(20);
        _controllerTimer.IsRepeating = true;
        _controllerTimer.Tick += (_, _) => OnControllerTick();

        // Los cambios de tamaño llegan a ráfagas: las zonas de arrastre se recalculan una vez al terminar.
        _regionsTimer = DispatcherQueue.CreateTimer();
        _regionsTimer.Interval = TimeSpan.FromMilliseconds(30);
        _regionsTimer.IsRepeating = false;
        _regionsTimer.Tick += (_, _) => UpdateTitleBarRegions();

        AppWindow.Closing += OnAppWindowClosing;
        RootGrid.Loaded += RootGrid_Loaded;
        RootGrid.SizeChanged += (_, _) => { FitTitleBar(); ScheduleRegionsUpdate(); };
        RootGrid.PreviewKeyDown += RootGrid_PreviewKeyDown;
        TabSelector.SizeChanged += (_, _) => ScheduleRegionsUpdate();

        TabSelector.SelectedItem = TabController;
    }

    // ---- Ventana ----

    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var titleBar = AppWindow.TitleBar;
        titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var foreground = ColorOf(0xF5, 0xF5, 0xF7);
        titleBar.BackgroundColor = Colors.Transparent;
        titleBar.InactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = ColorOf(0x6B, 0x6E, 0x75);
        titleBar.ButtonHoverBackgroundColor = ColorOf(0xFF, 0xFF, 0xFF, 0x1F);
        titleBar.ButtonHoverForegroundColor = Colors.White;
        titleBar.ButtonPressedBackgroundColor = ColorOf(0xFF, 0xFF, 0xFF, 0x33);
        titleBar.ButtonPressedForegroundColor = Colors.White;
    }

    private static Windows.UI.Color ColorOf(byte r, byte g, byte b, byte a = 0xFF) => Windows.UI.Color.FromArgb(a, r, g, b);

    private void ConfigureSizeAndPosition()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Math.Max(1, GetDpiForWindow(hwnd) / 96.0);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        // Tamaño inicial recortado al área de trabajo (sin la barra de tareas) y centrado.
        var width = Math.Min((int)(InitialWidth * scale), work.Width);
        var height = Math.Min((int)(InitialHeight * scale), work.Height);
        AppWindow.MoveAndResize(new RectInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2,
            width,
            height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(MinimumWidth * scale), width);
            presenter.PreferredMinimumHeight = Math.Min((int)(MinimumHeight * scale), height);
        }
    }

    /// <summary>Deja libre el sitio de los botones de la ventana y marca qué partes de la barra no arrastran.</summary>
    private void ScheduleRegionsUpdate()
    {
        _regionsTimer.Stop();
        _regionsTimer.Start();
    }

    private void PassthroughElement_SizeChanged(object sender, SizeChangedEventArgs e) => ScheduleRegionsUpdate();

    private void UpdateTitleBarRegions()
    {
        if (RootGrid.XamlRoot is null || !AppWindowTitleBar.IsCustomizationSupported()) return;
        var scale = RootGrid.XamlRoot.RasterizationScale;

        // El grupo de la derecha deja sitio a los botones de la ventana (RightInset va en píxeles).
        var inset = AppWindow.TitleBar.RightInset / scale;
        RightGroup.Margin = new Thickness(0, 0, inset + 16, 0);

        var rects = new List<RectInt32>();
        foreach (FrameworkElement element in new FrameworkElement[] { TabSelector, UpdateButton })
        {
            if (element.Visibility != Visibility.Visible || element.ActualWidth <= 0) continue;
            var bounds = element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            rects.Add(new RectInt32(
                (int)Math.Floor(bounds.X * scale),
                (int)Math.Floor(bounds.Y * scale),
                (int)Math.Ceiling(bounds.Width * scale),
                (int)Math.Ceiling(bounds.Height * scale)));
        }
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
    }

    // ---- Ciclo de vida ----

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        DialogHost.Root = RootGrid.XamlRoot;
        ScheduleRegionsUpdate();

        try
        {
            await ViewModel.LoadAsync();
            ControllerPage.AfterLoad();
            ViewModel.PollController();
            _controllerTimer.Start();
            ShowUpdatedNotice();
            Updates.Start();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Carga", exception);
            await DialogHost.MessageAsync("Error al cargar Harrow Studio",
                $"No se pudo cargar Harrow Studio.\n\n{exception.Message}");
            _closingAfterSave = true;
            Close();
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        _vibration.Stop();
        _controllerTimer.Stop();
        if (_closingAfterSave || !ViewModel.HasPendingSave) return;

        // Hay un guardado pendiente: se cancela el cierre, se guarda y se vuelve a cerrar.
        args.Cancel = true;
        try { await ViewModel.FlushAsync(); }
        catch (Exception) { /* el estado de guardado ya avisa del fallo */ }
        _closingAfterSave = true;
        Close();
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && ControllerPage.CancelCaptureWithEscape())
            e.Handled = true;
    }

    // ---- Pestañas ----

    private void TabSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tag) ShowTab(tag);
    }

    private void ShowTab(string tag)
    {
        FrameworkElement target = tag switch
        {
            "Macros" => MacrosPage,
            "Perfil" => ProfilePage,
            _ => ControllerPage
        };

        foreach (var page in new FrameworkElement[] { ControllerPage, MacrosPage, ProfilePage })
            page.Visibility = ReferenceEquals(page, target) ? Visibility.Visible : Visibility.Collapsed;

        if (!ReferenceEquals(target, ControllerPage))
        {
            ControllerPage.CancelCapture(null);
            _vibration.Stop();
        }
        FadeIn(target);
    }

    private static void FadeIn(UIElement element)
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var animation = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(150)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, element);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    // ---- Lectura del mando ----

    private void OnControllerTick()
    {
        // Sin mando basta con mirar de vez en cuando si se ha conectado uno.
        if (!ViewModel.IsConnected && ++_idleTicks % IdlePollEveryTicks != 0) return;
        ViewModel.PollController();
    }

    // ---- Actualizaciones ----

    private void Updates_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateButton.Content = Updates.UpdateBarText;
        var visible = Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        if (UpdateButton.Visibility == visible) return;
        UpdateButton.Visibility = visible;
        FitTitleBar();
        ScheduleRegionsUpdate();
    }

    /// <summary>En ventanas estrechas el botón de actualizar ocupa el sitio del texto de conexión; queda su punto de color.</summary>
    private void FitTitleBar() =>
        ConnectionText.Visibility = UpdateButton.Visibility == Visibility.Visible && RootGrid.ActualWidth < 1080 ? Visibility.Collapsed : Visibility.Visible;

    private async void UpdateButton_Click(object sender, RoutedEventArgs e) => await Updates.ShowDialogAsync();

    /// <summary>Aviso breve (sin diálogo) la primera vez que se abre la app tras actualizar.</summary>
    private void ShowUpdatedNotice()
    {
        if (Updates.TakeUpdatedNotice() is not { } version) return;
        UpdatedBar.Title = $"Harrow Studio se actualizó a {version}";
        UpdatedBar.IsOpen = true;
        _noticeTimer.Start();
    }
}

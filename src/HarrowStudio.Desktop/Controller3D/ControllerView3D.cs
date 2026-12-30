global using ControllerViewPreset = HarrowStudio.Rendering.ControllerViewPreset;

using System.Diagnostics;
using System.Runtime.InteropServices;
using HarrowStudio.Rendering;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SharpGen.Runtime;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace HarrowStudio.Desktop.Controller3D;

/// <summary>
/// Mando 3D interactivo: se gira arrastrando, se acerca con la rueda y cada control se elige con un clic.
/// Refleja en vivo lo que se pulsa en el mando físico.
/// </summary>
public sealed partial class ControllerView3D : UserControl
{
    private const int MaxRecoveries = 3;

    public static readonly DependencyProperty SelectedControlProperty = DependencyProperty.Register(
        nameof(SelectedControl), typeof(string), typeof(ControllerView3D),
        new PropertyMetadata(null, (sender, _) => ((ControllerView3D)sender).OnSelectionChanged()));

    private readonly SwapChainPanel _panel = new();
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Grid _root = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly ControllerCallout _selectedCallout = new(Color.FromArgb(255, 231, 71, 86));
    private readonly ControllerCallout _hoverCallout = new(Color.FromArgb(255, 150, 156, 168));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly UISettings _settings = new();

    private ControllerScene? _scene;
    private ControllerRenderer? _renderer;
    private Point _dragStart, _dragLast;
    private bool _dragging, _dragMoved, _running, _selectingHere, _loading, _resized = true;
    private int _recoveries;
    private bool _translucent;
    private (double Left, double Right) _vibration;
    private TimeSpan _lastFrame;

    public ControllerView3D()
    {
        _hoverCallout.AddTo(_overlay);
        _selectedCallout.AddTo(_overlay);
        _root.Children.Add(_panel);
        _root.Children.Add(_overlay);
        Content = _root;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        AutomationProperties.SetName(this, "Mando en 3D. Flechas para girar, más y menos para acercar, Inicio para centrar.");

        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, e) =>
        {
            _root.Clip = new RectangleGeometry { Rect = new Rect(new Point(), e.NewSize) };
            MarkResized();
        };
        _panel.CompositionScaleChanged += (_, _) => MarkResized();
    }

    public event EventHandler<string>? ControlClicked;

    /// <summary>Avisa de la vista mostrada, o de <c>null</c> cuando se gira a mano.</summary>
    public event EventHandler<ControllerViewPreset?>? ViewChanged;

    public string? SelectedControl { get => (string?)GetValue(SelectedControlProperty); set => SetValue(SelectedControlProperty, value); }

    /// <summary>Texto de lo que hace cada control, para la etiqueta flotante.</summary>
    public Func<string, string>? DescribeControl { get; set; }

    /// <summary>Refleja el estado del mando físico. Puede llamarse en cada lectura: solo redibuja si algo cambia.</summary>
    public void UpdateState(IReadOnlyCollection<string> pressed, double leftX, double leftY, double rightX, double rightY, double leftTrigger, double rightTrigger)
    {
        if (_scene?.UpdateState(pressed, leftX, leftY, rightX, rightY, leftTrigger, rightTrigger) == true) Wake();
    }

    /// <summary>Luces del modelo: <paramref name="powered"/> si el mando está conectado y <paramref name="led"/> si la luz está encendida.</summary>
    public void UpdateLight(bool powered, bool led)
    {
        if (_scene is null || (_scene.Powered, _scene.LedOn) == (powered, led)) return;
        (_scene.Powered, _scene.LedOn) = (powered, led);
        Wake();
    }

    /// <summary>Empuñaduras translúcidas, con los motores a la vista.</summary>
    public bool IsTranslucent { get => _translucent; set { _translucent = value; ApplySimulation(); } }

    /// <summary>Hace vibrar el modelo, de 0 a 1 por motor. No cambia el giro, el zoom ni la selección.</summary>
    public void SetVibration(double left, double right)
    {
        _vibration = (left, right);
        ApplySimulation();
    }

    private void ApplySimulation()
    {
        if (_scene is null) return;
        _scene.Translucent = _translucent;
        _scene.SetVibration(_vibration.Left, _vibration.Right);
        Wake();
    }

    public void ShowView(ControllerViewPreset preset)
    {
        _scene?.ShowView(preset);
        Wake();
        ViewChanged?.Invoke(this, preset);
    }

    public void RefreshLabels() => Wake();

    // ---- Preparación -------------------------------------------------------------------------------------------

    private async Task LoadAsync()
    {
        if (_renderer is not null) { MarkResized(); return; }
        if (_loading) return;
        _loading = true;
        try
        {
            var first = _scene is null;
            var scene = _scene ?? await Task.Run(ControllerScene.Create);
            var renderer = await Task.Run(() => new ControllerRenderer(scene));
            Attach(renderer.CreateSwapChain(1, 1));
            (_scene, _renderer, _resized) = (scene, renderer, true);
            scene.Selected = SelectedControl;
            ApplySimulation();
            if (first && _settings.AnimationsEnabled) scene.BeginEntrance();
            Wake();
        }
        catch (Exception exception)
        {
            // Sin 3D la app sigue siendo utilizable desde la lista de controles.
            Debug.WriteLine(exception);
            ShowFailure();
        }
        finally { _loading = false; }
    }

    /// <summary>Asocia la superficie de dibujo al panel mediante su interfaz nativa.</summary>
    private unsafe void Attach(nint swapChain)
    {
        var id = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"); // ISwapChainPanelNative de WinUI 3
        var panel = ((WinRT.IWinRTObject)_panel).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(panel, in id, out var native));
        try
        {
            var setSwapChain = (delegate* unmanaged[Stdcall]<nint, nint, int>)(*(void***)native)[3];
            Marshal.ThrowExceptionForHR(setSwapChain(native, swapChain));
        }
        finally { Marshal.Release(native); }
    }

    /// <summary>Si la tarjeta gráfica se reinicia (por ejemplo, al actualizar el controlador), se vuelve a crear todo.</summary>
    private async void Recover()
    {
        Stop();
        Attach(0);
        _renderer?.Dispose();
        _renderer = null;
        if (++_recoveries > MaxRecoveries) { ShowFailure(); return; }
        await Task.Delay(400);
        await LoadAsync();
    }

    private void ShowFailure()
    {
        _hoverCallout.Hide();
        _selectedCallout.Hide();
        _root.Children.Add(new TextBlock
        {
            Text = "No se pudo mostrar el mando en 3D. Puedes elegir los controles en la lista.",
            Foreground = new SolidColorBrush(Color.FromArgb(255, 170, 174, 182)), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            MaxWidth = 320, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
    }

    // ---- Animación: solo se dibuja mientras algo se mueve ------------------------------------------------------

    private void MarkResized()
    {
        _resized = true;
        Wake();
    }

    private void Wake()
    {
        if (_running || _renderer is null || !IsLoaded) return;
        _running = true;
        _lastFrame = _clock.Elapsed;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        var now = _clock.Elapsed;
        var elapsed = Math.Min((now - _lastFrame).TotalSeconds, .05);
        _lastFrame = now;
        if (_scene is null || _renderer is null || ActualWidth < 1 || ActualHeight < 1) { Stop(); return; }

        _scene.Animated = _settings.AnimationsEnabled;
        _scene.Resize(ActualWidth, ActualHeight);
        var moving = _scene.Advance(elapsed);
        try
        {
            if (_resized)
            {
                _resized = false;
                var (x, y) = (_panel.CompositionScaleX, _panel.CompositionScaleY);
                _renderer.Resize((int)Math.Ceiling(ActualWidth * x), (int)Math.Ceiling(ActualHeight * y), x, y);
            }
            _renderer.Present();
        }
        catch (SharpGenException exception)
        {
            Debug.WriteLine(exception);
            Recover();
            return;
        }

        PlaceCallout(_selectedCallout, SelectedControl);
        var secondary = _scene.Hovered;
        PlaceCallout(_hoverCallout, secondary == SelectedControl ? null : secondary);
        if (!moving) Stop();
    }

    private void PlaceCallout(ControllerCallout callout, string? control)
    {
        if (control is null || _scene!.Locate(control) is not { } place) { callout.Hide(); return; }
        callout.Show(new Point(place.Position.X, place.Position.Y), new Size(ActualWidth, ActualHeight), _scene.PixelsPerUnit,
            control, DescribeControl?.Invoke(control), place.Visibility);
    }

    // ---- Interacción -------------------------------------------------------------------------------------------

    private string? ControlAt(Point point) => _scene?.ControlAt(point.X, point.Y);

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus(FocusState.Pointer);
        e.Handled = true;
        _dragMoved = false;
        _dragStart = _dragLast = point.Position;
        _dragging = CapturePointer(e.Pointer);
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetCurrentPoint(this).Position;
        if (!_dragging) { Hover(ControlAt(position)); return; }

        if (!_dragMoved && Math.Abs(position.X - _dragStart.X) + Math.Abs(position.Y - _dragStart.Y) < 6) return;
        _dragMoved = true;
        Turn((position.X - _dragLast.X) * .42, (position.Y - _dragLast.Y) * .36);
        _dragLast = position;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        var moved = _dragMoved;
        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        if (moved) return;
        var control = ControlAt(e.GetCurrentPoint(this).Position);
        if (control is not null)
        {
            _selectingHere = true;
            try { SelectedControl = control; }
            finally { _selectingHere = false; }
            ControlClicked?.Invoke(this, control);
        }
        Wake();
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_dragging) Hover(null);
    }

    protected override void OnDoubleTapped(DoubleTappedRoutedEventArgs e)
    {
        base.OnDoubleTapped(e);
        if (ControlAt(e.GetPosition(this)) is null) ShowView(ControllerViewPreset.Front);
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Zoom(e.GetCurrentPoint(this).Properties.MouseWheelDelta / 120d);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case VirtualKey.Left: Turn(-15, 0); break;
            case VirtualKey.Right: Turn(15, 0); break;
            case VirtualKey.Up: Turn(0, -12); break;
            case VirtualKey.Down: Turn(0, 12); break;
            case VirtualKey.Add or (VirtualKey)187: Zoom(1); break;
            case VirtualKey.Subtract or (VirtualKey)189: Zoom(-1); break;
            case VirtualKey.Home: ShowView(ControllerViewPreset.Front); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Hover(string? control)
    {
        if (_scene is null) return;
        ProtectedCursor = InputSystemCursor.Create(control is null ? InputSystemCursorShape.SizeAll : InputSystemCursorShape.Hand);
        if (control == _scene.Hovered) return;
        _scene.Hovered = control;
        Wake();
    }

    private void Turn(double yaw, double pitch)
    {
        _scene?.Turn(yaw, pitch);
        Wake();
        ViewChanged?.Invoke(this, null);
    }

    private void Zoom(double steps)
    {
        _scene?.Zoom(steps);
        Wake();
    }

    private void OnSelectionChanged()
    {
        if (_scene is null) return;
        _scene.Selected = SelectedControl;
        // Si se elige desde la lista un control que no se ve, el mando gira hasta enseñarlo.
        if (!_selectingHere && SelectedControl is { } control && _scene.ViewFor(control) is { } view) ShowView(view);
        Wake();
    }
}

using System.ComponentModel;
using HarrowStudio.Desktop.Controller3D;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace HarrowStudio.Desktop.Views;

/// <summary>Vista Mando: lista de controles, mando 3D en vivo y editor de la asignación.</summary>
public sealed partial class ControllerPage : UserControl
{
    private const double CompactListWidth = 1080;

    private MainViewModel _viewModel = null!;
    private bool _syncingList;
    private bool _syncingMode;
    private bool _syncingView;

    private bool _capturing;
    private DateTime _captureDeadline;
    private HashSet<string> _previousPressed = new(StringComparer.OrdinalIgnoreCase);

    public ControllerPage()
    {
        InitializeComponent();
    }

    public MainViewModel ViewModel => _viewModel;

    public void Initialize(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        _viewModel.StateRead += (_, _) => OnStateRead();
        _viewModel.AssignmentsChanged += (_, _) => ControllerView.RefreshLabels();

        ControllerView.DescribeControl = _viewModel.DescribeControl;
        ControllerView.ControlClicked += (_, source) => _viewModel.SelectedSource = source;
        ControllerView.ViewChanged += (_, preset) =>
        {
            _syncingView = true;
            try
            {
                ViewSelector.SelectedItem = preset switch
                {
                    ControllerViewPreset.Front => ViewFront,
                    ControllerViewPreset.Top => ViewTop,
                    ControllerViewPreset.Back => ViewBack,
                    _ => null
                };
            }
            finally { _syncingView = false; }
        };

        ViewSelector.SelectedItem = ViewFront;
        SyncModeSelector();
        Bindings.Update();
    }

    /// <summary>Se llama cuando el modelo ya cargó el perfil: se rellenan las listas agrupadas.</summary>
    public void AfterLoad()
    {
        var controls = new CollectionViewSource { IsSourceGrouped = true, Source = _viewModel.ControlGroups };
        // Al cambiar el origen la lista pasa un instante por "sin selección": se vuelve a fijar después.
        _syncingList = true;
        try { ControlsList.ItemsSource = controls.View; }
        finally { _syncingList = false; }
        SyncList();

        var targets = new CollectionViewSource { IsSourceGrouped = true, Source = _viewModel.TargetGroups };
        TargetsGrid.ItemsSource = targets.View;

        ControllerView.RefreshLabels();
        SyncModeSelector();
        ApplyResponsiveLayout();
    }

    // ---- Sincronía lista, 3D y editor ----

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedControl):
                SyncList();
                if (_capturing) CancelCapture("Detección cancelada.");
                break;
            case nameof(MainViewModel.EditorMode):
                SyncModeSelector();
                break;
        }
    }

    private void ControlsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingList) return;
        // Un valor nulo es solo el paso intermedio al cambiar el origen: la selección es la del modelo.
        if (ControlsList.SelectedItem is ControlRow row) _viewModel.SelectedControl = row;
        else SyncList();
    }

    private void SyncList()
    {
        var selected = _viewModel.SelectedControl;
        if (selected is null || ReferenceEquals(ControlsList.SelectedItem, selected)) return;
        _syncingList = true;
        try
        {
            ControlsList.SelectedItem = selected;
            ControlsList.ScrollIntoView(selected);
        }
        finally { _syncingList = false; }
    }

    private void SyncModeSelector()
    {
        var item = _viewModel.EditorMode switch
        {
            Assignment.Turbo => ModeTurbo,
            Assignment.Macro => ModeMacro,
            Assignment.Disabled => ModeDisabled,
            _ => ModeButton
        };
        if (ReferenceEquals(ModeSelector.SelectedItem, item)) return;
        _syncingMode = true;
        try { ModeSelector.SelectedItem = item; }
        finally { _syncingMode = false; }
    }

    private void ModeSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingMode) return;
        if (sender.SelectedItem?.Tag is string mode && mode != _viewModel.EditorMode) _viewModel.SetMode(mode);
    }

    private void ViewSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingView) return;
        var preset = sender.SelectedItem?.Tag switch
        {
            "Top" => ControllerViewPreset.Top,
            "Back" => ControllerViewPreset.Back,
            _ => ControllerViewPreset.Front
        };
        ControllerView.ShowView(preset);
    }

    private void TargetsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TargetOption option) _viewModel.AssignTarget(option.Source);
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e) => _viewModel.ResetSelected();

    private async void NewMacro_Click(object sender, RoutedEventArgs e) =>
        await MacroDialogs.CreateAsync(_viewModel, assignToSelected: true);

    // ---- Diseño adaptable ----

    private void Layout_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout();

    private void ApplyResponsiveLayout()
    {
        var show = Layout.ActualWidth >= CompactListWidth;
        ControlsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ControlsColumn.Width = show ? new GridLength(248) : new GridLength(0);
    }

    // ---- Lectura en vivo ----

    private void OnStateRead()
    {
        var state = _viewModel.Controller;
        if (Visibility == Visibility.Visible)
        {
            ControllerView.UpdateState(
                state.PressedButtons, state.LeftX, state.LeftY, state.RightX, state.RightY,
                state.LeftTrigger, state.RightTrigger);
            if (state.IsConnected) UpdateMeters(state);
        }
        ReadCapturedButton();
    }

    private void UpdateMeters(HarrowStudio.Domain.ControllerState state)
    {
        MoveStickDot(LeftStickDot, state.LeftX, state.LeftY);
        MoveStickDot(RightStickDot, state.RightX, state.RightY);
        LeftTriggerBar.Value = Math.Clamp(state.LeftTrigger, 0, 1);
        RightTriggerBar.Value = Math.Clamp(state.RightTrigger, 0, 1);
    }

    private static void MoveStickDot(UIElement dot, double x, double y)
    {
        const double travel = 16;
        var length = Math.Sqrt(x * x + y * y);
        if (length > 1) { x /= length; y /= length; }
        Canvas.SetLeft(dot, travel + x * travel);
        Canvas.SetTop(dot, travel - y * travel);
    }

    // ---- Detectar con el mando ----

    private void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing)
        {
            CancelCapture("Detección cancelada.");
            return;
        }

        if (!_viewModel.IsConnected)
        {
            SetCaptureStatus("Conecta el mando para detectar sus botones.", isError: true);
            return;
        }

        _previousPressed = new HashSet<string>(_viewModel.Controller.PressedButtons, StringComparer.OrdinalIgnoreCase);
        _captureDeadline = DateTime.UtcNow.AddSeconds(12);
        _capturing = true;
        CaptureButton.Content = "Cancelar detección";
        SetCaptureStatus("Pulsa ahora el botón del mando que quieres configurar…", isError: false);
    }

    /// <summary>Escape cancela la detección; devuelve true si había una en curso.</summary>
    public bool CancelCaptureWithEscape()
    {
        if (!_capturing) return false;
        CancelCapture("Detección cancelada.");
        return true;
    }

    private void ReadCapturedButton()
    {
        if (!_capturing) return;
        if (DateTime.UtcNow >= _captureDeadline)
        {
            CancelCapture("Tiempo agotado. Inténtalo de nuevo.");
            return;
        }

        var pressed = _viewModel.Controller.PressedButtons;
        var newlyPressed = pressed.FirstOrDefault(button => !_previousPressed.Contains(button));
        _previousPressed = new HashSet<string>(pressed, StringComparer.OrdinalIgnoreCase);
        if (newlyPressed is null) return;

        CancelCapture(null);
        var row = _viewModel.Controls.FirstOrDefault(item => string.Equals(item.Source, newlyPressed, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            SetCaptureStatus($"Se detectó {newlyPressed}, pero no existe en este perfil.", isError: true);
            return;
        }

        _viewModel.SelectedControl = row;
        SetCaptureStatus($"Detectado: {row.Info.LongName}. Ahora elige qué hace.", isError: false);
    }

    public void CancelCapture(string? status)
    {
        _capturing = false;
        CaptureButton.Content = "Detectar con el mando";
        if (status is not null) SetCaptureStatus(status, isError: false);
        else CaptureStatus.Visibility = Visibility.Collapsed;
    }

    private void SetCaptureStatus(string text, bool isError)
    {
        CaptureStatus.Text = text;
        CaptureStatus.Foreground = Fx.SaveText(isError);
        CaptureStatus.Visibility = Visibility.Visible;
    }
}

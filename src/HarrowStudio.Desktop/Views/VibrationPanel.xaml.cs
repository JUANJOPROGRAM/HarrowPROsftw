using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarrowStudio.Desktop.Views;

/// <summary>Controles de la prueba de vibración, en el panel derecho de la vista Mando.</summary>
public sealed partial class VibrationPanel : UserControl
{
    private VibrationModel _model = null!;

    public VibrationPanel()
    {
        InitializeComponent();
    }

    public VibrationModel Model => _model;

    public void Initialize(VibrationModel model)
    {
        _model = model;
        Bindings.Update();
    }

    private void Test_Click(object sender, RoutedEventArgs e) => _model.Start();

    private void Stop_Click(object sender, RoutedEventArgs e) => _model.Stop();
}

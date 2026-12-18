using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarrowStudio.Desktop.Views;

/// <summary>Vista Macros: lista y detalle de las macros del perfil.</summary>
public sealed partial class MacrosPage : UserControl
{
    private MainViewModel _viewModel = null!;

    public MacrosPage()
    {
        InitializeComponent();
    }

    public MainViewModel ViewModel => _viewModel;

    public void Initialize(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        Bindings.Update();
    }

    private async void NewMacro_Click(object sender, RoutedEventArgs e) =>
        await MacroDialogs.CreateAsync(_viewModel, assignToSelected: false);

    private async void EditMacro_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedMacro is { } macro) await MacroDialogs.EditAsync(_viewModel, macro);
    }

    private async void DeleteMacro_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedMacro is { } macro) await MacroDialogs.DeleteAsync(_viewModel, macro);
    }
}

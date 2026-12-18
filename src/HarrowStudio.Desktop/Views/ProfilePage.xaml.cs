using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarrowStudio.Desktop.Views;

/// <summary>Vista Perfil: nombre, resumen de lo modificado y datos del perfil.</summary>
public sealed partial class ProfilePage : UserControl
{
    private MainViewModel _viewModel = null!;

    public ProfilePage()
    {
        InitializeComponent();
    }

    private UpdateManager _updates = null!;

    public MainViewModel ViewModel => _viewModel;
    public UpdateManager Updates => _updates;

    public void Initialize(MainViewModel viewModel, UpdateManager updates)
    {
        _viewModel = viewModel;
        _updates = updates;
        Bindings.Update();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await _updates.CheckAsync(manual: true);

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e) => await _updates.ShowDialogAsync();

    private async void ResetAll_Click(object sender, RoutedEventArgs e) =>
        await MacroDialogs.ResetAllAsync(_viewModel);

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_viewModel.ProfileFolder);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _viewModel.ProfileFolder }, UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            await DialogHost.MessageAsync("Abrir carpeta", $"No se pudo abrir la carpeta.\n\n{exception.Message}");
        }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarrowStudio.Desktop;

/// <summary>Muestra ContentDialog de uno en uno (WinUI no admite dos abiertos a la vez).</summary>
public static class DialogHost
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Raíz XAML de la ventana principal; se rellena al cargar.</summary>
    public static XamlRoot? Root { get; set; }

    public static bool IsAvailable => Root is not null;

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (Root is null) return ContentDialogResult.None;
        await Gate.WaitAsync();
        try
        {
            // Los diálogos creados por código o derivados no toman solos el estilo actual de WinUI.
            dialog.Style ??= (Style)Microsoft.UI.Xaml.Application.Current.Resources["DefaultContentDialogStyle"];
            dialog.XamlRoot = Root;
            dialog.RequestedTheme = ElementTheme.Dark;
            return await dialog.ShowAsync();
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Pregunta con dos botones; devuelve true si se pulsa el principal.</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string primaryText, string closeText = "Cancelar")
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText,
            DefaultButton = ContentDialogButton.Primary
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static async Task MessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            CloseButtonText = "Aceptar",
            DefaultButton = ContentDialogButton.Close
        };
        await ShowAsync(dialog);
    }
}

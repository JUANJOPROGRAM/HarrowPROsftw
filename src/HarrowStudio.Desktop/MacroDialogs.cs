using HarrowStudio.Desktop.Views;

namespace HarrowStudio.Desktop;

/// <summary>Crear, editar y borrar macros, y restablecer controles, con sus diálogos.</summary>
public static class MacroDialogs
{
    public static async Task CreateAsync(MainViewModel viewModel, bool assignToSelected)
    {
        var result = await ShowEditorAsync(viewModel, null);
        if (result is not null) viewModel.AddMacro(result, assignToSelected);
    }

    public static async Task EditAsync(MainViewModel viewModel, MacroItem item)
    {
        var result = await ShowEditorAsync(viewModel, item);
        if (result is not null) viewModel.ReplaceMacro(item, result);
    }

    public static async Task DeleteAsync(MainViewModel viewModel, MacroItem item)
    {
        if (item.IsUsed)
        {
            var accepted = await DialogHost.ConfirmAsync(
                "Eliminar macro",
                $"La macro «{item.Name}» la usan estos controles:\n\n{string.Join("\n", item.Users)}\n\n" +
                "Si la eliminas, esos controles volverán a su función original. ¿Quieres eliminarla?",
                "Eliminar");
            if (!accepted) return;
        }
        viewModel.DeleteMacro(item);
    }

    public static async Task ResetAllAsync(MainViewModel viewModel)
    {
        var accepted = await DialogHost.ConfirmAsync(
            "Restablecer todos los controles",
            "Todos los controles volverán a su función original. Las macros no se borran.\n\n¿Quieres continuar?",
            "Restablecer");
        if (accepted) viewModel.ResetAll();
    }

    private static async Task<Domain.MacroDefinition?> ShowEditorAsync(MainViewModel viewModel, MacroItem? editing)
    {
        var names = viewModel.Macros.Select(macro => macro.Name).ToList();
        var dialog = new MacroEditorDialog(names, editing?.Definition);
        var answer = await DialogHost.ShowAsync(dialog);
        return answer == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary ? dialog.Result : null;
    }
}

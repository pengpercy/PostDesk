using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class ImportWindow : Window
{
    public ImportWindow() => InitializeComponent();

    public ImportWindow(ImportViewModel model) : this()
    {
        DataContext = model;
        model.ChooseFiles = async () => (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = model.PreviewTitle, AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Postman") { Patterns = ["*.json", "*.zip"] }]
        })).Select(MainWindow.ToImportFile).ToArray();
        model.CloseRequested += Close;
        Closed += (_, _) =>
        {
            model.CloseRequested -= Close;
            model.ChooseFiles = null;
        };
        Opened += (_, _) => InputText.Focus(NavigationMethod.Tab);
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is ImportViewModel model)
            await model.AddFilesAsync((e.DataTransfer.TryGetFiles() ?? []).OfType<IStorageFile>().Select(MainWindow.ToImportFile));
    }
}

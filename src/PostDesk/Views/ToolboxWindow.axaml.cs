using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PostDesk.Helpers;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class ToolboxWindow : Window
{
    private ToolboxViewModel? _vm;

    public ToolboxWindow()
    {
        InitializeComponent();
        MacTitleBarInsets.AttachTrafficLightsCentering(this, titleBarHeight: 40);
        // macOS / 左侧按钮平台上，红绿灯位于左侧边栏顶部 40px 内，隐藏左侧品牌头避免重叠
        SidebarHeaderBrand.IsVisible = !DesktopWindowChrome.ButtonsOnLeft;
        DataContextChanged += (_, _) => Subscribe();
        Closed += (_, _) => Unsubscribe();
    }

    private void Subscribe()
    {
        Unsubscribe();
        _vm = DataContext as ToolboxViewModel;
        if (_vm is null) return;
        _vm.CloseRequested += Close;
        _vm.FilePicker = PickFileAsync;
        _vm.FileSaver = SaveFileAsync;
    }

    private void Unsubscribe()
    {
        if (_vm is null) return;
        _vm.CloseRequested -= Close;
        _vm.FilePicker = null;
        _vm.FileSaver = null;
    }

    private void LayoutToolHighlight(object? sender, EventArgs e)
    {
        var active = ToolNavList.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains("active"));
        ToolNavHighlight.MoveTo(active);
    }

    private async Task<(string Name, byte[] Bytes)?> PickFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false
        });
        if (files.Count == 0) return null;
        await using var stream = await files[0].OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return (files[0].Name, ms.ToArray());
    }

    private async Task SaveFileAsync(string defaultFileName, byte[] data)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = defaultFileName
        });
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(data);
    }

    private static void OnFileDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnInputFileDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_vm is null) return;
        var file = (e.DataTransfer.TryGetFiles() ?? []).OfType<IStorageFile>().FirstOrDefault();
        if (file is null) return;
        var bytes = await ReadStorageFileAsync(file);
        _vm.SetInputFile(file.Name, bytes);
    }

    private async void OnKeyFileDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_vm is null) return;
        var file = (e.DataTransfer.TryGetFiles() ?? []).OfType<IStorageFile>().FirstOrDefault();
        if (file is null) return;
        var bytes = await ReadStorageFileAsync(file);
        _vm.SetKeyFile(file.Name, bytes);
    }

    private static async Task<byte[]> ReadStorageFileAsync(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return ms.ToArray();
    }

    private void DragTitleBar(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 1)
        {
            BeginMoveDrag(e);
            e.Handled = true;
        }
    }
}

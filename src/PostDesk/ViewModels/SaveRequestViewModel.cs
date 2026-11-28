using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PostDesk.ViewModels;

public sealed partial class SaveTargetItem : ObservableObject
{
    private readonly Action<SaveTargetItem> _select;

    [ObservableProperty] private bool _isSelected;

    public SaveTargetItem(NavigationRow row, string breadcrumb, Action<SaveTargetItem> select)
    {
        Row = row;
        Breadcrumb = breadcrumb;
        _select = select;
    }

    public NavigationRow Row { get; }
    public string Title => Row.Title;
    public int Depth => Row.Depth;
    public double Indent => 8 + Depth * 16;
    public bool IsRoot => Row.IsRoot;
    public string Breadcrumb { get; }

    [RelayCommand]
    private void Select() => _select(this);
}

/// <summary>
/// 「保存请求 / 另存为」弹窗视图模型：支持检索集合目录、原地新建集合/文件夹并将请求归档到指定位置。
/// </summary>
public sealed partial class SaveRequestViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly RequestTabViewModel _tab;
    private readonly bool _saveAsCopy;

    [ObservableProperty] private string _requestName;
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private SaveTargetItem? _selectedTarget;
    [ObservableProperty] private bool _isCreatingContainer;
    [ObservableProperty] private bool _creatingFolder;
    [ObservableProperty] private string _newContainerName = string.Empty;

    internal SaveRequestViewModel(MainWindowViewModel workspace, RequestTabViewModel tab, bool saveAsCopy = false)
    {
        _workspace = workspace;
        _tab = tab;
        _saveAsCopy = saveAsCopy;
        _requestName = tab.Name;
        RefreshTargets(selectRow: null);
    }

    public ObservableCollection<SaveTargetItem> Targets { get; } = [];
    public bool CanSave => !string.IsNullOrWhiteSpace(RequestName) && SelectedTarget is not null;
    public bool CanCreateFolder => SelectedTarget is not null;
    public string SavePathText => SelectedTarget?.Breadcrumb
        ?? (_workspace.Language.IsChinese ? "请选择一个集合或文件夹" : "Select a collection or folder");
    public string NewContainerPlaceholder => CreatingFolder
        ? (_workspace.Language.IsChinese ? "输入新文件夹名称…" : "New folder name…")
        : (_workspace.Language.IsChinese ? "输入新集合名称…" : "New collection name…");

    public event Action? CloseRequested;

    partial void OnRequestNameChanged(string value) => OnPropertyChanged(nameof(CanSave));

    partial void OnFilterTextChanged(string value) => RefreshTargets(SelectedTarget?.Row);

    partial void OnSelectedTargetChanged(SaveTargetItem? value)
    {
        foreach (var item in Targets)
            item.IsSelected = ReferenceEquals(item, value);
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanCreateFolder));
        OnPropertyChanged(nameof(SavePathText));
    }

    partial void OnCreatingFolderChanged(bool value) => OnPropertyChanged(nameof(NewContainerPlaceholder));

    private void RefreshTargets(NavigationRow? selectRow)
    {
        var filter = FilterText.Trim();
        var items = new List<SaveTargetItem>();

        void Walk(NavigationRow row, string path)
        {
            if (!row.IsFolder) return;
            var currentPath = string.IsNullOrEmpty(path) ? row.Title : $"{path}  /  {row.Title}";
            if (filter.Length == 0 || row.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || currentPath.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new SaveTargetItem(row, currentPath, SelectTarget));
            }
            foreach (var child in row.Children)
                Walk(child, currentPath);
        }

        foreach (var root in _workspace.GetRootCollections())
            Walk(root, string.Empty);

        Targets.Clear();
        foreach (var item in items)
            Targets.Add(item);

        var matched = selectRow is not null
            ? Targets.FirstOrDefault(t => ReferenceEquals(t.Row, selectRow))
            : Targets.FirstOrDefault();
        SelectedTarget = matched;
    }

    private void SelectTarget(SaveTargetItem item) => SelectedTarget = item;

    [RelayCommand]
    private void StartNewCollection()
    {
        CreatingFolder = false;
        NewContainerName = string.Empty;
        IsCreatingContainer = true;
    }

    [RelayCommand]
    private void StartNewFolder()
    {
        if (SelectedTarget is null) return;
        CreatingFolder = true;
        NewContainerName = string.Empty;
        IsCreatingContainer = true;
    }

    [RelayCommand]
    private void ConfirmNewContainer()
    {
        var name = NewContainerName.Trim();
        if (string.IsNullOrEmpty(name))
        {
            IsCreatingContainer = false;
            return;
        }

        NavigationRow created = CreatingFolder && SelectedTarget is not null
            ? _workspace.CreateFolderForSave(SelectedTarget.Row, name)
            : _workspace.CreateCollectionForSave(name);

        IsCreatingContainer = false;
        NewContainerName = string.Empty;
        FilterText = string.Empty;
        RefreshTargets(created);
    }

    [RelayCommand]
    private void CancelNewContainer()
    {
        IsCreatingContainer = false;
        NewContainerName = string.Empty;
    }

    [RelayCommand]
    private void Save()
    {
        if (!CanSave || SelectedTarget is null) return;
        _workspace.SaveTabToFolder(_tab, RequestName.Trim(), SelectedTarget.Row, _saveAsCopy);
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke();
}

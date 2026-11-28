using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;
using PostDesk.Helpers;

namespace PostDesk.ViewModels;

public sealed partial class KeyValueEditorViewModel : ObservableObject
{
    private readonly UiLocalization _language;
    private readonly string _titleKey;
    private readonly string _title;
    private readonly string _addKey;
    private readonly string _add;

    [ObservableProperty] private string _bulkText = string.Empty;
    [ObservableProperty] private bool _isBulk;

    public KeyValueEditorViewModel(UiLocalization language, string titleKey, string title, string addKey, string add,
        IEnumerable<KeyValueItem> items)
    {
        _language = language;
        _titleKey = titleKey;
        _title = title;
        _addKey = addKey;
        _add = add;
        Modes = ChoiceGroup.From(language, "Key–Value", "Bulk Edit");
        Modes.Changed += SwitchMode;
        Load(items);
    }

    public ChoiceGroup Modes { get; }
    public ObservableCollection<KeyValueRow> Rows { get; } = [];
    public string Title => _language.Text(_titleKey, _title);
    public string AddLabel => _language.Text(_addKey, _add);
    public Func<string, IReadOnlyList<string>>? KeySuggester { get; set; }
    public Func<string, string, IReadOnlyList<string>>? ValueSuggester { get; set; }
    public event Action? Changed;

    public List<KeyValueItem> GetItems()
    {
        var items = Rows.Select(row => row.Item).ToList();
        return IsBulk ? BulkEditParser.ParseBulkText(BulkText, items) : items;
    }

    public void Load(IEnumerable<KeyValueItem> items)
    {
        Rows.Clear();
        foreach (var item in items) Add(item);
        if (IsBulk) BulkText = BulkEditParser.ToBulkText(Rows.Select(row => row.Item));
    }

    internal void Translate()
    {
        Modes.Translate();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(AddLabel));
    }

    private void SwitchMode()
    {
        if (Modes.Value == "Bulk Edit")
        {
            BulkText = BulkEditParser.ToBulkText(Rows.Select(row => row.Item));
            IsBulk = true;
        }
        else
        {
            var items = GetItems();
            IsBulk = false;
            Load(items);
        }
    }

    partial void OnBulkTextChanged(string value)
    {
        if (IsBulk) Changed?.Invoke();
    }

    private void Add(KeyValueItem item)
    {
        var row = new KeyValueRow(item);
        row.PropertyChanged += (_, _) => Changed?.Invoke();
        Rows.Add(row);
    }

    [RelayCommand]
    private void AddRow()
    {
        Add(new KeyValueItem());
        Changed?.Invoke();
    }

    [RelayCommand]
    private void RemoveRow(KeyValueRow? row)
    {
        if (row is null || !Rows.Remove(row)) return;
        Changed?.Invoke();
    }
}

public sealed partial class KeyValueRow : ObservableObject
{
    [ObservableProperty] private string _key;
    [ObservableProperty] private string _value;
    [ObservableProperty] private string _description;
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _type;

    public KeyValueRow(KeyValueItem item)
    {
        _key = item.Key;
        _value = item.Value;
        _description = item.Description;
        _enabled = item.Enabled;
        _type = item.Type;
        ContentType = item.ContentType;
    }

    public string? ContentType { get; }
    public KeyValueItem Item => new()
    {
        Key = Key, Value = Value, Description = Description, Enabled = Enabled, Type = Type, ContentType = ContentType
    };
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Helpers;

namespace PostDesk.ViewModels;

public sealed partial class ChoiceGroup : ObservableObject
{
    [ObservableProperty] public partial Choice Selected { get; set; }

    public ChoiceGroup(UiLocalization language, params (string Id, string Label)[] options)
    {
        Options = options.Select(option => new Choice(this, option.Id, option.Label, language)).ToArray();
        Selected = Options[0];
        Selected.IsActive = true;
    }

    public IReadOnlyList<Choice> Options { get; }
    public string Value => Selected.Id;
    public event Action? Changed;

    public static ChoiceGroup From(UiLocalization language, params string[] labels) =>
        new(language, labels.Select(label => (label, label)).ToArray());

    public void Set(string id)
    {
        if (Options.FirstOrDefault(option => option.Id == id) is { } option) Selected = option;
    }

    partial void OnSelectedChanged(Choice oldValue, Choice newValue)
    {
        if (oldValue is not null) oldValue.IsActive = false;
        newValue.IsActive = true;
        Changed?.Invoke();
    }

    internal void Translate()
    {
        foreach (var option in Options) option.Translate();
    }
}

public sealed partial class Choice(ChoiceGroup owner, string id, string label, UiLocalization language) : ObservableObject
{
    [ObservableProperty] public partial bool IsActive { get; set; }

    public string Id { get; } = id;
    private readonly string _resourceKey = string.Concat(label.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(word => char.ToUpperInvariant(word[0]) + new string(word.Skip(1).Where(char.IsAsciiLetterOrDigit).ToArray())));
    public string Label => language.Text(_resourceKey, label);
    public override string ToString() => Label;

    internal void Translate() => OnPropertyChanged(nameof(Label));

    [RelayCommand]
    private void Select() => owner.Selected = this;
}

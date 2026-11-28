using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using PostDesk.ViewModels;

namespace PostDesk.Controls;

public partial class KeyValueEditor : UserControl
{
    public static readonly StyledProperty<double> RowHeightProperty = AvaloniaProperty.Register<KeyValueEditor, double>(nameof(RowHeight), 27);
    public double RowHeight { get => GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }

    private TextBox? _activeBox;
    private KeyValueRow? _activeRow;
    private bool _activeIsKey;
    private IReadOnlyList<string> _suggestions = [];
    private int _highlightIndex = -1;
    private bool _suppressUpdate;

    public KeyValueEditor()
    {
        InitializeComponent();
        // 使用 Tunnel 阶段监听键盘事件，确保 Tab / Enter / 方向键在 TextBox 默认焦点导航之前被拦截
        AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnCellGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not KeyValueRow row) return;
        _activeBox = tb;
        _activeRow = row;
        _activeIsKey = string.Equals(tb.Tag as string, "Key", StringComparison.Ordinal);
        RefreshSuggestions();
    }

    private void OnCellLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, _activeBox))
            CloseSuggestions();
    }

    private void OnCellTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressUpdate || !ReferenceEquals(sender, _activeBox)) return;
        RefreshSuggestions();
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (!SuggestionPopup.IsOpen || _suggestions.Count == 0 || _activeBox is null) return;

        switch (e.Key)
        {
            case Key.Down:
                SetHighlight((_highlightIndex + 1) % _suggestions.Count);
                e.Handled = true;
                break;
            case Key.Up:
                SetHighlight(_highlightIndex <= 0 ? _suggestions.Count - 1 : _highlightIndex - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                ApplySuggestion(_highlightIndex >= 0 ? _highlightIndex : 0, moveToValueOnKey: false);
                e.Handled = true;
                break;
            case Key.Tab when e.KeyModifiers == KeyModifiers.None:
                ApplySuggestion(_highlightIndex >= 0 ? _highlightIndex : 0, moveToValueOnKey: _activeIsKey);
                e.Handled = true;
                break;
            case Key.Escape:
                CloseSuggestions();
                e.Handled = true;
                break;
        }
    }

    private void RefreshSuggestions()
    {
        if (_activeBox is null || _activeRow is null || DataContext is not KeyValueEditorViewModel vm)
        {
            CloseSuggestions();
            return;
        }

        var text = _activeBox.Text ?? string.Empty;
        IReadOnlyList<string> items = _activeIsKey
            ? (vm.KeySuggester?.Invoke(text) ?? [])
            : (vm.ValueSuggester?.Invoke(_activeRow.Key, text) ?? []);

        // 输入内容已与唯一候选项完全一致时不再遮挡视线
        if (items.Count == 0 || (items.Count == 1 && string.Equals(items[0], text, StringComparison.OrdinalIgnoreCase)))
        {
            CloseSuggestions();
            return;
        }

        _suggestions = items;
        _highlightIndex = 0;
        RebuildSuggestionItems();

        SuggestionPopup.PlacementTarget = _activeBox;
        SuggestionFrame.MinWidth = Math.Max(260, _activeBox.Bounds.Width);
        SuggestionPopup.IsOpen = true;
    }

    private void RebuildSuggestionItems()
    {
        SuggestionList.Children.Clear();
        for (var i = 0; i < _suggestions.Count; i++)
        {
            var index = i;
            var label = _suggestions[i];
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            rowBorder.PointerEntered += (_, _) => SetHighlight(index);
            // 在 PointerPressed 阶段直接采纳并标记 Handled，避免焦点先离开输入框导致 Popup 提前关闭
            rowBorder.PointerPressed += (_, ev) =>
            {
                ApplySuggestion(index, moveToValueOnKey: false);
                ev.Handled = true;
            };
            SuggestionList.Children.Add(rowBorder);
        }
        UpdateHighlightVisuals();
    }

    private void SetHighlight(int index)
    {
        if (index < 0 || index >= _suggestions.Count) return;
        _highlightIndex = index;
        UpdateHighlightVisuals();
        if (index < SuggestionList.Children.Count)
            SuggestionList.Children[index].BringIntoView();
    }

    private void UpdateHighlightVisuals()
    {
        var selectedBrush = Application.Current?.TryGetResource("Selected", ActualThemeVariant, out var s) == true ? s as IBrush : Brushes.Transparent;
        var inkBrush = Application.Current?.TryGetResource("Ink", ActualThemeVariant, out var ink) == true ? ink as IBrush : Brushes.White;
        for (var i = 0; i < SuggestionList.Children.Count; i++)
        {
            if (SuggestionList.Children[i] is Border border)
            {
                border.Background = i == _highlightIndex ? selectedBrush : Brushes.Transparent;
                if (border.Child is TextBlock tb) tb.Foreground = inkBrush;
            }
        }
    }

    private void ApplySuggestion(int index, bool moveToValueOnKey)
    {
        if (_activeBox is null || _activeRow is null || index < 0 || index >= _suggestions.Count) return;
        var chosen = _suggestions[index];
        var box = _activeBox;
        var row = _activeRow;
        var isKey = _activeIsKey;

        _suppressUpdate = true;
        try
        {
            if (isKey) row.Key = chosen;
            else row.Value = chosen;
            box.Text = chosen;
            box.CaretIndex = chosen.Length;
        }
        finally
        {
            _suppressUpdate = false;
        }

        CloseSuggestions();

        // 在 Key 输入框按 Tab 填入后，自动跳焦到同一行的 Value 输入框以立即触发 Value 联想
        if (moveToValueOnKey && box.Parent is Grid rowGrid)
        {
            var valueBox = rowGrid.Children.OfType<TextBox>()
                .FirstOrDefault(tb => string.Equals(tb.Tag as string, "Value", StringComparison.Ordinal));
            valueBox?.Focus();
        }
    }

    private void CloseSuggestions()
    {
        SuggestionPopup.IsOpen = false;
        _suggestions = [];
        _highlightIndex = -1;
    }
}

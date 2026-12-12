using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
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
    private TopLevel? _hookedTopLevel;
    private IReadOnlyList<string> _suggestions = [];
    private int _highlightIndex = -1;
    private bool _suppressUpdate;
    private bool _isExpandingValue;

    public KeyValueEditor()
    {
        InitializeComponent();
        // 使用 Tunnel 阶段监听键盘事件，确保 Tab / Enter / 方向键在 TextBox 默认焦点导航之前被拦截
        AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        ExpandedValueBox.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        UnhookTopLevel();
        _hookedTopLevel = TopLevel.GetTopLevel(this);
        _hookedTopLevel?.AddHandler(PointerPressedEvent, OnTopLevelPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        CloseExpandedValue();
        CloseSuggestions();
        UnhookTopLevel();
    }

    private void UnhookTopLevel()
    {
        if (_hookedTopLevel is null) return;
        _hookedTopLevel.RemoveHandler(PointerPressedEvent, OnTopLevelPointerPressed);
        _hookedTopLevel = null;
    }

    private void OnTopLevelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ExpandedValuePopup.IsOpen && !SuggestionPopup.IsOpen) return;
        if (e.Source is Visual v)
        {
            if (_activeBox is not null && (ReferenceEquals(v, _activeBox) || _activeBox.IsVisualAncestorOf(v))) return;
            if (ReferenceEquals(v, ExpandedValueFrame) || ExpandedValueFrame.IsVisualAncestorOf(v)) return;
            if (ReferenceEquals(v, SuggestionFrame) || SuggestionFrame.IsVisualAncestorOf(v)) return;
        }

        // 点击主窗口内任意空白区域时立即收起悬浮多行框与联想弹层，并释放输入焦点
        CloseExpandedValue();
        CloseSuggestions();
        if (e.Source is Visual target && _hookedTopLevel is not null)
        {
            var clickedFocusable = false;
            for (Visual? cur = target; cur is not null && !ReferenceEquals(cur, _hookedTopLevel); cur = cur.GetVisualParent())
            {
                if (cur is InputElement { Focusable: true, IsEffectivelyEnabled: true })
                {
                    clickedFocusable = true;
                    break;
                }
            }
            if (!clickedFocusable)
                _hookedTopLevel.Focus();
        }
    }

    private void OnCellGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not KeyValueRow row) return;
        _activeBox = tb;
        _activeRow = row;
        _activeIsKey = string.Equals(tb.Tag as string, "Key", StringComparison.Ordinal);

        // Value 单元格内容超长时，聚焦自动切换为顶部齐平、向下延伸的悬浮多行输入框
        if (!_activeIsKey && ShouldExpandValue(tb, tb.Text ?? string.Empty))
        {
            OpenExpandedValue(tb, row);
            return;
        }

        CloseExpandedValue();
        RefreshSuggestions();
    }

    private void OnCellLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_isExpandingValue) return;
        if (ReferenceEquals(sender, _activeBox) && !ExpandedValuePopup.IsOpen)
            CloseSuggestions();
    }

    private void OnCellTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressUpdate || _activeBox is null || !ReferenceEquals(sender, _activeBox)) return;
        var text = _activeBox.Text ?? string.Empty;
        if (!_activeIsKey && !ExpandedValuePopup.IsOpen && ShouldExpandValue(_activeBox, text))
        {
            if (_activeRow is not null)
                OpenExpandedValue(_activeBox, _activeRow);
            return;
        }
        RefreshSuggestions();
    }

    private bool ShouldExpandValue(TextBox box, string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Contains('\n') || text.Contains('\r')) return true;
        var available = box.Bounds.Width - 14;
        if (available <= 20) return text.Length > 36;
        // 通过 FormattedText 精确测量文本像素宽度，兼顾中英文与不同列宽
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(box.FontFamily, box.FontStyle, box.FontWeight),
            box.FontSize > 0 ? box.FontSize : 12,
            Brushes.Transparent);
        return ft.Width > available;
    }

    private void OpenExpandedValue(TextBox sourceBox, KeyValueRow row)
    {
        var caret = sourceBox.CaretIndex;
        var width = Math.Max(220, sourceBox.Bounds.Width);
        var height = Math.Max(22, sourceBox.Bounds.Height);

        _isExpandingValue = true;
        _suppressUpdate = true;
        try
        {
            ExpandedValueFrame.Width = width;
            ExpandedValuePopup.PlacementTarget = sourceBox;
            // 底部对齐后再上移一格高度，使悬浮多行框顶部与原单行框顶部严格重合、向下延伸
            ExpandedValuePopup.VerticalOffset = -height;
            ExpandedValueBox.Text = row.Value ?? string.Empty;
            ExpandedValuePopup.IsOpen = true;
            ExpandedValueBox.Focus();
            ExpandedValueBox.CaretIndex = Math.Clamp(caret, 0, ExpandedValueBox.Text.Length);
        }
        finally
        {
            _suppressUpdate = false;
            _isExpandingValue = false;
        }
        RefreshSuggestions();
    }

    private void CloseExpandedValue()
    {
        if (!ExpandedValuePopup.IsOpen) return;
        ExpandedValuePopup.IsOpen = false;
    }

    private void OnExpandedValueTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressUpdate || _activeRow is null) return;
        var text = ExpandedValueBox.Text ?? string.Empty;
        _suppressUpdate = true;
        try
        {
            _activeRow.Value = text;
            if (_activeBox is not null) _activeBox.Text = text;
        }
        finally
        {
            _suppressUpdate = false;
        }
        RefreshSuggestions();
    }

    private void OnExpandedValueLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_isExpandingValue) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ExpandedValueBox.IsFocused)
            {
                CloseExpandedValue();
                if (_activeBox?.IsFocused != true)
                    CloseSuggestions();
            }
        }, DispatcherPriority.Background);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (SuggestionPopup.IsOpen && _suggestions.Count > 0 && _activeBox is not null)
        {
            switch (e.Key)
            {
                case Key.Down:
                    SetHighlight((_highlightIndex + 1) % _suggestions.Count);
                    e.Handled = true;
                    return;
                case Key.Up:
                    SetHighlight(_highlightIndex <= 0 ? _suggestions.Count - 1 : _highlightIndex - 1);
                    e.Handled = true;
                    return;
                case Key.Enter:
                    ApplySuggestion(_highlightIndex >= 0 ? _highlightIndex : 0, moveToValueOnKey: false);
                    e.Handled = true;
                    return;
                case Key.Tab when e.KeyModifiers == KeyModifiers.None:
                    ApplySuggestion(_highlightIndex >= 0 ? _highlightIndex : 0, moveToValueOnKey: _activeIsKey);
                    e.Handled = true;
                    return;
                case Key.Escape:
                    CloseSuggestions();
                    e.Handled = true;
                    return;
            }
        }

        if (ExpandedValuePopup.IsOpen && ReferenceEquals(sender, ExpandedValueBox))
        {
            if (e.Key is Key.Escape or Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                CloseExpandedValue();
                CloseSuggestions();
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                CloseExpandedValue();
                CloseSuggestions();
            }
        }
    }

    private void RefreshSuggestions()
    {
        if (_activeBox is null || _activeRow is null || DataContext is not KeyValueEditorViewModel vm)
        {
            CloseSuggestions();
            return;
        }

        var text = ExpandedValuePopup.IsOpen ? (ExpandedValueBox.Text ?? string.Empty) : (_activeBox.Text ?? string.Empty);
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

        Control anchor = ExpandedValuePopup.IsOpen ? ExpandedValueFrame : _activeBox;
        SuggestionPopup.PlacementTarget = anchor;
        SuggestionFrame.MinWidth = Math.Max(260, anchor.Bounds.Width);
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
            if (ExpandedValuePopup.IsOpen)
            {
                ExpandedValueBox.Text = chosen;
                ExpandedValueBox.CaretIndex = chosen.Length;
            }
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

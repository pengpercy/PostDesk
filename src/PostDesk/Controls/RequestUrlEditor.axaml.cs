using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PostDesk.Core.Importers;
using PostDesk.ViewModels;

namespace PostDesk.Controls;

/// <summary>
/// 请求地址栏：支持环境变量高亮、多行 cURL 粘贴拦截、回车解析/发送，
/// 以及对齐 Postman 的 URL 历史/集合与 "{{" 环境变量智能联想。
/// </summary>
public partial class RequestUrlEditor : UserControl
{
    public static readonly StyledProperty<string?> UrlProperty =
        AvaloniaProperty.Register<RequestUrlEditor, string?>(nameof(Url), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<ICommand?> SubmitCommandProperty =
        AvaloniaProperty.Register<RequestUrlEditor, ICommand?>(nameof(SubmitCommand));

    public static readonly StyledProperty<ICommand?> CurlPasteCommandProperty =
        AvaloniaProperty.Register<RequestUrlEditor, ICommand?>(nameof(CurlPasteCommand));

    public static readonly StyledProperty<IEnumerable<UrlSuggestionItem>?> SuggestionsProperty =
        AvaloniaProperty.Register<RequestUrlEditor, IEnumerable<UrlSuggestionItem>?>(nameof(Suggestions));

    public static readonly StyledProperty<ICommand?> RefreshSuggestionsCommandProperty =
        AvaloniaProperty.Register<RequestUrlEditor, ICommand?>(nameof(RefreshSuggestionsCommand));

    public static readonly StyledProperty<ICommand?> SuggestionSelectedCommandProperty =
        AvaloniaProperty.Register<RequestUrlEditor, ICommand?>(nameof(SuggestionSelectedCommand));

    private INotifyCollectionChanged? _observedSuggestions;
    private TopLevel? _hookedTopLevel;
    private int _highlightedIndex = -1;
    private bool _suppressPopupUntilEdit;
    private bool _applyingSuggestion;

    public string? Url { get => GetValue(UrlProperty); set => SetValue(UrlProperty, value); }
    public ICommand? SubmitCommand { get => GetValue(SubmitCommandProperty); set => SetValue(SubmitCommandProperty, value); }
    public ICommand? CurlPasteCommand { get => GetValue(CurlPasteCommandProperty); set => SetValue(CurlPasteCommandProperty, value); }
    public IEnumerable<UrlSuggestionItem>? Suggestions { get => GetValue(SuggestionsProperty); set => SetValue(SuggestionsProperty, value); }
    public ICommand? RefreshSuggestionsCommand { get => GetValue(RefreshSuggestionsCommandProperty); set => SetValue(RefreshSuggestionsCommandProperty, value); }
    public ICommand? SuggestionSelectedCommand { get => GetValue(SuggestionSelectedCommandProperty); set => SetValue(SuggestionSelectedCommandProperty, value); }

    public RequestUrlEditor()
    {
        InitializeComponent();
        // 使用 Tunnel 路由优先拦截方向键/Tab/Enter，避免被 TextBox 内置按键逻辑提前吞掉
        Input.AddHandler(KeyDownEvent, InputKeyDown, RoutingStrategies.Tunnel);
        Input.PropertyChanged += OnInputPropertyChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        UnhookTopLevel();
        _hookedTopLevel = TopLevel.GetTopLevel(this);
        if (_hookedTopLevel is null) return;
        _hookedTopLevel.AddHandler(PointerPressedEvent, OnTopLevelPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        SuggestionPopup.IsOpen = false;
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
        if (!SuggestionPopup.IsOpen) return;
        if (e.Source is Visual v)
        {
            if (ReferenceEquals(v, this) || this.IsVisualAncestorOf(v)) return;
            if (SuggestionCard is not null && (ReferenceEquals(v, SuggestionCard) || SuggestionCard.IsVisualAncestorOf(v))) return;
        }
        SuggestionPopup.IsOpen = false;
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.CaretIndexProperty && Input.IsFocused && !_suppressPopupUntilEdit)
        {
            // 光标移动到 "{{" 后时实时刷新变量联想
            var text = Input.Text ?? string.Empty;
            if (text.Contains("{{", StringComparison.Ordinal))
                RefreshSuggestionsCommand?.Execute(Input.CaretIndex);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UrlProperty && Display is not null)
        {
            if (!_applyingSuggestion)
                _suppressPopupUntilEdit = false;
            UpdateDisplay();
            if (!_applyingSuggestion && Input.IsFocused && (Url?.Contains("{{", StringComparison.Ordinal) ?? false))
                RefreshSuggestionsCommand?.Execute(Input.CaretIndex);
            UpdateSuggestionPopup();
        }
        else if (change.Property == SuggestionsProperty)
        {
            if (_observedSuggestions is not null)
                _observedSuggestions.CollectionChanged -= OnSuggestionsChanged;
            _observedSuggestions = Suggestions as INotifyCollectionChanged;
            if (_observedSuggestions is not null)
                _observedSuggestions.CollectionChanged += OnSuggestionsChanged;
            UpdateSuggestionPopup();
        }
    }

    private void OnSuggestionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateSuggestionPopup();

    private void UpdateDisplay() => Display.IsVisible = !Input.IsFocused && !string.IsNullOrEmpty(Url);

    private void UpdateSuggestionPopup()
    {
        if (SuggestionPopup is null) return;
        var items = Suggestions?.ToList() ?? [];
        var open = Input.IsFocused && !_suppressPopupUntilEdit && items.Count > 0;
        SuggestionPopup.IsOpen = open;
        // 列表刷新或关闭时重置键盘高亮索引，避免越界
        SetHighlightedIndex(items, -1);
    }

    private void SetHighlightedIndex(IReadOnlyList<UrlSuggestionItem> items, int index)
    {
        _highlightedIndex = index;
        for (var i = 0; i < items.Count; i++)
            items[i].IsHighlighted = i == index;
    }

    private void InputGotFocus(object? sender, RoutedEventArgs e)
    {
        _suppressPopupUntilEdit = false;
        UpdateDisplay();
        // 聚焦即刷新联想（空地址栏也会立即展示最近历史与集合 URL）
        RefreshSuggestionsCommand?.Execute(Input.CaretIndex);
        UpdateSuggestionPopup();
    }

    private void InputLostFocus(object? sender, RoutedEventArgs e)
    {
        UpdateDisplay();
        // 延迟一帧关闭浮层，避免点击候选项按钮时在 Click 触发前就被关闭
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!Input.IsFocused)
                SuggestionPopup.IsOpen = false;
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void DisplayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Input.Focus();
        Input.CaretIndex = Url?.Length ?? 0;
        e.Handled = true;
    }

    private void SuggestionHovered(object? sender, PointerEventArgs e)
    {
        if (sender is not Button { DataContext: UrlSuggestionItem item }) return;
        var items = Suggestions?.ToList() ?? [];
        var idx = items.IndexOf(item);
        if (idx >= 0)
            SetHighlightedIndex(items, idx);
    }

    private void SuggestionListExited(object? sender, PointerEventArgs e)
    {
        var items = Suggestions?.ToList() ?? [];
        SetHighlightedIndex(items, -1);
    }

    private void SuggestionClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: UrlSuggestionItem item })
            AcceptSuggestion(item);
    }

    private void AcceptSuggestion(UrlSuggestionItem item)
    {
        var caretAfter = item.IsVariable
            ? item.ReplaceStart + item.Url.Length
            : item.Url.Length;

        _applyingSuggestion = true;
        _suppressPopupUntilEdit = true;
        SuggestionPopup.IsOpen = false;
        try
        {
            SuggestionSelectedCommand?.Execute(item);
        }
        finally
        {
            _applyingSuggestion = false;
        }
        Input.Focus();
        Input.CaretIndex = Math.Clamp(caretAfter, 0, Url?.Length ?? 0);
    }

    private void InputKeyDown(object? sender, KeyEventArgs e)
    {
        var items = Suggestions?.ToList() ?? [];
        if (SuggestionPopup.IsOpen && items.Count > 0)
        {
            if (e.Key == Key.Down)
            {
                var next = _highlightedIndex < 0 ? 0 : (_highlightedIndex + 1) % items.Count;
                SetHighlightedIndex(items, next);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                var prev = _highlightedIndex <= 0 ? items.Count - 1 : _highlightedIndex - 1;
                SetHighlightedIndex(items, prev);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape)
            {
                _suppressPopupUntilEdit = true;
                SetHighlightedIndex(items, -1);
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
            // Tab：优先填入高亮项，未高亮时直接填入第一条最匹配项；Enter：仅在已高亮某项时填入，否则直接发送请求
            if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None)
            {
                var idx = _highlightedIndex >= 0 && _highlightedIndex < items.Count ? _highlightedIndex : 0;
                AcceptSuggestion(items[idx]);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None
                && _highlightedIndex >= 0 && _highlightedIndex < items.Count)
            {
                AcceptSuggestion(items[_highlightedIndex]);
                e.Handled = true;
                return;
            }
        }

        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None) return;
        SuggestionPopup.IsOpen = false;
        if (SubmitCommand is { } cmd && cmd.CanExecute(Url))
        {
            cmd.Execute(Url);
            e.Handled = true;
        }
    }

    private async void InputPasting(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;

        // 先拦住单行 TextBox 的默认粘贴，避免多行 cURL 在第一个换行处被截断
        e.Handled = true;
        try
        {
            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrEmpty(text)) return;

            if (CurlImporter.LooksLikeCurl(text))
            {
                if (CurlPasteCommand is { } cmd && cmd.CanExecute(text))
                {
                    cmd.Execute(text);
                    return;
                }
            }

            // 普通文本粘贴：压缩换行后插入到当前选区位置
            var singleLine = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            var current = Input.Text ?? string.Empty;
            var start = Math.Clamp(Math.Min(Input.SelectionStart, Input.SelectionEnd), 0, current.Length);
            var end = Math.Clamp(Math.Max(Input.SelectionStart, Input.SelectionEnd), 0, current.Length);
            var next = current[..start] + singleLine + current[end..];
            Input.Text = next;
            Url = next;
            Input.CaretIndex = start + singleLine.Length;
        }
        catch
        {
            // 剪贴板读取失败时静默忽略
        }
    }
}

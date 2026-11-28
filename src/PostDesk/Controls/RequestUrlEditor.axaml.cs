using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using PostDesk.Core.Importers;
using PostDesk.ViewModels;

namespace PostDesk.Controls;

/// <summary>
/// 请求地址栏：支持环境变量高亮、多行 cURL 粘贴拦截、回车解析/发送，以及基于集合的 URL 联想下拉。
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

    public static readonly StyledProperty<ICommand?> SuggestionSelectedCommandProperty =
        AvaloniaProperty.Register<RequestUrlEditor, ICommand?>(nameof(SuggestionSelectedCommand));

    private INotifyCollectionChanged? _observedSuggestions;
    private int _highlightedIndex = -1;

    public string? Url { get => GetValue(UrlProperty); set => SetValue(UrlProperty, value); }
    public ICommand? SubmitCommand { get => GetValue(SubmitCommandProperty); set => SetValue(SubmitCommandProperty, value); }
    public ICommand? CurlPasteCommand { get => GetValue(CurlPasteCommandProperty); set => SetValue(CurlPasteCommandProperty, value); }
    public IEnumerable<UrlSuggestionItem>? Suggestions { get => GetValue(SuggestionsProperty); set => SetValue(SuggestionsProperty, value); }
    public ICommand? SuggestionSelectedCommand { get => GetValue(SuggestionSelectedCommandProperty); set => SetValue(SuggestionSelectedCommandProperty, value); }

    public RequestUrlEditor()
    {
        InitializeComponent();
        // 使用 Tunnel 路由优先拦截方向键/Tab/Enter，避免被 TextBox 内置按键逻辑提前吞掉
        Input.AddHandler(KeyDownEvent, InputKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UrlProperty && Display is not null)
        {
            UpdateDisplay();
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
        var open = Input.IsFocused && items.Count > 0;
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
        UpdateDisplay();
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

    private void SuggestionClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: UrlSuggestionItem item })
        {
            SuggestionPopup.IsOpen = false;
            SuggestionSelectedCommand?.Execute(item);
            Input.Focus();
            Input.CaretIndex = Url?.Length ?? 0;
        }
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
                SetHighlightedIndex(items, -1);
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Enter or Key.Tab && e.KeyModifiers == KeyModifiers.None
                && _highlightedIndex >= 0 && _highlightedIndex < items.Count)
            {
                var chosen = items[_highlightedIndex];
                SetHighlightedIndex(items, -1);
                SuggestionPopup.IsOpen = false;
                SuggestionSelectedCommand?.Execute(chosen);
                Input.CaretIndex = Url?.Length ?? 0;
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

using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

/// <summary>
/// 虚拟化只读代码渲染控件：仅对当前视口内可见行创建 TextLayout 与语法着色，
/// 支持 400KB+ 压缩 HTML（如 baidu.com）毫秒级渲染与 120fps 跟手选区，全程保持 I-beam 光标与 3px 圆角选区。
/// </summary>
public sealed partial class VirtualizedCodeSurface : Control
{
    // 防止单行极长压缩文本（如 150KB 单行 HTML）拖慢 HarfBuzz 排版，按 1024 字符切分为逻辑展示行
    private const int MaxDisplayCharsPerLine = 1024;
    private const int MaxCachedLayouts = 160;

    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, string?>(nameof(Source));
    public static readonly StyledProperty<string> SyntaxProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, string>(nameof(Syntax), "JSON");
    public static readonly StyledProperty<string?> SearchProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, string?>(nameof(Search));
    public static readonly StyledProperty<FontFamily> EditorFontProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, FontFamily>(nameof(EditorFont),
            new FontFamily("SF Mono, Menlo, Consolas, DejaVu Sans Mono, monospace"));
    public static readonly StyledProperty<double> EditorSizeProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, double>(nameof(EditorSize), 12);
    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<VirtualizedCodeSurface, double>(nameof(RowHeight), 18);

    private readonly record struct DisplayLine(string Text, int SourceStart, int SourceLength, bool IsHardBreak);

    private DisplayLine[] _lines = [];
    private double _maxLineWidth;
    private readonly Dictionary<int, TextLayout> _layoutCache = [];
    private readonly Queue<int> _cacheOrder = new();
    private ScrollViewer? _parentScroll;

    // 选区起止点（以原始 Source 字符偏移为准，跨行复制无损还原原文）
    private int _selAnchor = -1;
    private int _selActive = -1;
    private bool _isSelecting;
    private double? _preferredCaretX;

    // 缓存当前主题画刷，避免渲染循环重复查找资源
    private IBrush? _inkBrush;
    private IBrush? _selectionBrush;
    private IBrush? _keyBrush;
    private IBrush? _stringBrush;
    private IBrush? _numberBrush;
    private IBrush? _mutedBrush;
    private IBrush? _searchTileBrush;

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Syntax { get => GetValue(SyntaxProperty); set => SetValue(SyntaxProperty, value); }
    public string? Search { get => GetValue(SearchProperty); set => SetValue(SearchProperty, value); }
    public FontFamily EditorFont { get => GetValue(EditorFontProperty); set => SetValue(EditorFontProperty, value); }
    public double EditorSize { get => GetValue(EditorSizeProperty); set => SetValue(EditorSizeProperty, value); }
    public double RowHeight { get => GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }

    public VirtualizedCodeSurface()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        ActualThemeVariantChanged += (_, _) =>
        {
            RefreshBrushes();
            ClearLayoutCache();
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _parentScroll = this.FindAncestorOfType<ScrollViewer>();
        if (_parentScroll is not null)
            _parentScroll.ScrollChanged += OnParentScrollChanged;
        RefreshBrushes();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_parentScroll is not null)
        {
            _parentScroll.ScrollChanged -= OnParentScrollChanged;
            _parentScroll = null;
        }
        ClearLayoutCache();
    }

    private void OnParentScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            RebuildLines();
            _selAnchor = _selActive = -1;
            ClearLayoutCache();
            InvalidateMeasure();
            InvalidateVisual();
        }
        else if (change.Property == SyntaxProperty || change.Property == SearchProperty
                 || change.Property == EditorFontProperty || change.Property == EditorSizeProperty
                 || change.Property == RowHeightProperty)
        {
            ClearLayoutCache();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private void RebuildLines()
    {
        var src = Source;
        if (string.IsNullOrEmpty(src))
        {
            _lines = [];
            _maxLineWidth = 0;
            return;
        }

        var list = new List<DisplayLine>(Math.Min(1024, src.Length / 40 + 1));
        var maxChars = 0;
        var pos = 0;
        var len = src.Length;

        while (pos < len)
        {
            var nl = src.IndexOf('\n', pos);
            var lineEnd = nl < 0 ? len : nl;
            var contentEnd = (lineEnd > pos && src[lineEnd - 1] == '\r') ? lineEnd - 1 : lineEnd;
            var lineLen = contentEnd - pos;

            if (lineLen <= MaxDisplayCharsPerLine)
            {
                list.Add(new DisplayLine(src.Substring(pos, lineLen), pos, lineLen, true));
                if (lineLen > maxChars) maxChars = lineLen;
            }
            else
            {
                // 超长单行按固定块切分，保证滚动与命中测试始终 O(1) 流畅
                var offset = pos;
                while (offset < contentEnd)
                {
                    var chunk = Math.Min(MaxDisplayCharsPerLine, contentEnd - offset);
                    list.Add(new DisplayLine(src.Substring(offset, chunk), offset, chunk, offset + chunk >= contentEnd));
                    if (chunk > maxChars) maxChars = chunk;
                    offset += chunk;
                }
            }

            if (nl < 0) break;
            pos = nl + 1;
            if (pos == len)
                list.Add(new DisplayLine(string.Empty, pos, 0, true));
        }

        _lines = list.ToArray();
        // 估算最大行宽（等宽字体约 0.62 * FontSize），避免测量阶段对全部行排版
        _maxLineWidth = maxChars * (EditorSize * 0.62) + 28;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var rowH = Math.Max(12, RowHeight);
        var totalHeight = Math.Max(_lines.Length * rowH + 8, _parentScroll?.Viewport.Height ?? 0);
        var totalWidth = Math.Max(_maxLineWidth, _parentScroll?.Viewport.Width ?? 0);
        return new Size(
            double.IsInfinity(availableSize.Width) ? totalWidth : Math.Max(totalWidth, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? totalHeight : Math.Max(totalHeight, availableSize.Height));
    }

    public override void Render(DrawingContext context)
    {
        // 绘制透明底确保整个代码块（含行间隙与底部空白）始终命中 I-beam 光标和点击事件
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        if (_lines.Length == 0) return;
        if (_inkBrush is null) RefreshBrushes();

        var rowH = Math.Max(12, RowHeight);
        var padX = 9.0;
        var padY = 4.0;

        var viewTop = _parentScroll?.Offset.Y ?? 0;
        var viewHeight = _parentScroll is { Viewport.Height: > 0 } ? _parentScroll.Viewport.Height : Bounds.Height;

        var firstLine = Math.Clamp((int)Math.Floor((viewTop - padY) / rowH) - 1, 0, _lines.Length - 1);
        var lastLine = Math.Clamp((int)Math.Ceiling((viewTop + viewHeight - padY) / rowH) + 1, 0, _lines.Length - 1);

        var hasSel = _selAnchor >= 0 && _selActive >= 0 && _selAnchor != _selActive;
        var selStart = hasSel ? Math.Min(_selAnchor, _selActive) : 0;
        var selEnd = hasSel ? Math.Max(_selAnchor, _selActive) : 0;

        for (var i = firstLine; i <= lastLine; i++)
        {
            var line = _lines[i];
            var y = padY + i * rowH;
            var layout = GetOrCreateLayout(i);

            if (hasSel && _selectionBrush is not null)
            {
                var lineStart = line.SourceStart;
                var lineEnd = lineStart + line.SourceLength;
                if (selEnd > lineStart && selStart <= lineEnd)
                {
                    var localStart = Math.Clamp(selStart - lineStart, 0, line.SourceLength);
                    var localEnd = Math.Clamp(selEnd - lineStart, 0, line.SourceLength);
                    if (localEnd > localStart)
                    {
                        foreach (var rect in layout.HitTestTextRange(localStart, localEnd - localStart))
                        {
                            if (rect.Width <= 0 || rect.Height <= 0) continue;
                            var drawRect = new Rect(padX + rect.X, y + rect.Y, rect.Width, Math.Min(rowH, rect.Height));
                            context.DrawRectangle(_selectionBrush, null, new RoundedRect(drawRect, 3));
                        }
                    }
                    else if (selEnd > lineEnd && line.SourceLength == 0)
                    {
                        // 空行在多行选区内显示微小占位高亮
                        context.DrawRectangle(_selectionBrush, null, new RoundedRect(new Rect(padX, y, 6, rowH - 2), 2));
                    }
                }
            }

            layout.Draw(context, new Point(padX, y));
        }

        // 聚焦时绘制只读光标，便于用户通过键盘精确移动与 Shift 扩选范围
        if (IsFocused && _selActive >= 0 && Source is not null)
        {
            var caretLineIdx = FindDisplayLineIndex(_selActive);
            if (caretLineIdx >= firstLine && caretLineIdx <= lastLine)
            {
                var caretLine = _lines[caretLineIdx];
                var localCol = Math.Clamp(_selActive - caretLine.SourceStart, 0, caretLine.SourceLength);
                var layout = GetOrCreateLayout(caretLineIdx);
                var hitRect = layout.HitTestTextPosition(localCol);
                var caretX = padX + hitRect.X;
                var caretY = padY + caretLineIdx * rowH + 1;
                var caretH = Math.Max(10, rowH - 2);
                context.FillRectangle(_inkBrush ?? Brushes.Gray, new Rect(caretX, caretY, 1.5, caretH));
            }
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (_selActive < 0 && Source is { Length: > 0 })
            _selAnchor = _selActive = 0;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        Focus();
        var pos = HitTestSourceOffset(e.GetPosition(this));
        if (e.ClickCount == 2 && Source is { Length: > 0 } src)
        {
            SelectWordAt(src, pos);
            _isSelecting = false;
        }
        else if (e.ClickCount >= 3 && Source is { Length: > 0 })
        {
            SelectLineAt(e.GetPosition(this));
            _isSelecting = false;
        }
        else
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _selAnchor >= 0)
                _selActive = pos;
            else
                _selAnchor = _selActive = pos;
            _isSelecting = true;
            _preferredCaretX = null;
            e.Pointer.Capture(this);
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isSelecting) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _isSelecting = false;
            e.Pointer.Capture(null);
            return;
        }

        var next = HitTestSourceOffset(e.GetPosition(this));
        if (next != _selActive)
        {
            _selActive = next;
            _preferredCaretX = null;
            InvalidateVisual();
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isSelecting) return;
        _isSelecting = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Source is not { Length: > 0 } src || _lines.Length == 0) return;

        var isMac = OperatingSystem.IsMacOS();
        var primary = isMac ? KeyModifiers.Meta : KeyModifiers.Control;
        var mods = e.KeyModifiers;
        var shift = mods.HasFlag(KeyModifiers.Shift);
        var modsNoShift = mods & ~KeyModifiers.Shift;

        if (mods == primary && e.Key == Key.A)
        {
            _selAnchor = 0;
            _selActive = src.Length;
            _preferredCaretX = null;
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (mods == primary && e.Key == Key.C)
        {
            _ = CopySelectionAsync();
            e.Handled = true;
            return;
        }

        var wordMod = isMac ? KeyModifiers.Alt : KeyModifiers.Control;
        var hasSel = _selAnchor >= 0 && _selActive >= 0 && _selAnchor != _selActive;
        var cur = _selActive >= 0 ? Math.Clamp(_selActive, 0, src.Length) : 0;
        if (_selAnchor < 0) _selAnchor = cur;

        int next;
        var verticalMove = false;
        switch (e.Key)
        {
            case Key.Left:
                if (isMac && modsNoShift == KeyModifiers.Meta)
                    next = GetDisplayLineStart(cur);
                else if (modsNoShift == wordMod)
                    next = MoveWordLeft(src, cur);
                else if (!shift && hasSel && modsNoShift == KeyModifiers.None)
                    next = Math.Min(_selAnchor, _selActive);
                else
                    next = StepLeft(src, cur);
                break;

            case Key.Right:
                if (isMac && modsNoShift == KeyModifiers.Meta)
                    next = GetDisplayLineEnd(cur);
                else if (modsNoShift == wordMod)
                    next = MoveWordRight(src, cur);
                else if (!shift && hasSel && modsNoShift == KeyModifiers.None)
                    next = Math.Max(_selAnchor, _selActive);
                else
                    next = StepRight(src, cur);
                break;

            case Key.Up:
                if (isMac && modsNoShift == KeyModifiers.Meta)
                    next = 0;
                else
                {
                    verticalMove = true;
                    next = MoveVertical(cur, -1);
                }
                break;

            case Key.Down:
                if (isMac && modsNoShift == KeyModifiers.Meta)
                    next = src.Length;
                else
                {
                    verticalMove = true;
                    next = MoveVertical(cur, 1);
                }
                break;

            case Key.PageUp:
            case Key.PageDown:
                verticalMove = true;
                var rowH = Math.Max(12, RowHeight);
                var viewH = _parentScroll is { Viewport.Height: > 0 } ? _parentScroll.Viewport.Height : Bounds.Height;
                var pageLines = Math.Max(1, (int)(viewH / rowH) - 1);
                next = MoveVertical(cur, e.Key == Key.PageUp ? -pageLines : pageLines);
                break;

            case Key.Home:
                next = modsNoShift == KeyModifiers.Control ? 0 : GetDisplayLineStart(cur);
                break;

            case Key.End:
                next = modsNoShift == KeyModifiers.Control ? src.Length : GetDisplayLineEnd(cur);
                break;

            default:
                return;
        }

        if (!verticalMove)
            _preferredCaretX = null;

        _selActive = Math.Clamp(next, 0, src.Length);
        if (!shift)
            _selAnchor = _selActive;

        ScrollCaretIntoView(_selActive);
        InvalidateVisual();
        e.Handled = true;
    }

    private static int StepLeft(string src, int pos)
    {
        if (pos <= 0) return 0;
        var next = pos - 1;
        if (next > 0 && src[next] == '\n' && src[next - 1] == '\r')
            next--;
        return next;
    }

    private static int StepRight(string src, int pos)
    {
        if (pos >= src.Length) return src.Length;
        var next = pos + 1;
        if (pos < src.Length && src[pos] == '\r' && next < src.Length && src[next] == '\n')
            next++;
        return next;
    }

    private static int MoveWordLeft(string src, int pos)
    {
        var i = Math.Clamp(pos, 0, src.Length);
        while (i > 0 && !IsWordChar(src[i - 1])) i--;
        while (i > 0 && IsWordChar(src[i - 1])) i--;
        return i;
    }

    private static int MoveWordRight(string src, int pos)
    {
        var i = Math.Clamp(pos, 0, src.Length);
        while (i < src.Length && IsWordChar(src[i])) i++;
        while (i < src.Length && !IsWordChar(src[i])) i++;
        return i;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';

    private int FindDisplayLineIndex(int sourceOffset)
    {
        if (_lines.Length == 0) return 0;
        // 二分查找 sourceOffset 所属展示行，保证大响应体键盘移动始终 O(log N)
        var lo = 0;
        var hi = _lines.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var line = _lines[mid];
            if (sourceOffset < line.SourceStart)
                hi = mid - 1;
            else if (sourceOffset > line.SourceStart + line.SourceLength)
                lo = mid + 1;
            else
                return mid;
        }
        return Math.Clamp(hi, 0, _lines.Length - 1);
    }

    private int GetDisplayLineStart(int sourceOffset) => _lines[FindDisplayLineIndex(sourceOffset)].SourceStart;

    private int GetDisplayLineEnd(int sourceOffset)
    {
        var line = _lines[FindDisplayLineIndex(sourceOffset)];
        return line.SourceStart + line.SourceLength;
    }

    private int MoveVertical(int sourceOffset, int deltaLines)
    {
        var curIdx = FindDisplayLineIndex(sourceOffset);
        var curLine = _lines[curIdx];
        if (_preferredCaretX is null)
        {
            var localCol = Math.Clamp(sourceOffset - curLine.SourceStart, 0, curLine.SourceLength);
            var curLayout = GetOrCreateLayout(curIdx);
            _preferredCaretX = curLayout.HitTestTextPosition(localCol).X;
        }

        var targetIdx = Math.Clamp(curIdx + deltaLines, 0, _lines.Length - 1);
        var targetLine = _lines[targetIdx];
        if (targetLine.SourceLength == 0) return targetLine.SourceStart;

        var targetLayout = GetOrCreateLayout(targetIdx);
        var hit = targetLayout.HitTestPoint(new Point(Math.Max(0, _preferredCaretX.Value), Math.Max(12, RowHeight) * 0.5));
        var col = hit.TextPosition + (hit.IsTrailing ? 1 : 0);
        return targetLine.SourceStart + Math.Clamp(col, 0, targetLine.SourceLength);
    }

    private void ScrollCaretIntoView(int sourceOffset)
    {
        if (_parentScroll is null || _lines.Length == 0) return;
        var rowH = Math.Max(12, RowHeight);
        var lineIdx = FindDisplayLineIndex(sourceOffset);
        var line = _lines[lineIdx];
        var localCol = Math.Clamp(sourceOffset - line.SourceStart, 0, line.SourceLength);
        var layout = GetOrCreateLayout(lineIdx);
        var caretX = 9.0 + layout.HitTestTextPosition(localCol).X;
        var caretTop = 4.0 + lineIdx * rowH;
        var caretBottom = caretTop + rowH;

        var offsetX = _parentScroll.Offset.X;
        var offsetY = _parentScroll.Offset.Y;
        var viewW = _parentScroll.Viewport.Width;
        var viewH = _parentScroll.Viewport.Height;

        if (viewH > 0)
        {
            if (caretTop < offsetY) offsetY = Math.Max(0, caretTop - 4);
            else if (caretBottom > offsetY + viewH) offsetY = caretBottom - viewH + 4;
        }
        if (viewW > 0)
        {
            if (caretX < offsetX + 12) offsetX = Math.Max(0, caretX - 24);
            else if (caretX > offsetX + viewW - 12) offsetX = caretX - viewW + 24;
        }

        if (Math.Abs(offsetX - _parentScroll.Offset.X) > 0.5 || Math.Abs(offsetY - _parentScroll.Offset.Y) > 0.5)
            _parentScroll.Offset = new Vector(offsetX, offsetY);
    }

    private async Task CopySelectionAsync()
    {
        if (Source is not { Length: > 0 } src || _selAnchor < 0 || _selActive < 0 || _selAnchor == _selActive)
            return;
        var start = Math.Clamp(Math.Min(_selAnchor, _selActive), 0, src.Length);
        var end = Math.Clamp(Math.Max(_selAnchor, _selActive), 0, src.Length);
        if (end <= start) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(src[start..end]);
    }

    private int HitTestSourceOffset(Point point)
    {
        if (_lines.Length == 0) return 0;
        var rowH = Math.Max(12, RowHeight);
        var lineIndex = Math.Clamp((int)Math.Floor((point.Y - 4.0) / rowH), 0, _lines.Length - 1);
        var line = _lines[lineIndex];
        if (line.SourceLength == 0) return line.SourceStart;

        var layout = GetOrCreateLayout(lineIndex);
        var localX = Math.Max(0, point.X - 9.0);
        var hit = layout.HitTestPoint(new Point(localX, rowH * 0.5));
        var col = hit.TextPosition + (hit.IsTrailing ? 1 : 0);
        return line.SourceStart + Math.Clamp(col, 0, line.SourceLength);
    }

    private void SelectWordAt(string src, int offset)
    {
        if (src.Length == 0) return;
        var idx = Math.Clamp(offset, 0, src.Length - 1);
        static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
        var left = idx;
        while (left > 0 && IsWordChar(src[left - 1])) left--;
        var right = idx;
        while (right < src.Length && IsWordChar(src[right])) right++;
        _selAnchor = left;
        _selActive = Math.Max(right, Math.Min(src.Length, left + 1));
    }

    private void SelectLineAt(Point point)
    {
        if (_lines.Length == 0) return;
        var rowH = Math.Max(12, RowHeight);
        var lineIndex = Math.Clamp((int)Math.Floor((point.Y - 4.0) / rowH), 0, _lines.Length - 1);
        var line = _lines[lineIndex];
        _selAnchor = line.SourceStart;
        _selActive = line.SourceStart + line.SourceLength;
    }

    private TextLayout GetOrCreateLayout(int lineIndex)
    {
        if (_layoutCache.TryGetValue(lineIndex, out var cached))
            return cached;

        var text = _lines[lineIndex].Text;
        var typeface = new Typeface(EditorFont);
        var overrides = BuildStyleOverrides(text, typeface);

        var layout = new TextLayout(
            text: text,
            typeface: typeface,
            fontSize: EditorSize,
            foreground: _inkBrush ?? Brushes.Gray,
            textAlignment: TextAlignment.Left,
            textWrapping: TextWrapping.NoWrap,
            lineHeight: RowHeight,
            textStyleOverrides: overrides);

        _layoutCache[lineIndex] = layout;
        _cacheOrder.Enqueue(lineIndex);
        while (_cacheOrder.Count > MaxCachedLayouts)
        {
            var old = _cacheOrder.Dequeue();
            if (_layoutCache.Remove(old, out var oldLayout))
                oldLayout.Dispose();
        }
        return layout;
    }

    private IReadOnlyList<ValueSpan<TextRunProperties>>? BuildStyleOverrides(string lineText, Typeface typeface)
    {
        if (lineText.Length == 0) return null;
        var kind = NormalizeSyntax(Syntax);
        var regex = kind switch
        {
            "JSON" => JsonTokens(),
            "HTML" or "XML" => MarkupTokens(),
            "JAVASCRIPT" => JsTokens(),
            "TEXT" => null,
            _ => CodeTokens()
        };

        List<ValueSpan<TextRunProperties>>? spans = null;
        if (regex is not null)
        {
            foreach (Match match in regex.Matches(lineText))
            {
                var fg = match.Groups["comment"].Success ? _mutedBrush
                    : match.Groups["key"].Success ? _keyBrush
                    : match.Groups["string"].Success ? _stringBrush
                    : _numberBrush;
                if (fg is null) continue;
                spans ??= [];
                spans.Add(new ValueSpan<TextRunProperties>(
                    match.Index,
                    match.Length,
                    new GenericTextRunProperties(typeface, EditorSize, foregroundBrush: fg)));
            }
        }

        if (!string.IsNullOrEmpty(Search) && _searchTileBrush is not null)
        {
            var searchIdx = 0;
            while ((searchIdx = lineText.IndexOf(Search, searchIdx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                spans ??= [];
                spans.Add(new ValueSpan<TextRunProperties>(
                    searchIdx,
                    Search.Length,
                    new GenericTextRunProperties(typeface, EditorSize, foregroundBrush: _inkBrush, backgroundBrush: _searchTileBrush)));
                searchIdx += Search.Length;
            }
        }

        return spans;
    }

    private void ClearLayoutCache()
    {
        foreach (var layout in _layoutCache.Values)
            layout.Dispose();
        _layoutCache.Clear();
        _cacheOrder.Clear();
    }

    private void RefreshBrushes()
    {
        _inkBrush = ResolveBrush("Ink");
        _selectionBrush = ResolveBrush("CodeSelection");
        _keyBrush = ResolveBrush("JsonKey");
        _stringBrush = ResolveBrush("JsonString");
        _numberBrush = ResolveBrush("JsonNumber");
        _mutedBrush = ResolveBrush("Muted");
        _searchTileBrush = ResolveBrush("VariableTile");
    }

    private IBrush? ResolveBrush(string key) =>
        Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true ? value as IBrush : null;

    private static string NormalizeSyntax(string? syntax) => (syntax ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "JS" or "JAVASCRIPT" or "TYPESCRIPT" or "TS" => "JAVASCRIPT",
        "HTML" or "XHTML" => "HTML",
        "XML" or "SVG" or "SOAP" => "XML",
        "JSON" => "JSON",
        "TEXT" or "PLAIN" => "TEXT",
        _ => "CODE"
    };

    [GeneratedRegex("(?<key>\"(?:\\\\.|[^\"\\\\])*\")(?=\\s*:)|(?<string>\"(?:\\\\.|[^\"\\\\])*\")|(?<![\\w.])-?\\b(?:true|false|null|[0-9]+(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\\b")]
    private static partial Regex JsonTokens();

    [GeneratedRegex("(?<comment><!--[\\s\\S]*?-->)|(?<key><!DOCTYPE[^>]*>|<\\?[^?]*\\?>|</?[A-Za-z_][\\w:.-]*|/?>)|(?<string>\"[^\"]*\"|'[^']*')|(?<num>(?<=\\s)[A-Za-z_][\\w:.-]*(?=\\s*=))", RegexOptions.IgnoreCase)]
    private static partial Regex MarkupTokens();

    [GeneratedRegex("(?<comment>//[^\\r\\n]*|/\\*[\\s\\S]*?\\*/)|(?<string>\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'|`(?:\\\\.|[^`\\\\])*`)|(?<key>\\b(?:const|let|var|function|return|async|await|if|else|for|while|do|switch|case|default|break|continue|try|catch|finally|throw|new|class|extends|import|export|from|typeof|instanceof|in|of|this|super|true|false|null|undefined|void)\\b)|(?<num>(?<![\\w.])(?:0x[0-9a-fA-F]+|[0-9]+(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\\b)")]
    private static partial Regex JsTokens();

    [GeneratedRegex("(?<string>\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*')|(?<key>\\b[A-Z][A-Z0-9_]+\\b)|(?<![\\w-])--?[a-zA-Z][a-zA-Z-]*|\\b(?:curl|const|var|let|return|import|await|func|using|new|true|false)\\b")]
    private static partial Regex CodeTokens();
}

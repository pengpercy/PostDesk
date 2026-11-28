using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

/// <summary>
/// 轻量语法高亮只读文本控件：支持 JSON、JavaScript、HTML、XML、URL 变量与通用代码片段；
/// 重写选区绘制以提供 3px 微圆角高亮，并通过视口裁剪与画刷缓存保证快速拖拽选区流畅跟手。
/// </summary>
public sealed partial class SyntaxText : SelectableTextBlock
{
    // 超过该阈值后截断后续逐 Token 着色，避免数千个 Inline Run 拖慢 Avalonia 文本命中测试
    private const int MaxHighlightedTokens = 1600;

    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<SyntaxText, string?>(nameof(Source));
    public static readonly StyledProperty<string> SyntaxProperty =
        AvaloniaProperty.Register<SyntaxText, string>(nameof(Syntax), "JSON");
    public static readonly StyledProperty<string?> SearchProperty =
        AvaloniaProperty.Register<SyntaxText, string?>(nameof(Search));

    private ScrollViewer? _parentScroll;
    private IBrush? _selectionBrush;
    private IBrush? _keyBrush;
    private IBrush? _stringBrush;
    private IBrush? _numberBrush;
    private IBrush? _mutedBrush;
    private IBrush? _variableBrush;
    private IBrush? _variableTileBrush;

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Syntax { get => GetValue(SyntaxProperty); set => SetValue(SyntaxProperty, value); }
    public string? Search { get => GetValue(SearchProperty); set => SetValue(SearchProperty, value); }
    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public SyntaxText()
    {
        // 设置透明背景确保行间隙与行尾空白区域也能命中指针事件（支持随时 I-beam 光标、拖选与点击取消选中）
        Background = Brushes.Transparent;
        ActualThemeVariantChanged += (_, _) =>
        {
            RefreshBrushes();
            Refresh();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _parentScroll = this.FindAncestorOfType<ScrollViewer>();
        RefreshBrushes();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _parentScroll = null;
    }

    protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        RefreshBrushes();
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == SyntaxProperty || change.Property == SearchProperty)
            Refresh();
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        // 用 3px 圆角矩形绘制选区，并按父级 ScrollViewer 视口做纵向裁剪，避免大文档拖拽选区卡顿
        var start = Math.Min(SelectionStart, SelectionEnd);
        var length = Math.Abs(SelectionEnd - SelectionStart);
        var brush = SelectionBrush ?? _selectionBrush;
        if (length > 0 && brush is not null)
        {
            var clipTop = _parentScroll is not null ? _parentScroll.Offset.Y - 32 : double.NegativeInfinity;
            var clipBottom = _parentScroll is not null ? _parentScroll.Offset.Y + _parentScroll.Viewport.Height + 32 : double.PositiveInfinity;

            foreach (var rect in TextLayout.HitTestTextRange(start, length))
            {
                if (rect.Width <= 0 || rect.Height <= 0) continue;
                var y = rect.Y + origin.Y;
                if (y + rect.Height < clipTop || y > clipBottom) continue;
                var translated = new Rect(rect.X + origin.X, y, rect.Width, rect.Height);
                context.DrawRectangle(brush, null, new RoundedRect(translated, 3));
            }
        }
        TextLayout.Draw(context, origin);
    }

    private void RefreshBrushes()
    {
        _selectionBrush = ResolveBrush("Selected");
        _keyBrush = ResolveBrush("JsonKey");
        _stringBrush = ResolveBrush("JsonString");
        _numberBrush = ResolveBrush("JsonNumber");
        _mutedBrush = ResolveBrush("Muted");
        _variableBrush = ResolveBrush("Variable");
        _variableTileBrush = ResolveBrush("VariableTile");
    }

    private void Refresh()
    {
        if (Inlines is not { } inlines) return;
        inlines.Clear();
        if (string.IsNullOrEmpty(Source)) return;
        if (_keyBrush is null) RefreshBrushes();

        var syntaxKind = NormalizeSyntax(Syntax);
        var regex = syntaxKind switch
        {
            "URL" => Variables(),
            "JSON" => JsonTokens(),
            "HTML" or "XML" => MarkupTokens(),
            "JAVASCRIPT" => JsTokens(),
            "TEXT" => null,
            _ => CodeTokens()
        };

        var position = 0;
        var hasSearch = !string.IsNullOrEmpty(Search);

        if (regex is not null)
        {
            var tokenCount = 0;
            foreach (Match match in regex.Matches(Source))
            {
                if (++tokenCount > MaxHighlightedTokens)
                    break;

                if (match.Index > position)
                    Add(Source[position..match.Index], null);

                var fg = syntaxKind == "URL"
                    ? _variableBrush
                    : match.Groups["comment"].Success ? _mutedBrush
                    : match.Groups["key"].Success ? _keyBrush
                    : match.Groups["string"].Success ? _stringBrush
                    : _numberBrush;

                Add(match.Value, fg, isUrlVar: syntaxKind == "URL");
                position = match.Index + match.Length;
            }
        }

        if (position < Source.Length)
            Add(Source[position..], null);

        void Add(string text, IBrush? foreground, bool isUrlVar = false)
        {
            if (text.Length == 0) return;
            var run = new Run(text);
            if (foreground is not null) run.Foreground = foreground;
            if (isUrlVar || (hasSearch && text.Contains(Search!, StringComparison.OrdinalIgnoreCase)))
                run.Background = _variableTileBrush;
            inlines.Add(run);
        }
    }

    private static string NormalizeSyntax(string? syntax) => (syntax ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "JS" or "JAVASCRIPT" or "TYPESCRIPT" or "TS" => "JAVASCRIPT",
        "HTML" or "XHTML" => "HTML",
        "XML" or "SVG" or "SOAP" => "XML",
        "JSON" => "JSON",
        "URL" => "URL",
        "TEXT" or "PLAIN" => "TEXT",
        _ => "CODE"
    };

    private IBrush? ResolveBrush(string key) =>
        Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true ? value as IBrush : null;

    [GeneratedRegex(@"\{\{[^{}]+\}\}|(?<=/):[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Variables();

    [GeneratedRegex("(?<key>\"(?:\\\\.|[^\"\\\\])*\")(?=\\s*:)|(?<string>\"(?:\\\\.|[^\"\\\\])*\")|(?<![\\w.])-?\\b(?:true|false|null|[0-9]+(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\\b")]
    private static partial Regex JsonTokens();

    // HTML / XML：注释、DOCTYPE/声明、标签名、属性名、属性值
    [GeneratedRegex("(?<comment><!--[\\s\\S]*?-->)|(?<key><!DOCTYPE[^>]*>|<\\?[^?]*\\?>|</?[A-Za-z_][\\w:.-]*|/?>)|(?<string>\"[^\"]*\"|'[^']*')|(?<num>(?<=\\s)[A-Za-z_][\\w:.-]*(?=\\s*=))", RegexOptions.IgnoreCase)]
    private static partial Regex MarkupTokens();

    // JavaScript：单行/块注释、字符串/模板字符串、关键字、数字
    [GeneratedRegex("(?<comment>//[^\\r\\n]*|/\\*[\\s\\S]*?\\*/)|(?<string>\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'|`(?:\\\\.|[^`\\\\])*`)|(?<key>\\b(?:const|let|var|function|return|async|await|if|else|for|while|do|switch|case|default|break|continue|try|catch|finally|throw|new|class|extends|import|export|from|typeof|instanceof|in|of|this|super|true|false|null|undefined|void)\\b)|(?<num>(?<![\\w.])(?:0x[0-9a-fA-F]+|[0-9]+(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\\b)")]
    private static partial Regex JsTokens();

    [GeneratedRegex("(?<string>\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*')|(?<key>\\b[A-Z][A-Z0-9_]+\\b)|(?<![\\w-])--?[a-zA-Z][a-zA-Z-]*|\\b(?:curl|const|var|let|return|import|await|func|using|new|true|false)\\b")]
    private static partial Regex CodeTokens();
}

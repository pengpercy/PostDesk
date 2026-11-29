using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Media;

namespace PostDesk.Controls;

/// <summary>
/// 带行号与实时语法高亮的代码编辑器：底层绘制圆角选区与彩色高亮，顶层由透明前景 TextBox 承接输入与光标。
/// </summary>
public partial class CodeInput : UserControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CodeInput, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string> SyntaxProperty =
        AvaloniaProperty.Register<CodeInput, string>(nameof(Syntax), "Text");
    public static readonly StyledProperty<bool> ShowLineNumbersProperty = CodeViewer.ShowLineNumbersProperty.AddOwner<CodeInput>();
    public static readonly StyledProperty<double> EditorSizeProperty = CodeViewer.EditorSizeProperty.AddOwner<CodeInput>();
    public static readonly StyledProperty<FontFamily> EditorFontProperty = CodeViewer.EditorFontProperty.AddOwner<CodeInput>();
    public static readonly DirectProperty<CodeInput, string> LineNumbersProperty = AvaloniaProperty.RegisterDirect<CodeInput, string>(nameof(LineNumbers), c => c.LineNumbers);
    public static readonly DirectProperty<CodeInput, double> RowHeightProperty = AvaloniaProperty.RegisterDirect<CodeInput, double>(nameof(RowHeight), c => c.RowHeight);
    public static readonly DirectProperty<CodeInput, bool> UseSyntaxHighlightProperty = AvaloniaProperty.RegisterDirect<CodeInput, bool>(nameof(UseSyntaxHighlight), c => c.UseSyntaxHighlight);
    private ScrollViewer? _inputScroll;
    private TextPresenter? _textPresenter;

    public CodeInput()
    {
        InitializeComponent();
        Input.TemplateApplied += (_, e) =>
        {
            if (_inputScroll is not null) _inputScroll.ScrollChanged -= SyncScroll;
            _inputScroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
            _textPresenter = e.NameScope.Find<TextPresenter>("PART_TextPresenter");
            if (_inputScroll is not null) _inputScroll.ScrollChanged += SyncScroll;
            SelectionOverlay.Attach(Input, _textPresenter);
        };
        Input.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.SelectionStartProperty
                || e.Property == TextBox.SelectionEndProperty
                || e.Property == TextBox.TextProperty)
                SelectionOverlay.InvalidateVisual();
        };
        ActualThemeVariantChanged += (_, _) => SelectionOverlay.InvalidateVisual();
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Syntax { get => GetValue(SyntaxProperty); set => SetValue(SyntaxProperty, value); }
    public bool ShowLineNumbers { get => GetValue(ShowLineNumbersProperty); set => SetValue(ShowLineNumbersProperty, value); }
    public double EditorSize { get => GetValue(EditorSizeProperty); set => SetValue(EditorSizeProperty, value); }
    public FontFamily EditorFont { get => GetValue(EditorFontProperty); set => SetValue(EditorFontProperty, value); }
    public string LineNumbers => string.Join('\n', Enumerable.Range(1, (Text?.Count(c => c == '\n') ?? 0) + 1));
    public double RowHeight => EditorSize + 6;
    public bool UseSyntaxHighlight => !string.Equals(Syntax, "Text", StringComparison.OrdinalIgnoreCase);

    private void SyncScroll(object? sender, ScrollChangedEventArgs e)
    {
        if (_inputScroll is null) return;
        GutterScroll.Offset = new Vector(0, _inputScroll.Offset.Y);
        HighlightScroll.Offset = _inputScroll.Offset;
        SelectionOverlay.InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) RaisePropertyChanged(LineNumbersProperty, null!, LineNumbers);
        if (change.Property == EditorSizeProperty) RaisePropertyChanged(RowHeightProperty, 0, RowHeight);
        if (change.Property == SyntaxProperty) RaisePropertyChanged(UseSyntaxHighlightProperty, false, UseSyntaxHighlight);
    }
}

/// <summary>
/// 同步 TextBox 内部 TextPresenter 的选区布局，在底层绘制 3px 圆角选区高亮（含视口裁剪与画刷缓存）。
/// </summary>
public sealed class RoundedSelectionOverlay : Control
{
    private TextBox? _input;
    private TextPresenter? _presenter;
    private IBrush? _selectionBrush;

    public RoundedSelectionOverlay() => ActualThemeVariantChanged += (_, _) => RefreshBrush();

    internal void Attach(TextBox input, TextPresenter? presenter)
    {
        _input = input;
        _presenter = presenter;
        RefreshBrush();
        InvalidateVisual();
    }

    private void RefreshBrush()
    {
        _selectionBrush = Application.Current?.TryGetResource("CodeSelection", ActualThemeVariant, out var value) == true
            ? value as IBrush
            : null;
    }

    public override void Render(DrawingContext context)
    {
        if (_input is null || _presenter?.TextLayout is not { } layout) return;
        var start = Math.Min(_input.SelectionStart, _input.SelectionEnd);
        var length = Math.Abs(_input.SelectionEnd - _input.SelectionStart);
        if (length <= 0) return;

        if (_selectionBrush is null) RefreshBrush();
        if (_selectionBrush is not { } brush) return;

        if (_presenter.TranslatePoint(default, this) is not { } origin) return;

        var maxH = Bounds.Height + 16;
        foreach (var rect in layout.HitTestTextRange(start, length))
        {
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var y = rect.Y + origin.Y;
            if (y + rect.Height < -16 || y > maxH) continue;
            var translated = new Rect(rect.X + origin.X, y, rect.Width, rect.Height);
            context.DrawRectangle(brush, null, new RoundedRect(translated, 3));
        }
    }
}

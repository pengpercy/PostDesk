using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PostDesk.Controls;

public partial class CodeViewer : UserControl
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<CodeViewer, string?>(nameof(Source));
    public static readonly StyledProperty<string> SyntaxProperty = AvaloniaProperty.Register<CodeViewer, string>(nameof(Syntax), "JSON");
    public static readonly StyledProperty<string?> SearchProperty = AvaloniaProperty.Register<CodeViewer, string?>(nameof(Search));
    public static readonly StyledProperty<bool> ShowLineNumbersProperty = AvaloniaProperty.Register<CodeViewer, bool>(nameof(ShowLineNumbers), true);
    public static readonly StyledProperty<double> EditorSizeProperty = AvaloniaProperty.Register<CodeViewer, double>(nameof(EditorSize), 12);
    public static readonly StyledProperty<FontFamily> EditorFontProperty = AvaloniaProperty.Register<CodeViewer, FontFamily>(nameof(EditorFont),
        new FontFamily("SF Mono, Menlo, Consolas, DejaVu Sans Mono, monospace"));
    public static readonly DirectProperty<CodeViewer, string> LineNumbersProperty = AvaloniaProperty.RegisterDirect<CodeViewer, string>(nameof(LineNumbers), c => c.LineNumbers);
    public static readonly DirectProperty<CodeViewer, double> RowHeightProperty = AvaloniaProperty.RegisterDirect<CodeViewer, double>(nameof(RowHeight), c => c.RowHeight);

    public CodeViewer() => InitializeComponent();

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Syntax { get => GetValue(SyntaxProperty); set => SetValue(SyntaxProperty, value); }
    public string? Search { get => GetValue(SearchProperty); set => SetValue(SearchProperty, value); }
    public bool ShowLineNumbers { get => GetValue(ShowLineNumbersProperty); set => SetValue(ShowLineNumbersProperty, value); }
    public double EditorSize { get => GetValue(EditorSizeProperty); set => SetValue(EditorSizeProperty, value); }
    public FontFamily EditorFont { get => GetValue(EditorFontProperty); set => SetValue(EditorFontProperty, value); }
    public string LineNumbers => string.IsNullOrEmpty(Source) ? string.Empty : string.Join('\n', Enumerable.Range(1, Source.Count(c => c == '\n') + 1));
    public double RowHeight => EditorSize + 6;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) RaisePropertyChanged(LineNumbersProperty, null!, LineNumbers);
        if (change.Property == EditorSizeProperty) RaisePropertyChanged(RowHeightProperty, 0, RowHeight);
    }
}

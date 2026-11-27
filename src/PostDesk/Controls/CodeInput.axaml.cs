using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;

namespace PostDesk.Controls;

public partial class CodeInput : UserControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CodeInput, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> ShowLineNumbersProperty = CodeViewer.ShowLineNumbersProperty.AddOwner<CodeInput>();
    public static readonly StyledProperty<double> EditorSizeProperty = CodeViewer.EditorSizeProperty.AddOwner<CodeInput>();
    public static readonly StyledProperty<FontFamily> EditorFontProperty = CodeViewer.EditorFontProperty.AddOwner<CodeInput>();
    public static readonly DirectProperty<CodeInput, string> LineNumbersProperty = AvaloniaProperty.RegisterDirect<CodeInput, string>(nameof(LineNumbers), c => c.LineNumbers);
    public static readonly DirectProperty<CodeInput, double> RowHeightProperty = AvaloniaProperty.RegisterDirect<CodeInput, double>(nameof(RowHeight), c => c.RowHeight);
    private ScrollViewer? _inputScroll;

    public CodeInput()
    {
        InitializeComponent();
        Input.TemplateApplied += (_, e) =>
        {
            if (_inputScroll is not null) _inputScroll.ScrollChanged -= SyncScroll;
            _inputScroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
            if (_inputScroll is not null) _inputScroll.ScrollChanged += SyncScroll;
        };
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool ShowLineNumbers { get => GetValue(ShowLineNumbersProperty); set => SetValue(ShowLineNumbersProperty, value); }
    public double EditorSize { get => GetValue(EditorSizeProperty); set => SetValue(EditorSizeProperty, value); }
    public FontFamily EditorFont { get => GetValue(EditorFontProperty); set => SetValue(EditorFontProperty, value); }
    public string LineNumbers => string.Join('\n', Enumerable.Range(1, (Text?.Count(c => c == '\n') ?? 0) + 1));
    public double RowHeight => EditorSize + 6;

    private void SyncScroll(object? sender, ScrollChangedEventArgs e)
    {
        if (_inputScroll is not null) GutterScroll.Offset = new Vector(0, _inputScroll.Offset.Y);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) RaisePropertyChanged(LineNumbersProperty, null!, LineNumbers);
        if (change.Property == EditorSizeProperty) RaisePropertyChanged(RowHeightProperty, 0, RowHeight);
    }
}

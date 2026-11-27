using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;

namespace PostDesk.Controls;

public sealed partial class SyntaxText : SelectableTextBlock
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<SyntaxText, string?>(nameof(Source));
    public static readonly StyledProperty<string> SyntaxProperty =
        AvaloniaProperty.Register<SyntaxText, string>(nameof(Syntax), "JSON");
    public static readonly StyledProperty<string?> SearchProperty =
        AvaloniaProperty.Register<SyntaxText, string?>(nameof(Search));

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Syntax { get => GetValue(SyntaxProperty); set => SetValue(SyntaxProperty, value); }
    public string? Search { get => GetValue(SearchProperty); set => SetValue(SearchProperty, value); }
    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public SyntaxText() => ActualThemeVariantChanged += (_, _) => Refresh();

    protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == SyntaxProperty || change.Property == SearchProperty) Refresh();
    }

    private void Refresh()
    {
        if (Inlines is not { } inlines) return;
        inlines.Clear();
        if (string.IsNullOrEmpty(Source)) return;
        var position = 0;
        var syntax = Syntax switch { "URL" => Variables(), "JSON" => JsonTokens(), "Text" => null, _ => CodeTokens() };
        if (syntax is not null)
        {
            foreach (Match match in syntax.Matches(Source))
            {
                Add(Source[position..match.Index]);
                var key = Syntax == "URL" ? "Variable" : match.Groups["key"].Success ? "JsonKey"
                    : match.Groups["string"].Success ? "JsonString" : "JsonNumber";
                Add(match.Value, key);
                position = match.Index + match.Length;
            }
        }
        Add(Source[position..]);

        void Add(string text, string? key = null)
        {
            if (text.Length == 0) return;
            var run = new Run(text);
            if (key is not null && Brush(key) is { } foreground) run.Foreground = foreground;
            if ((Syntax == "URL" && key is not null) || (Search is { Length: > 0 } && text.Contains(Search, StringComparison.OrdinalIgnoreCase)))
                run.Background = Brush("VariableTile");
            inlines.Add(run);
        }
    }

    private IBrush? Brush(string key) => Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true ? value as IBrush : null;

    [GeneratedRegex(@"\{\{[^{}]+\}\}|(?<=/):[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Variables();

    [GeneratedRegex("(?<key>\"(?:\\\\.|[^\"\\\\])*\")(?=\\s*:)|(?<string>\"(?:\\\\.|[^\"\\\\])*\")|(?<![\\w.])-?\\b(?:true|false|null|[0-9]+(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\\b")]
    private static partial Regex JsonTokens();

    [GeneratedRegex("(?<string>\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*')|(?<key>\\b[A-Z][A-Z0-9_]+\\b)|(?<![\\w-])--?[a-zA-Z][a-zA-Z-]*|\\b(?:curl|const|var|let|return|import|await|func|using|new|true|false)\\b")]
    private static partial Regex CodeTokens();
}

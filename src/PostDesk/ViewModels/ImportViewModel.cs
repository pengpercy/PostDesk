using System.Collections.ObjectModel;
using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Importers;
using PostDesk.Core.Models;

namespace PostDesk.ViewModels;

public sealed partial class ImportViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly List<PostmanImportResult> _files = [];
    private RequestDefinition? _rawRequest;
    [ObservableProperty] private string _rawText = string.Empty;
    [ObservableProperty] private string _importError = string.Empty;
    [ObservableProperty] private bool _isReviewing;
    [ObservableProperty] private bool _isReading;

    public ImportViewModel(MainWindowViewModel workspace)
    {
        _workspace = workspace;
        Modes = new(workspace.Language, ("Paste", "Paste cURL / Raw Text"), ("File", "Import Postman Files"));
        Modes.Changed += () =>
        {
            IsReviewing = false;
            ImportError = string.Empty;
            NotifyPreview();
        };
    }

    public ChoiceGroup Modes { get; }
    public ObservableCollection<string> FileNames { get; } = [];
    public bool IsPaste => Modes.Value == "Paste";
    public bool IsFile => Modes.Value == "File";
    public bool HasInput => IsPaste ? !string.IsNullOrWhiteSpace(RawText) : _files.Count > 0;
    public string PreviewTitle => $"{_workspace.Language.Text("ImportInto", "Import into")} {_workspace.WorkspaceLabel}";
    public string ReviewText => IsPaste
        ? _rawRequest is null ? string.Empty : $"{_rawRequest.Method}  {_rawRequest.Url}"
        : string.Join("\n", _files.SelectMany(file => file.Collections.Select(c => c.Name)
            .Concat(file.Environments.Select(e => e.Name))).Concat(_files.SelectMany(file => file.Warnings)));
    public string SubmitLabel => IsReviewing ? _workspace.Language.Text("Import", "Import") : _workspace.Language.Text("ReviewImport", "Review Import");
    public event Action? CloseRequested;
    public Func<Task<IReadOnlyList<ImportFile>>>? ChooseFiles { get; set; }

    partial void OnRawTextChanged(string value)
    {
        ImportError = string.Empty;
        if (IsReviewing) IsReviewing = false;
        NotifyPreview();
    }
    partial void OnIsReviewingChanged(bool value) => NotifyPreview();

    private void NotifyPreview()
    {
        OnPropertyChanged(nameof(IsPaste));
        OnPropertyChanged(nameof(IsFile));
        OnPropertyChanged(nameof(HasInput));
        OnPropertyChanged(nameof(ReviewText));
        OnPropertyChanged(nameof(SubmitLabel));
    }

    internal void Translate()
    {
        Modes.Translate();
        OnPropertyChanged(nameof(PreviewTitle));
        NotifyPreview();
    }

    public async Task AddFilesAsync(IEnumerable<ImportFile> files)
    {
        if (IsReading) return;
        Modes.Set("File");
        IsReading = true;
        IsReviewing = false;
        ImportError = string.Empty;
        try
        {
            foreach (var file in files)
            {
                try
                {
                    using var stream = await file.OpenReadAsync();
                    if (file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
                        {
                            using var input = entry.Open();
                            await ReadJsonAsync(input);
                        }
                    }
                    else await ReadJsonAsync(stream);
                    FileNames.Add(file.Name);
                }
                catch (Exception e) when (e is IOException or FormatException or System.Text.Json.JsonException or UnauthorizedAccessException)
                {
                    ImportError = $"{file.Name} · {e.Message}";
                }
            }
        }
        finally
        {
            IsReading = false;
            NotifyPreview();
        }
    }

    private async Task ReadJsonAsync(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var result = PostmanImporter.ImportJson(await reader.ReadToEndAsync());
        if (result.Collections.Count + result.Environments.Count + result.Globals.Count > 0) _files.Add(result);
        else if (result.Warnings.Count > 0) ImportError = string.Join("\n", result.Warnings);
    }

    [RelayCommand]
    private async Task ChooseFilesAsync()
    {
        if (ChooseFiles is null) return;
        var files = await ChooseFiles();
        if (files.Count > 0) await AddFilesAsync(files);
    }
    [RelayCommand] private void Cancel() => CloseRequested?.Invoke();
    [RelayCommand]
    private void Submit()
    {
        if (!HasInput || IsReading) return;
        ImportError = string.Empty;
        if (!IsReviewing)
        {
            try
            {
                if (IsPaste)
                {
                    var text = RawText.Trim();
                    _rawRequest = CurlImporter.LooksLikeCurl(text) ? CurlImporter.Parse(text) : ParseRawRequest(text);
                }
                IsReviewing = true;
            }
            catch (FormatException e) { ImportError = e.Message; }
            return;
        }

        if (IsPaste && _rawRequest is not null) _workspace.AddImportedRequest(_rawRequest);
        else foreach (var file in _files) _workspace.AddImported(file);
        CloseRequested?.Invoke();
    }

    private static RequestDefinition ParseRawRequest(string input)
    {
        using var reader = new StringReader(input);
        var first = reader.ReadLine() ?? string.Empty;
        var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var url = parts.Length > 1 ? parts[1] : first;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
            throw new FormatException("Enter an HTTP URL, an HTTP request line, or a cURL command.");
        var definition = new RequestDefinition { Url = url, Method = parts.Length > 1 ? parts[0].ToUpperInvariant() : "GET", Name = address.Host };
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            if (line.IndexOf(':') is > 0 and var colon) definition.Headers.Add(DemoRequests.Item(line[..colon], line[(colon + 1)..].TrimStart()));
        }
        var body = reader.ReadToEnd();
        if (!string.IsNullOrEmpty(body)) definition.Body = new RequestBodyConfig { Mode = BodyMode.Raw, Raw = body, RawLanguage = RawBodyLanguage.Text };
        definition.QueryParams = PostDesk.Core.Variables.BulkEditParser.SyncQueryParamsFromUrl(url);
        return definition;
    }
}

public sealed record ImportFile(string Name, Func<Task<Stream>> OpenReadAsync);

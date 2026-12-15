using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Tools;
using PostDesk.Helpers;

namespace PostDesk.ViewModels;

public sealed partial class ToolboxNavItem(ToolboxViewModel owner, ToolboxKind kind, string labelKey, string fallbackLabel, string categoryKey) : ObservableObject
{
    [ObservableProperty] private bool _isActive;

    public ToolboxKind Kind { get; } = kind;
    public string LabelKey { get; } = labelKey;
    public string FallbackLabel { get; } = fallbackLabel;
    public string CategoryKey { get; } = categoryKey;
    public string Label => owner.Language.Text(LabelKey, FallbackLabel);

    internal void NotifyTranslated() => OnPropertyChanged(nameof(Label));

    [RelayCommand] private void Select() => owner.SelectTool(Kind);
}

public sealed partial class ToolboxViewModel : ObservableObject
{
    private readonly Func<string, Task> _copyText;
    private CancellationTokenSource? _copyCts;
    private byte[]? _lastRawOutputBytes;

    [ObservableProperty] private ToolboxKind _activeKind = ToolboxKind.Base64;
    [ObservableProperty] private string _inputText = string.Empty;
    [ObservableProperty] private string _outputText = string.Empty;
    [ObservableProperty] private string _statusInfo = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _isOutputCopied;
    [ObservableProperty] private bool _wordWrap;

    // 方向/模式切换（false = 编码/加密/转日期，true = 解码/解密/转时间戳）
    [ObservableProperty] private bool _isSecondaryMode;

    // 文本 / 文件输入（用于 Base64、Hash、HMAC）
    [ObservableProperty] private bool _useFileInput;
    [ObservableProperty] private string _inputFileName = string.Empty;
    private byte[]? _inputFileBytes;

    // Base64
    [ObservableProperty] private bool _base64UrlSafe;
    [ObservableProperty] private bool _base64NoPadding;
    [ObservableProperty] private string _charset = "UTF-8";

    // URL
    [ObservableProperty] private string _urlInputType = "Uri Component";

    // JWT / HMAC / AES 密钥与参数
    [ObservableProperty] private string _jwtAlgorithm = "HS256";
    [ObservableProperty] private string _secretKey = string.Empty;
    [ObservableProperty] private string _keyEncoding = "UTF-8";
    [ObservableProperty] private string _hmacKeyType = "Text";
    [ObservableProperty] private string _keyFileName = string.Empty;
    private byte[]? _keyFileBytes;

    // Unicode
    [ObservableProperty] private bool _unicodeEscapeAscii;

    // Hash / HMAC
    [ObservableProperty] private string _hashAlgorithm = "SHA-256";
    [ObservableProperty] private string _hmacAlgorithm = "HMAC-SHA256";
    [ObservableProperty] private string _inputEncoding = "UTF-8";
    [ObservableProperty] private string _outputFormat = "Hex Lower";

    // AES
    [ObservableProperty] private string _aesMode = "CBC";
    [ObservableProperty] private string _aesPadding = "PKCS7";
    [ObservableProperty] private int _aesKeyBits = 256;
    [ObservableProperty] private string _aesIv = string.Empty;
    [ObservableProperty] private string _aesIvEncoding = "UTF-8";
    [ObservableProperty] private string _aesCipherFormat = "Base64";

    // JSON / XML 视图操作（Beautify / Tree / Minify / Escape / Unescape）
    [ObservableProperty] private string _formatAction = "Beautify";
    [ObservableProperty] private string _jsonIndent = "2 Spaces";
    [ObservableProperty] private bool _jsonSortKeys;

    // Hex
    [ObservableProperty] private bool _hexUpperCase = true;
    [ObservableProperty] private bool _hexSpaceSeparated = true;

    // Timestamp
    [ObservableProperty] private bool _timestampMilliseconds;

    // UUID
    [ObservableProperty] private string _uuidVersion = "v4";
    [ObservableProperty] private string _uuidNamespace = "DNS";
    [ObservableProperty] private string _uuidCustomNamespace = string.Empty;
    [ObservableProperty] private string _uuidName = string.Empty;
    [ObservableProperty] private int _uuidCount = 5;
    [ObservableProperty] private string _uuidFormat = "Standard";
    [ObservableProperty] private bool _uuidUpperCase;

    // Regex
    [ObservableProperty] private string _regexPattern = string.Empty;
    [ObservableProperty] private bool _regexReplaceMode;
    [ObservableProperty] private string _regexReplacement = string.Empty;
    [ObservableProperty] private bool _regexCaseSensitive = true;
    [ObservableProperty] private bool _regexMultiline;
    [ObservableProperty] private bool _regexSingleline;

    public ToolboxViewModel(UiLocalization language, Func<string, Task> copyText)
    {
        Language = language;
        _copyText = copyText;
        Items =
        [
            new(this, ToolboxKind.Base64, "ToolBase64", "Base64", "ToolCatEncoding"),
            new(this, ToolboxKind.Url, "ToolUrl", "URL", "ToolCatEncoding"),
            new(this, ToolboxKind.Jwt, "ToolJwt", "JWT", "ToolCatEncoding"),
            new(this, ToolboxKind.JsonEscape, "ToolJsonEscape", "JSON Escape", "ToolCatEncoding"),
            new(this, ToolboxKind.Unicode, "ToolUnicode", "Unicode", "ToolCatEncoding"),
            new(this, ToolboxKind.Hash, "ToolHash", "Hash", "ToolCatCrypto"),
            new(this, ToolboxKind.Hmac, "ToolHmac", "HMAC", "ToolCatCrypto"),
            new(this, ToolboxKind.Aes, "ToolAes", "AES", "ToolCatCrypto"),
            new(this, ToolboxKind.JsonFormat, "ToolJson", "JSON", "ToolCatFormat"),
            new(this, ToolboxKind.XmlFormat, "ToolXml", "XML", "ToolCatFormat"),
            new(this, ToolboxKind.Hex, "ToolHex", "Hex", "ToolCatFormat"),
            new(this, ToolboxKind.Timestamp, "ToolTimestamp", "Timestamp", "ToolCatUtilities"),
            new(this, ToolboxKind.Uuid, "ToolUuid", "UUID", "ToolCatUtilities"),
            new(this, ToolboxKind.Regex, "ToolRegex", "Regex", "ToolCatUtilities")
        ];
        SelectTool(ToolboxKind.Base64);
    }

    public UiLocalization Language { get; }
    public ObservableCollection<ToolboxNavItem> Items { get; }
    public ObservableCollection<ToolboxTreeNode> TreeNodes { get; } = [];

    public event Action? CloseRequested;
    public Func<Task<(string Name, byte[] Bytes)?>>? FilePicker { get; set; }
    public Func<string, byte[], Task>? FileSaver { get; set; }

    public string[] CharsetOptions => ToolboxService.AllCharsets;
    public string[] UrlInputTypes => ToolboxService.UrlInputTypes;
    public string[] ByteEncodingOptions { get; } = ["UTF-8", "Hex", "Base64"];
    public string[] HmacKeyTypeOptions { get; } = ["Text", "Hex", "Base64", "File"];
    public string[] OutputFormatOptions { get; } = ["Hex Lower", "Hex Upper", "Base64"];
    public string[] HashAlgorithms => ToolboxService.AllHashAlgorithms;
    public string[] HmacAlgorithms => ToolboxService.AllHmacAlgorithms;
    public string[] JwtAlgorithms { get; } = ["HS256", "HS384", "HS512"];
    public string[] AesModes { get; } = ["CBC", "ECB", "CFB"];
    public string[] AesPaddings { get; } = ["PKCS7", "Zeros", "None"];
    public int[] AesKeyBitOptions { get; } = [128, 192, 256];
    public string[] AesCipherFormats { get; } = ["Base64", "Hex"];
    public string[] JsonIndentOptions { get; } = ["2 Spaces", "4 Spaces", "Tab"];
    public string[] UuidVersions => ToolboxService.AllUuidVersions;
    public string[] UuidNamespaces => ToolboxService.UuidNamespaces;
    public int[] UuidCountOptions { get; } = [1, 5, 10, 20];
    public string[] UuidFormatOptions { get; } = ["Standard", "No Hyphens", "Braces"];

    public string ActiveTitle => Items.FirstOrDefault(i => i.Kind == ActiveKind)?.Label ?? ActiveKind.ToString();
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatusInfo => !string.IsNullOrEmpty(StatusInfo) && !HasError;

    public bool ShowDualModeToggle => ActiveKind is ToolboxKind.Base64 or ToolboxKind.Url or ToolboxKind.Jwt
        or ToolboxKind.JsonEscape or ToolboxKind.Unicode or ToolboxKind.Aes
        or ToolboxKind.Hex or ToolboxKind.Timestamp;
    public bool ShowInputPane => ActiveKind != ToolboxKind.Uuid;
    public bool ShowSwapButton => (ShowDualModeToggle && ActiveKind != ToolboxKind.Timestamp && !IsFileInputActive)
        || (IsFormatTool && !ShowTreeView);
    public bool ShowSaveButton => IsFormatTool || (IsBase64 && IsSecondaryMode && _lastRawOutputBytes is { Length: > 0 }) || !string.IsNullOrEmpty(OutputText);

    public bool IsBase64 => ActiveKind == ToolboxKind.Base64;
    public bool IsUrl => ActiveKind == ToolboxKind.Url;
    public bool IsJwt => ActiveKind == ToolboxKind.Jwt;
    public bool IsUnicode => ActiveKind == ToolboxKind.Unicode;
    public bool IsHash => ActiveKind == ToolboxKind.Hash;
    public bool IsHmac => ActiveKind == ToolboxKind.Hmac;
    public bool IsHmacKeyFile => IsHmac && string.Equals(HmacKeyType, "File", StringComparison.OrdinalIgnoreCase);
    public bool IsAes => ActiveKind == ToolboxKind.Aes;
    public bool IsAesNeedsIv => IsAes && !string.Equals(AesMode, "ECB", StringComparison.OrdinalIgnoreCase);
    public bool IsJsonFormat => ActiveKind == ToolboxKind.JsonFormat;
    public bool IsXmlFormat => ActiveKind == ToolboxKind.XmlFormat;
    public bool IsFormatTool => IsJsonFormat || IsXmlFormat;
    public bool IsHex => ActiveKind == ToolboxKind.Hex;
    public bool IsTimestamp => ActiveKind == ToolboxKind.Timestamp;
    public bool IsUuid => ActiveKind == ToolboxKind.Uuid;
    public bool IsUuidV5 => IsUuid && string.Equals(UuidVersion, "v5", StringComparison.OrdinalIgnoreCase);
    public bool IsUuidV5CustomNs => IsUuidV5 && string.Equals(UuidNamespace, "Custom", StringComparison.OrdinalIgnoreCase);
    public bool IsUuidShowCount => IsUuid && !IsUuidV5;
    public bool IsRegex => ActiveKind == ToolboxKind.Regex;

    public bool SupportsFileInput => ActiveKind is ToolboxKind.Base64 or ToolboxKind.Hash or ToolboxKind.Hmac;
    public bool IsFileInputActive => SupportsFileInput && UseFileInput && !(IsBase64 && IsSecondaryMode);
    public bool ShowTextInputEditor => ShowInputPane && !IsFileInputActive;
    public bool ShowHashTextEncoding => IsHash && !UseFileInput;

    public bool ShowTreeView => IsFormatTool && string.Equals(FormatAction, "Tree", StringComparison.OrdinalIgnoreCase);
    public bool ShowCodeOutputViewer => !ShowTreeView && !WordWrap;
    public bool ShowWrappedOutputBox => !ShowTreeView && WordWrap;
    public bool ShowCodeInputEditor => ShowTextInputEditor && !WordWrap;
    public bool ShowWrappedInputBox => ShowTextInputEditor && WordWrap;

    public bool IsActionBeautify => string.Equals(FormatAction, "Beautify", StringComparison.OrdinalIgnoreCase);
    public bool IsActionTree => string.Equals(FormatAction, "Tree", StringComparison.OrdinalIgnoreCase);
    public bool IsActionMinify => string.Equals(FormatAction, "Minify", StringComparison.OrdinalIgnoreCase);
    public bool IsActionEscape => string.Equals(FormatAction, "Escape", StringComparison.OrdinalIgnoreCase);
    public bool IsActionUnescape => string.Equals(FormatAction, "Unescape", StringComparison.OrdinalIgnoreCase);

    public string InputSyntax => ActiveKind switch
    {
        ToolboxKind.JsonFormat or ToolboxKind.JsonEscape => "JSON",
        ToolboxKind.XmlFormat => "XML",
        ToolboxKind.Jwt => IsSecondaryMode ? "JSON" : "Text",
        _ => "Text"
    };

    public string OutputSyntax => ActiveKind switch
    {
        ToolboxKind.JsonFormat or ToolboxKind.JsonEscape => "JSON",
        ToolboxKind.XmlFormat => "XML",
        ToolboxKind.Jwt => IsSecondaryMode ? "Text" : "JSON",
        _ => "Text"
    };

    public string InputPaneTitle => IsRegex
        ? Language.Text("MatchContent", "Match Content")
        : Language.Text("Input", "Input");

    public string OutputPaneTitle => IsRegex
        ? Language.Text("MatchResult", "Match Result")
        : Language.Text("Output", "Output");

    public string InputFileDisplay => string.IsNullOrEmpty(InputFileName)
        ? Language.Text("NoFileSelected", "No file selected")
        : $"{InputFileName} ({FormatFileSize(_inputFileBytes?.Length ?? 0)})";

    public string KeyFileDisplay => string.IsNullOrEmpty(KeyFileName)
        ? Language.Text("NoFileSelected", "No file selected")
        : $"{KeyFileName} ({FormatFileSize(_keyFileBytes?.Length ?? 0)})";

    public string PrimaryModeLabel => ActiveKind switch
    {
        ToolboxKind.Aes => Language.Text("Encrypt", "Encrypt"),
        ToolboxKind.Jwt => Language.Text("Decode", "Decode"),
        ToolboxKind.Timestamp => Language.Text("ToDateTime", "To Date"),
        _ => Language.Text("Encode", "Encode")
    };

    public string SecondaryModeLabel => ActiveKind switch
    {
        ToolboxKind.Aes => Language.Text("Decrypt", "Decrypt"),
        ToolboxKind.Jwt => Language.Text("Encode", "Encode"),
        ToolboxKind.Timestamp => Language.Text("ToTimestamp", "To Unix"),
        _ => Language.Text("Decode", "Decode")
    };

    public void SelectTool(ToolboxKind kind)
    {
        ActiveKind = kind;
        IsSecondaryMode = false;
        ErrorMessage = string.Empty;
        if (!SupportsFileInput) UseFileInput = false;
        foreach (var item in Items)
            item.IsActive = item.Kind == kind;

        NotifyLayoutProperties();
        Execute();
    }

    internal void Translate()
    {
        foreach (var item in Items) item.NotifyTranslated();
        OnPropertyChanged(nameof(ActiveTitle));
        OnPropertyChanged(nameof(PrimaryModeLabel));
        OnPropertyChanged(nameof(SecondaryModeLabel));
        OnPropertyChanged(nameof(InputPaneTitle));
        OnPropertyChanged(nameof(OutputPaneTitle));
        OnPropertyChanged(nameof(InputFileDisplay));
        OnPropertyChanged(nameof(KeyFileDisplay));
    }

    private void NotifyLayoutProperties()
    {
        foreach (var p in new[]
        {
            nameof(ActiveTitle), nameof(ShowDualModeToggle), nameof(ShowInputPane), nameof(ShowSwapButton),
            nameof(ShowSaveButton), nameof(PrimaryModeLabel), nameof(SecondaryModeLabel),
            nameof(InputPaneTitle), nameof(OutputPaneTitle), nameof(InputSyntax), nameof(OutputSyntax),
            nameof(IsBase64), nameof(IsUrl), nameof(IsJwt), nameof(IsUnicode), nameof(IsHash),
            nameof(IsHmac), nameof(IsHmacKeyFile), nameof(IsAes), nameof(IsAesNeedsIv),
            nameof(IsJsonFormat), nameof(IsXmlFormat), nameof(IsFormatTool),
            nameof(IsHex), nameof(IsTimestamp), nameof(IsUuid), nameof(IsUuidV5), nameof(IsUuidV5CustomNs), nameof(IsUuidShowCount), nameof(IsRegex),
            nameof(SupportsFileInput), nameof(IsFileInputActive), nameof(ShowTextInputEditor),
            nameof(ShowHashTextEncoding), nameof(ShowTreeView), nameof(ShowCodeOutputViewer),
            nameof(ShowWrappedOutputBox), nameof(ShowCodeInputEditor), nameof(ShowWrappedInputBox),
            nameof(IsActionBeautify), nameof(IsActionTree), nameof(IsActionMinify),
            nameof(IsActionEscape), nameof(IsActionUnescape)
        }) OnPropertyChanged(p);
    }

    [RelayCommand] private void SetPrimaryMode() => IsSecondaryMode = false;
    [RelayCommand] private void SetSecondaryMode() => IsSecondaryMode = true;
    [RelayCommand] private void SetInputAsText() => UseFileInput = false;
    [RelayCommand] private void SetInputAsFile() => UseFileInput = true;
    [RelayCommand] private void SetFormatAction(string action) => FormatAction = action;
    [RelayCommand] private void SetRegexMatchMode() => RegexReplaceMode = false;
    [RelayCommand] private void SetRegexReplaceMode() => RegexReplaceMode = true;

    public void SetInputFile(string name, byte[] bytes)
    {
        _inputFileBytes = bytes;
        InputFileName = name;
        OnPropertyChanged(nameof(InputFileDisplay));
        Execute();
    }

    public void SetKeyFile(string name, byte[] bytes)
    {
        _keyFileBytes = bytes;
        KeyFileName = name;
        OnPropertyChanged(nameof(KeyFileDisplay));
        Execute();
    }

    [RelayCommand]
    private async Task PickInputFileAsync()
    {
        if (FilePicker is null) return;
        var picked = await FilePicker();
        if (picked is null) return;
        SetInputFile(picked.Value.Name, picked.Value.Bytes);
    }

    [RelayCommand]
    private async Task PickKeyFileAsync()
    {
        if (FilePicker is null) return;
        var picked = await FilePicker();
        if (picked is null) return;
        SetKeyFile(picked.Value.Name, picked.Value.Bytes);
    }

    [RelayCommand]
    private async Task SaveOutputAsync()
    {
        if (FileSaver is null) return;
        var ext = ActiveKind switch
        {
            ToolboxKind.JsonFormat or ToolboxKind.JsonEscape => ".json",
            ToolboxKind.XmlFormat => ".xml",
            ToolboxKind.Base64 when IsSecondaryMode && _lastRawOutputBytes is { Length: > 0 } => ".bin",
            _ => ".txt"
        };
        var defaultName = $"{ActiveKind.ToString().ToLowerInvariant()}-output{ext}";
        var data = IsBase64 && IsSecondaryMode && _lastRawOutputBytes is { Length: > 0 }
            ? _lastRawOutputBytes
            : Encoding.UTF8.GetBytes(OutputText ?? string.Empty);
        await FileSaver(defaultName, data);
    }

    [RelayCommand]
    private void SwapInputOutput()
    {
        if (string.IsNullOrEmpty(OutputText) || IsFileInputActive) return;
        InputText = OutputText;
        if (ShowDualModeToggle) IsSecondaryMode = !IsSecondaryMode;
    }

    [RelayCommand]
    private void ClearAll()
    {
        InputText = string.Empty;
        OutputText = string.Empty;
        ErrorMessage = string.Empty;
        StatusInfo = string.Empty;
        _lastRawOutputBytes = null;
        _inputFileBytes = null;
        InputFileName = string.Empty;
        TreeNodes.Clear();
        OnPropertyChanged(nameof(InputFileDisplay));
        OnPropertyChanged(nameof(ShowSaveButton));
        if (ActiveKind == ToolboxKind.Uuid) Execute();
    }

    [RelayCommand]
    private void FillNowTimestamp()
    {
        var now = DateTimeOffset.Now;
        InputText = IsSecondaryMode
            ? now.ToString("yyyy-MM-dd HH:mm:ss")
            : (TimestampMilliseconds ? now.ToUnixTimeMilliseconds().ToString() : now.ToUnixTimeSeconds().ToString());
    }

    [RelayCommand] private void RegenerateUuid() => Execute();

    [RelayCommand]
    private async Task CopyOutputAsync()
    {
        if (string.IsNullOrEmpty(OutputText)) return;
        await _copyText(OutputText);
        _copyCts?.Cancel();
        var cts = new CancellationTokenSource();
        _copyCts = cts;
        IsOutputCopied = true;
        try
        {
            await Task.Delay(1400, cts.Token);
            if (!cts.IsCancellationRequested) IsOutputCopied = false;
        }
        catch (TaskCanceledException) { }
    }

    [RelayCommand] private void Close() => CloseRequested?.Invoke();

    private void Execute()
    {
        _lastRawOutputBytes = null;
        TreeNodes.Clear();

        if (ShowTreeView)
        {
            try
            {
                if (IsJsonFormat)
                {
                    var nodes = ToolboxService.BuildJsonTree(InputText);
                    foreach (var n in nodes) TreeNodes.Add(n);
                    var pretty = ToolboxService.RunJsonFormat(InputText, "Beautify", JsonSortKeys, JsonIndent);
                    OutputText = pretty.Success ? pretty.Output : InputText;
                    StatusInfo = nodes.Count > 0 ? "JSON Tree" : string.Empty;
                    ErrorMessage = string.Empty;
                }
                else if (IsXmlFormat)
                {
                    var nodes = ToolboxService.BuildXmlTree(InputText);
                    foreach (var n in nodes) TreeNodes.Add(n);
                    var pretty = ToolboxService.RunXmlFormat(InputText, "Beautify");
                    OutputText = pretty.Success ? pretty.Output : InputText;
                    StatusInfo = nodes.Count > 0 ? "XML Tree" : string.Empty;
                    ErrorMessage = string.Empty;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                StatusInfo = string.Empty;
            }
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(HasStatusInfo));
            OnPropertyChanged(nameof(ShowSaveButton));
            return;
        }

        var fileBytes = IsFileInputActive ? _inputFileBytes : null;
        var result = ActiveKind switch
        {
            ToolboxKind.Base64 => ToolboxService.RunBase64(InputText, IsSecondaryMode, Base64UrlSafe, Base64NoPadding, Charset, fileBytes),
            ToolboxKind.Url => ToolboxService.RunUrl(InputText, IsSecondaryMode, UrlInputType),
            ToolboxKind.Jwt => ToolboxService.RunJwt(InputText, IsSecondaryMode, JwtAlgorithm, SecretKey),
            ToolboxKind.JsonEscape => ToolboxService.RunJsonEscape(InputText, IsSecondaryMode),
            ToolboxKind.Unicode => ToolboxService.RunUnicode(InputText, IsSecondaryMode, UnicodeEscapeAscii),
            ToolboxKind.Hash => ToolboxService.RunHash(InputText, HashAlgorithm, InputEncoding, OutputFormat, fileBytes),
            ToolboxKind.Hmac => ToolboxService.RunHmac(InputText, HmacAlgorithm, SecretKey, HmacKeyType, OutputFormat, fileBytes, IsHmacKeyFile ? _keyFileBytes : null),
            ToolboxKind.Aes => ToolboxService.RunAes(InputText, IsSecondaryMode, AesMode, AesPadding, AesKeyBits, SecretKey, KeyEncoding, AesIv, AesIvEncoding, AesCipherFormat),
            ToolboxKind.JsonFormat => ToolboxService.RunJsonFormat(InputText, FormatAction, JsonSortKeys, JsonIndent),
            ToolboxKind.XmlFormat => ToolboxService.RunXmlFormat(InputText, FormatAction),
            ToolboxKind.Hex => ToolboxService.RunHex(InputText, IsSecondaryMode, HexUpperCase, HexSpaceSeparated, Charset),
            ToolboxKind.Timestamp => ToolboxService.RunTimestamp(InputText, IsSecondaryMode, TimestampMilliseconds),
            ToolboxKind.Uuid => ToolboxService.RunUuid(UuidCount, UuidFormat, UuidUpperCase, UuidVersion, UuidNamespace, UuidCustomNamespace, UuidName),
            ToolboxKind.Regex => ToolboxService.RunRegex(RegexPattern, InputText, RegexReplaceMode, RegexReplacement, RegexCaseSensitive, RegexMultiline, RegexSingleline),
            _ => ToolboxResult.Ok(string.Empty)
        };

        if (result.Success)
        {
            OutputText = result.Output;
            _lastRawOutputBytes = result.RawOutputBytes;
            StatusInfo = result.Info ?? string.Empty;
            ErrorMessage = string.Empty;
        }
        else
        {
            ErrorMessage = result.Error ?? "Operation failed.";
            StatusInfo = string.Empty;
        }
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasStatusInfo));
        OnPropertyChanged(nameof(ShowSaveButton));
    }

    private static string FormatFileSize(int bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / (1024.0 * 1024.0):F2} MB"
    };

    partial void OnInputTextChanged(string value) => Execute();
    partial void OnIsSecondaryModeChanged(bool value) { NotifyLayoutProperties(); Execute(); }
    partial void OnUseFileInputChanged(bool value) { NotifyLayoutProperties(); Execute(); }
    partial void OnWordWrapChanged(bool value) => NotifyLayoutProperties();
    partial void OnBase64UrlSafeChanged(bool value) => Execute();
    partial void OnBase64NoPaddingChanged(bool value) => Execute();
    partial void OnCharsetChanged(string value) => Execute();
    partial void OnUrlInputTypeChanged(string value) => Execute();
    partial void OnJwtAlgorithmChanged(string value) => Execute();
    partial void OnSecretKeyChanged(string value) => Execute();
    partial void OnKeyEncodingChanged(string value) => Execute();
    partial void OnHmacKeyTypeChanged(string value) { OnPropertyChanged(nameof(IsHmacKeyFile)); Execute(); }
    partial void OnUnicodeEscapeAsciiChanged(bool value) => Execute();
    partial void OnHashAlgorithmChanged(string value) => Execute();
    partial void OnHmacAlgorithmChanged(string value) => Execute();
    partial void OnInputEncodingChanged(string value) => Execute();
    partial void OnOutputFormatChanged(string value) => Execute();
    partial void OnAesModeChanged(string value) { OnPropertyChanged(nameof(IsAesNeedsIv)); Execute(); }
    partial void OnAesPaddingChanged(string value) => Execute();
    partial void OnAesKeyBitsChanged(int value) => Execute();
    partial void OnAesIvChanged(string value) => Execute();
    partial void OnAesIvEncodingChanged(string value) => Execute();
    partial void OnAesCipherFormatChanged(string value) => Execute();
    partial void OnFormatActionChanged(string value) { NotifyLayoutProperties(); Execute(); }
    partial void OnJsonIndentChanged(string value) => Execute();
    partial void OnJsonSortKeysChanged(bool value) => Execute();
    partial void OnHexUpperCaseChanged(bool value) => Execute();
    partial void OnHexSpaceSeparatedChanged(bool value) => Execute();
    partial void OnTimestampMillisecondsChanged(bool value) => Execute();
    partial void OnUuidVersionChanged(string value)
    {
        OnPropertyChanged(nameof(IsUuidV5));
        OnPropertyChanged(nameof(IsUuidV5CustomNs));
        OnPropertyChanged(nameof(IsUuidShowCount));
        Execute();
    }
    partial void OnUuidNamespaceChanged(string value)
    {
        OnPropertyChanged(nameof(IsUuidV5CustomNs));
        Execute();
    }
    partial void OnUuidCustomNamespaceChanged(string value) => Execute();
    partial void OnUuidNameChanged(string value) => Execute();
    partial void OnUuidCountChanged(int value) => Execute();
    partial void OnUuidFormatChanged(string value) => Execute();
    partial void OnUuidUpperCaseChanged(bool value) => Execute();
    partial void OnRegexPatternChanged(string value) => Execute();
    partial void OnRegexReplaceModeChanged(bool value) => Execute();
    partial void OnRegexReplacementChanged(string value) => Execute();
    partial void OnRegexCaseSensitiveChanged(bool value) => Execute();
    partial void OnRegexMultilineChanged(bool value) => Execute();
    partial void OnRegexSinglelineChanged(bool value) => Execute();
}

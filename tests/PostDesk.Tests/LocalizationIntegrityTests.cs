using System.Text.RegularExpressions;
using Xunit;

namespace PostDesk.Tests;

/// <summary>
/// 静态守卫测试：校验所有 XAML 中引用的 DynamicResource Str_* 在中英文词典中均存在、无拼写偏差，且词典无重复键。
/// 防止 Avalonia DynamicResource 缺失时编译零告警却在界面渲染为空白。
/// </summary>
public sealed partial class LocalizationIntegrityTests
{
    [GeneratedRegex(@"x:Key=""(Str_[^""]+)""")]
    private static partial Regex StringKeyRegex();

    [GeneratedRegex(@"DynamicResource\s+(Str_[A-Za-z0-9_]+)")]
    private static partial Regex DynamicResourceUseRegex();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PostDesk.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Unable to locate PostDesk.sln");
    }

    [Fact]
    public void AllDynamicResourceStrings_ExistInBothDictionaries_WithoutDuplicates()
    {
        var root = FindRepoRoot();
        var uiDir = Path.Combine(root, "src", "PostDesk");
        var enPath = Path.Combine(uiDir, "Styles", "Strings.en.axaml");
        var zhPath = Path.Combine(uiDir, "Styles", "Strings.zh.axaml");

        var enKeys = ExtractKeys(enPath, out var enDuplicates);
        var zhKeys = ExtractKeys(zhPath, out var zhDuplicates);

        Assert.Empty(enDuplicates);
        Assert.Empty(zhDuplicates);
        Assert.Empty(enKeys.Except(zhKeys).OrderBy(x => x).ToList());
        Assert.Empty(zhKeys.Except(enKeys).OrderBy(x => x).ToList());

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(uiDir, "*.axaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;
            foreach (Match m in DynamicResourceUseRegex().Matches(File.ReadAllText(file)))
                used.Add(m.Groups[1].Value);
        }

        var missingEn = used.Except(enKeys).OrderBy(x => x).ToList();
        var missingZh = used.Except(zhKeys).OrderBy(x => x).ToList();
        Assert.True(missingEn.Count == 0, $"Missing in Strings.en.axaml: {string.Join(", ", missingEn)}");
        Assert.True(missingZh.Count == 0, $"Missing in Strings.zh.axaml: {string.Join(", ", missingZh)}");
    }

    private static HashSet<string> ExtractKeys(string path, out List<string> duplicates)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        duplicates = [];
        foreach (Match m in StringKeyRegex().Matches(File.ReadAllText(path)))
        {
            var key = m.Groups[1].Value;
            if (!set.Add(key))
                duplicates.Add(key);
        }
        return set;
    }
}

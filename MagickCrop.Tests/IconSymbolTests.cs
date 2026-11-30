using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;

namespace MagickCrop.Tests;

[TestClass]
public partial class IconSymbolTests
{
    // {ui:SymbolIcon X}, Symbol="X" (XAML attributes and AspectRatioItem strings) and SymbolRegular.X
    [GeneratedRegex("""(?:SymbolIcon\s+(?:Symbol\s*=\s*)?|\bSymbol\s*=\s*"|SymbolRegular\.)(?<name>[A-Za-z]+\d+)""")]
    private static partial Regex SymbolReference();

    /// <summary>
    /// WPF-UI 4.3.0 splits a code point above U+FFFF into two unrelated characters, so the app
    /// draws a letter from a fallback font instead of the icon. The name still compiles.
    /// </summary>
    [TestMethod]
    public void EveryReferencedSymbolCanBeDrawn()
    {
        string appRoot = Path.Combine(RepositoryRoot(), "MagickCrop");
        List<string> problems = [];
        int references = 0;

        foreach (string path in SourceFiles(appRoot))
        {
            string source = File.ReadAllText(path);
            foreach (Match match in SymbolReference().Matches(source))
            {
                references++;
                string name = match.Groups["name"].Value;
                Type symbols = IsFilled(source, match.Index) ? typeof(SymbolFilled) : typeof(SymbolRegular);
                string where = $"{Path.GetRelativePath(appRoot, path)}: {symbols.Name}.{name}";

                if (!Enum.TryParse(symbols, name, out object? value))
                    problems.Add($"{where} does not exist");
                else if (Convert.ToInt32(value) > char.MaxValue)
                    problems.Add($"{where} is U+{Convert.ToInt32(value):X}, above U+FFFF");
            }
        }

        Assert.IsTrue(references > 100, $"Only {references} symbol references found; the scan is broken.");
        Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(path => !Path.GetRelativePath(root, path)
                .Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"));

    // Looks for a Filled flag inside the element or markup extension that holds the reference.
    private static bool IsFilled(string source, int index)
    {
        int start = source.LastIndexOfAny(['<', '{'], index);
        int end = source.IndexOfAny(['>', '}'], index);
        if (start < 0 || end < 0)
            return false;

        string element = source[start..end];
        return element.Contains("Filled=\"True\"", StringComparison.Ordinal)
            || element.Contains("Filled=True", StringComparison.Ordinal);
    }

    private static string RepositoryRoot([CallerFilePath] string testFile = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(testFile))!;
}

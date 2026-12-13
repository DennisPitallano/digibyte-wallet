using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>
/// Spec 041 US3 (FR-008, FR-012, SC-004): the Help question on Bronze, Silver, Gold and Obsidian is found by the words people
/// search with, fills its amounts from the looks table, and links to the guide's section; and the other new text never calls
/// a look a "tier".
/// </summary>
public class HelpLooksTests
{
    private static readonly string LocalesDir = Path.Combine(FindRepoRoot(), "src", "DigiByte.Web", "wwwroot", "locales");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "src.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (src/src.sln).");
    }

    private static Dictionary<string, string> Load(string code) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(LocalesDir, code + ".json")))!;

    private static string Question(string code)
    {
        var strings = Load(code);
        return strings["help.digidollar.7.q"] + " " + strings["help.digidollar.7.a"];
    }

    [Theory]
    [InlineData("en", "tier")]
    [InlineData("en", "bronze")]
    [InlineData("en", "silver")]
    [InlineData("en", "gold")]
    [InlineData("en", "obsidian")]
    [InlineData("es", "nivel")]
    [InlineData("es", "bronce")]
    [InlineData("es", "plata")]
    [InlineData("es", "oro")]
    [InlineData("es", "obsidiana")]
    public void HelpSearch_FindsTheQuestion(string code, string word) =>
        Assert.Contains(word, Question(code), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void TheAnswer_FillsItsAmounts_AndLinksToTheGuideSection(string code)
    {
        var answer = Load(code)["help.digidollar.7.a"];
        Assert.Contains("{0}", answer);
        Assert.Contains("{1}", answer);
        Assert.Contains("{2}", answer);
        Assert.Contains("](/help/digidollar?ch=vault&step=looks)", answer);
    }

    /// <summary>FR-012: "tier" only once, in the Help question, where it names the word people search with.</summary>
    [Fact]
    public void NoOtherNewEnglishText_CallsALookATier()
    {
        var tier = new Regex(@"\btiers?\b", RegexOptions.IgnoreCase);
        var offenders = Load("en")
            .Where(kv => kv.Key.StartsWith("dd.look.", StringComparison.Ordinal)
                         || kv.Key.StartsWith("dd.guide.vault.looks.", StringComparison.Ordinal)
                         || kv.Key.StartsWith("dd.guide.numbers.tiers.notLooks", StringComparison.Ordinal)
                         || kv.Key == "help.digidollar.7.a")
            .Where(kv => tier.IsMatch(kv.Value))
            .Select(kv => kv.Key)
            .ToList();
        Assert.Empty(offenders);
    }
}

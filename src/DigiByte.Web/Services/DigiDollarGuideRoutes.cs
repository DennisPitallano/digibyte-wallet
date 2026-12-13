namespace DigiByte.Web.Services;

/// <summary>The DigiDollar guide's chapters, in page order (spec 040 FR-001).</summary>
public enum GuideChapter { Basics, Mint, Numbers, Vault, Redeem, Questions }

/// <summary>A parsed guide address: the chapter and step to open at, where Back goes, and the redeem variant.</summary>
public sealed record GuideLink(GuideChapter? Chapter, string? Step, string? ReturnPath, bool Emergency)
{
    public static readonly GuideLink Top = new(null, null, null, false);
}

/// <summary>
/// The guide's address, <c>/help/digidollar</c> (spec 040 contracts/guide-routes.md). Pure: parses the query and builds the links
/// in from the real screens. A return path is kept only when <see cref="UnlockGate.SafeReturnPath"/> accepts it.
/// </summary>
public static class DigiDollarGuideRoutes
{
    public const string Path = "/help/digidollar";

    private static readonly string[] MintSteps = ["amount", "lock", "review", "confirm", "sealing", "success"];
    private static readonly string[] RedeemSteps = ["ready", "review", "confirm", "opening", "done"];
    private static readonly string[] NumberSteps = ["formula", "tiers", "health", "unlock", "fees"];
    private static readonly string[] VaultSteps = ["looks"]; // spec 041: the Bronze to Obsidian section

    public static string Key(GuideChapter chapter) => chapter.ToString().ToLowerInvariant();

    public static string AnchorId(GuideChapter chapter) => "dd-guide-" + Key(chapter);

    /// <summary>The step ids a chapter accepts in <c>?step=</c> (none for chapters without a demonstration or calculator).</summary>
    public static IReadOnlyList<string> StepsOf(GuideChapter chapter) => chapter switch
    {
        GuideChapter.Mint => MintSteps,
        GuideChapter.Redeem => RedeemSteps,
        GuideChapter.Numbers => NumberSteps,
        GuideChapter.Vault => VaultSteps,
        _ => [],
    };

    /// <summary>Reads <c>ch</c>, <c>step</c>, <c>emergency</c> and <c>from</c> from a query string (with or without its "?").</summary>
    public static GuideLink Parse(string? query)
    {
        if (string.IsNullOrEmpty(query)) return GuideLink.Top;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var name = Decode(eq < 0 ? part : part[..eq]);
            var value = eq < 0 ? "" : Decode(part[(eq + 1)..]);
            values.TryAdd(name, value);
        }

        GuideChapter? chapter = null;
        if (values.TryGetValue("ch", out var ch))
            foreach (var c in Enum.GetValues<GuideChapter>())
                if (Key(c) == ch) chapter = c;

        string? step = null;
        if (chapter is { } chosen && values.TryGetValue("step", out var s) && StepsOf(chosen).Contains(s)) step = s;

        var from = values.TryGetValue("from", out var f) ? UnlockGate.SafeReturnPath(f) : null;
        var emergency = values.TryGetValue("emergency", out var e) && e == "1";
        return new GuideLink(chapter, step, from, emergency);
    }

    private static string Decode(string s)
    {
        try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
        catch (UriFormatException) { return ""; }
    }

    /// <summary>A guide address. An unsafe <paramref name="from"/> is left out (Back then goes to Help).</summary>
    public static string For(GuideChapter? chapter, string? step = null, string? from = null, bool emergency = false)
    {
        var parts = new List<string>();
        if (chapter is { } c)
        {
            parts.Add("ch=" + Key(c));
            if (step is not null && StepsOf(c).Contains(step)) parts.Add("step=" + step);
        }
        if (emergency) parts.Add("emergency=1");
        if (UnlockGate.SafeReturnPath(from) is { } back) parts.Add("from=" + Uri.EscapeDataString(back));
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    /// <summary>
    /// "How is this calculated?" on a Mint step: Amount → the formula, Lock → the lock-period table, Review → the mint
    /// demonstration paused on Review. Back returns to the same step (and to the trial for a trial mint).
    /// </summary>
    public static string ForMintStep(MintStep step, bool trial)
    {
        var key = step.ToString().ToLowerInvariant();
        var from = "/digidollar/mint?" + (trial ? "trial=1&" : "") + "step=" + key;
        return step switch
        {
            MintStep.Amount => For(GuideChapter.Numbers, "formula", from),
            MintStep.Lock => For(GuideChapter.Numbers, "tiers", from),
            _ => For(GuideChapter.Mint, "review", from),
        };
    }

    /// <summary>
    /// The guide's section on vault looks (Bronze to Obsidian), from the Mint note's sheet or a vault's info button
    /// (spec 041 FR-003, FR-006). Back returns to <paramref name="from"/> when it is safe.
    /// </summary>
    public static string ForVaultLooks(string? from) => For(GuideChapter.Vault, "looks", from);

    /// <summary>"How is this calculated?" on the Redeem review: the redeem demonstration paused on Review.</summary>
    public static string ForRedeemReview(bool emergency, string redeemPath) =>
        For(GuideChapter.Redeem, "review", redeemPath, emergency);
}

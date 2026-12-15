namespace DigiByte.Web.Services;

/// <summary>How a lock tile the DGB doesn't cover words its share (spec 043 FR-001).</summary>
public enum DdCoverShareKind
{
    /// <summary>No DGB available at all: "You have 0%".</summary>
    Zero,

    /// <summary>Some DGB, but under 1% of what the lock needs: "You have under 1%".</summary>
    UnderOne,

    /// <summary>"You have N%", N from 1 to 99.</summary>
    Percent,
}

/// <summary>
/// The DGB available as a share of what one lock needs (its DGB to lock plus the network fee), for a tile the DGB doesn't
/// cover. Rounded down and kept under 100%, so a short lock never reads as fully covered.
/// </summary>
public readonly record struct DdCoverShare(DdCoverShareKind Kind, int Percent = 0);

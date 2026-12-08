using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>The figures a redeem is built from: the node's, checked, or carried over from the prepared redeem.</summary>
internal sealed record RedeemFigures(int Health, bool Emergency, int ErrRatioBps, long RequiredBurnCents);

/// <summary>The DigiDollar chosen to burn: the inputs, any remainder under 100 ¢ burned with them, and the change.</summary>
internal sealed record DdPick(IReadOnlyList<DigiDollarUtxo> Inputs, long ExtraBurnCents, long ChangeCents);

/// <summary>
/// The pure parts of a redeem (spec 016 research R8): checking the node's <c>redeem-needs</c> answer against
/// <see cref="EmergencyBurnCalculator"/>, and choosing the DigiDollar to burn. The service does the reads, the build and the
/// signing.
/// </summary>
internal static class RedeemPlanner
{
    /// <summary>Broadcast rejects that mean the burn rose since it was computed (FR-028).</summary>
    public static readonly IReadOnlyList<string> RequirementRejects = ["redemption-err-active", "bad-collateral-release-partial-burn"];

    public static bool MeansRequirementChanged(string code) =>
        RequirementRejects.Any(r => code.Contains(r, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The figures from a <c>redeem-needs</c> answer, or why the vault can't be redeemed. The node's burn must equal the
    /// calculator's for the node's health, and its ratio must match the health band (FR-022a, US5-3).
    /// </summary>
    public static (RedeemFigures? Figures, MintRefusal? Refusal) Check(RedeemNeeds needs, long principalCents)
    {
        if (!needs.CanRedeem)
        {
            var reason = needs.Reason switch
            {
                "not_unlocked" => MintRefusalReason.NotUnlocked,
                "redeemed" => MintRefusalReason.Redeemed,
                "redeem_pending" => MintRefusalReason.RedeemPending,
                "err_unavailable" => MintRefusalReason.EmergencyRatioUnavailable,
                _ => MintRefusalReason.NotMined,
            };
            return (null, new MintRefusal(reason));
        }

        if (needs.Health is not int health || needs.RequiredBurnCents is not long burn)
            return (null, new MintRefusal(MintRefusalReason.EmergencyRatioUnavailable));
        var ratio = needs.ErrRatioBps ?? 10_000;
        if (needs.ErrActive && needs.ErrRatioBps is null)
            return (null, new MintRefusal(MintRefusalReason.EmergencyRatioUnavailable));
        if (needs.PrincipalCents != principalCents
            || burn != EmergencyBurnCalculator.Required(principalCents, health)
            || ratio != EmergencyBurnCalculator.RatioBps(health)
            || burn > EmergencyBurnCalculator.Cap(principalCents))
            return (null, new MintRefusal(MintRefusalReason.BurnMismatch));
        return (new RedeemFigures(health, needs.ErrActive || ratio < 10_000, ratio, burn), null);
    }

    /// <summary>
    /// DigiDollar outputs to burn <paramref name="requiredCents"/>, largest first. An exact single output wins; otherwise the
    /// change must be 0 or at least <paramref name="minOutputCents"/>, adding the smallest further output that gets it there.
    /// When none does, the remainder under the minimum is burned too (<see cref="DdPick.ExtraBurnCents"/>). Null when the
    /// outputs don't cover the burn (<paramref name="shortfallCents"/> says by how much).
    /// </summary>
    public static DdPick? SelectDd(IReadOnlyList<DigiDollarUtxo> spendable, long requiredCents, long minOutputCents, out long shortfallCents)
    {
        shortfallCents = 0;
        var total = spendable.Sum(u => u.AmountCents);
        if (requiredCents <= 0 || total < requiredCents)
        {
            shortfallCents = Math.Max(0, requiredCents - total);
            return null;
        }

        var ordered = spendable.OrderByDescending(u => u.AmountCents).ThenBy(u => u.Txid, StringComparer.Ordinal).ThenBy(u => u.Vout).ToList();
        if (ordered.FirstOrDefault(u => u.AmountCents == requiredCents) is { } exact)
            return new DdPick([exact], 0, 0);

        var picked = new List<DigiDollarUtxo>();
        long sum = 0;
        foreach (var u in ordered)
        {
            if (sum >= requiredCents) break;
            picked.Add(u);
            sum += u.AmountCents;
        }

        var change = sum - requiredCents;
        if (change == 0 || change >= minOutputCents) return new DdPick(picked, 0, change);

        // Change under the minimum: one more output can lift it to the minimum.
        var lift = ordered.Except(picked).Where(u => change + u.AmountCents >= minOutputCents)
            .OrderBy(u => u.AmountCents).FirstOrDefault();
        if (lift is not null) return new DdPick([.. picked, lift], 0, change + lift.AmountCents);

        return new DdPick(picked, change, 0);
    }
}

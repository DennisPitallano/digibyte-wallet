using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// Chooses the vault owner key for a mint (research R2, FR-012). Owner keys and receive addresses share the external
/// DigiDollar chain and its counter (<see cref="DigiDollarAccount.NextReceiveIndex"/>), so one gap scan finds both.
/// An index is "used" once a payment reached its address or a vault it owns was mined. At most
/// <see cref="Gap"/> (= <c>DigiDollarService.GapLimit</c>) unused indexes may follow the last used one.
/// </summary>
public static class OwnerKeyAllocator
{
    public const int Gap = DigiDollarService.GapLimit;

    /// <summary>The highest used index on this wallet's own path, or -1.</summary>
    public static int LastUsedIndex(DigiDollarState state, int coinType)
    {
        ArgumentNullException.ThrowIfNull(state);
        var last = state.Account.HighestUsedReceiveIndex;
        foreach (var a in state.MintAttempts)
            if (a.OwnerCoinType == coinType && a.State == MintAttemptState.Mined) last = Math.Max(last, a.OwnerIndex);
        foreach (var v in state.VaultCache?.Vaults ?? [])
            if (v.OwnerCoinType == coinType && v.MintHeight is not null) last = Math.Max(last, v.OwnerIndex);
        return last;
    }

    /// <summary>
    /// The next free external index, or null when it would leave <see cref="Gap"/> or more unused indexes past the last used
    /// one (<see cref="MintRefusalReason.OwnerKeyGap"/>). Skips indexes handed out as receive addresses or owner keys, used
    /// by an earlier attempt (expired or rejected ones too: an owner key is never reused), or owning a known vault.
    /// </summary>
    public static int? NextIndex(DigiDollarState state, int coinType)
    {
        ArgumentNullException.ThrowIfNull(state);
        var taken = state.Addresses.Where(a => a.CoinType is null && a.Chain == DigiDollarChain.Receive).Select(a => a.Index)
            .Concat(state.MintAttempts.Where(a => a.OwnerCoinType == coinType).Select(a => a.OwnerIndex))
            .Concat((state.VaultCache?.Vaults ?? []).Where(v => v.OwnerCoinType == coinType).Select(v => v.OwnerIndex))
            .ToHashSet();

        var index = Math.Max(0, state.Account.NextReceiveIndex);
        while (taken.Contains(index)) index++;

        var unusedBefore = index - LastUsedIndex(state, coinType) - 1;
        return unusedBefore >= Gap ? null : index;
    }
}

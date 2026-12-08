using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigiByte.Crypto.Hashing;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Storage;

/// <summary>
/// Persists everything DigiDollar-related for one wallet (account, addresses, cached history, pending sends)
/// as ONE encrypted blob (FR-008, research R11). Addresses, txids and amounts never touch storage in plaintext.
///
/// The wallet does not keep the PIN in memory after unlock, so the blob is encrypted under a "store secret"
/// derived from the unlocked seed (<see cref="DeriveStoreSecret"/>): readable only while the wallet is unlocked
/// with its PIN, and re-encryptable at any time during the session without asking for the PIN again.
///
/// The one exception is a plain boolean marker <c>dd.used.{walletId}</c> (set the first time DigiDollar is
/// opened) that lets the home screen show its neutral "DigiDollar is temporarily unavailable" line while the
/// view flag is off, without decrypting anything (FR-002). It reveals only that DigiDollar was opened once.
/// </summary>
public sealed class DigiDollarStore
{
    private const string StatePrefix = "dd.state.";
    private const string UsedPrefix = "dd.used.";
    private static readonly byte[] StoreKeyInfo = Encoding.UTF8.GetBytes("digibyte-wallet/digidollar/store/v1");

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    private readonly ISecureStorage _storage;
    private readonly ICryptoService _crypto;

    public DigiDollarStore(ISecureStorage storage, ICryptoService crypto)
    {
        _storage = storage;
        _crypto = crypto;
    }

    /// <summary>
    /// Derive the store secret from the unlocked seed with HKDF-SHA256. The seed itself is never stored or exposed.
    /// </summary>
    public static string DeriveStoreSecret(byte[] seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        if (seed.Length == 0) throw new ArgumentException("Seed must not be empty.", nameof(seed));
        return Convert.ToBase64String(Hkdf.DeriveSha256(seed, [], StoreKeyInfo, 32));
    }

    public async Task SaveAsync(DigiDollarState state, string storeSecret)
    {
        ArgumentNullException.ThrowIfNull(state);
        RequireSecret(storeSecret);

        var toSave = state;
        if (state.Cache is { RecentHistory.Count: > DigiDollarCache.MaxHistory } cache)
            toSave = state with { Cache = cache with { RecentHistory = cache.RecentHistory.Take(DigiDollarCache.MaxHistory).ToList() } };

        if (toSave.MintAttempts.Count > DigiDollarState.MaxMintAttempts)
            toSave = toSave with { MintAttempts = TrimAttempts(toSave.MintAttempts) };

        var plain = JsonSerializer.SerializeToUtf8Bytes(toSave, Json);
        var cipher = await _crypto.EncryptAsync(plain, storeSecret);
        await _storage.SetAsync(StatePrefix + state.Account.WalletId, Convert.ToBase64String(cipher));
    }

    /// <summary>Returns null when nothing is stored, the secret is wrong, or the blob is corrupt.</summary>
    public async Task<DigiDollarState?> LoadAsync(string walletId, string storeSecret)
    {
        RequireSecret(storeSecret);

        var key = StatePrefix + walletId;
        var raw = await _storage.GetAsync(key);
        if (string.IsNullOrEmpty(raw)) return null;
        // Unchanged since the last load: the same state, without decrypting and parsing it again. Every save of a change
        // writes new text, so a changed state never matches. The state is immutable (init-only, read-only lists): safe to share.
        if (_last is { } last && last.Key == key && last.Secret == storeSecret && string.Equals(last.Raw, raw, StringComparison.Ordinal))
            return last.State;

        byte[] cipher;
        try { cipher = Convert.FromBase64String(raw); }
        catch (FormatException) { return null; }

        byte[]? plain;
        try { plain = await _crypto.DecryptAsync(cipher, storeSecret); }
        catch { return null; }
        if (plain is null) return null;

        DigiDollarState? state;
        try { state = JsonSerializer.Deserialize<DigiDollarState>(plain, Json); }
        catch (JsonException) { return null; }
        if (state is not null) _last = (key, raw, storeSecret, state);
        return state;
    }

    /// <summary>
    /// The last state loaded and the stored text it came from (a page opening reads it several times in a row). Decrypted, so it
    /// is dropped when the wallet locks (<see cref="ForgetLoaded"/>) or its state is deleted.
    /// </summary>
    private (string Key, string Raw, string Secret, DigiDollarState State)? _last;

    /// <summary>Drop the decrypted state kept from the last load. Called when the app locks the wallet.</summary>
    public void ForgetLoaded() => _last = null;

    /// <summary>Keep at most <see cref="DigiDollarState.MaxMintAttempts"/>: drop the oldest expired first, then the oldest mined.
    /// A pending attempt is never dropped, since its coins stay reserved until it resolves.</summary>
    private static List<MintAttempt> TrimAttempts(IReadOnlyList<MintAttempt> attempts)
    {
        var excess = attempts.Count - DigiDollarState.MaxMintAttempts;
        var drop = attempts.Where(a => a.State == MintAttemptState.Expired).OrderBy(a => a.CreatedAt)
            .Concat(attempts.Where(a => a.State == MintAttemptState.Mined).OrderBy(a => a.CreatedAt))
            .Take(excess)
            .Select(a => a.Txid)
            .ToHashSet(StringComparer.Ordinal);
        return attempts.Where(a => !drop.Contains(a.Txid)).ToList();
    }

    /// <summary>
    /// The one lock every service that changes this store takes (the send service and the mint service), so neither overwrites
    /// the other's save. Taken for one load-change-save at a time and never nested.
    /// </summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public async Task DeleteAsync(string walletId)
    {
        _last = null;
        foreach (var key in StorageKeys(walletId)) await _storage.RemoveAsync(key);
    }

    /// <summary>
    /// Every key this store writes for a wallet: its encrypted state (addresses, mint attempts, vaults, watched Core keys) and
    /// its "opened" marker. Deleting the wallet removes them (WalletService.DeleteWalletAsync).
    /// </summary>
    public static IEnumerable<string> StorageKeys(string walletId) => [StatePrefix + walletId, UsedPrefix + walletId];

    public Task MarkUsedAsync(string walletId) => _storage.SetAsync(UsedPrefix + walletId, "1");

    public async Task<bool> HasUsedAsync(string walletId) =>
        await _storage.GetAsync(UsedPrefix + walletId) == "1";

    private static void RequireSecret(string storeSecret)
    {
        if (string.IsNullOrEmpty(storeSecret))
            throw new ArgumentException("A store secret is required.", nameof(storeSecret));
    }
}

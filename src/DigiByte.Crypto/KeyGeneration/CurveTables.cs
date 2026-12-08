using NBitcoin;

namespace DigiByte.Crypto.KeyGeneration;

/// <summary>
/// NBitcoin builds its secp256k1 tables the first time a key is made: about 1.4 seconds in .NET on WebAssembly, on the page's
/// only thread, once per page load. <see cref="Warm"/> builds them at a moment of the caller's choosing (the unlock does it
/// while the browser's worker checks the PIN, so the two overlap) instead of at the first key the wallet happens to need.
/// </summary>
public static class CurveTables
{
    private static int _warmed;

    /// <summary>Whether <see cref="Warm"/> has run in this process.</summary>
    public static bool IsWarm => Volatile.Read(ref _warmed) == 1;

    /// <summary>Builds the tables if they are not built yet. Cheap after the first call. Never throws.</summary>
    public static void Warm()
    {
        if (Interlocked.Exchange(ref _warmed, 1) == 1) return;
        try
        {
            // A fixed, valid private key (the scalar 1): making it and its public key is what builds the tables. It is never used.
            var one = new byte[32];
            one[31] = 1;
            _ = new Key(one).PubKey;
        }
        catch
        {
            // The first real key will build them instead.
        }
    }
}

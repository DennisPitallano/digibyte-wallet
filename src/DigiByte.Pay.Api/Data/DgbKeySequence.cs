namespace DigiByte.Pay.Api.Data;

/// <summary>
/// How far a DigiByte account key (xpub) had been used when a store let go of it: another key was set, or the store or its
/// account was deleted. A store that gets the same key later starts there, so an address an earlier shopper was given isn't
/// handed out again. Holds nothing about the merchant: the id can't be turned back into the key.
/// </summary>
public class DgbKeySequence
{
    /// <summary>SHA-256 hex of the network, public key and chain code (64 chars), whatever prefix the key was pasted with.</summary>
    public required string Id { get; init; }

    /// <summary>The next unused receive index. Only ever increases.</summary>
    public int NextIndex { get; set; }
}

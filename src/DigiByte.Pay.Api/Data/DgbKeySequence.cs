namespace DigiByte.Pay.Api.Data;

/// <summary>
/// How far a DigiByte account key (xpub) has been used. All stores with the key, whoever owns them, take their next address
/// here, so no two get the same one. The row stays when a store gets another key, or the store or its account is deleted,
/// and a store that gets the key later goes on there. Holds nothing about the merchant: the id can't be turned back into
/// the key.
/// </summary>
public class DgbKeySequence
{
    /// <summary>SHA-256 hex of the network, public key and chain code (64 chars), whatever prefix the key was pasted with.</summary>
    public required string Id { get; init; }

    /// <summary>The next unused receive index. Only ever increases.</summary>
    public int NextIndex { get; set; }
}

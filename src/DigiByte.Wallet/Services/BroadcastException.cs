using System.Net;
using System.Text.RegularExpressions;

namespace DigiByte.Wallet.Services;

/// <summary>What is certain about a transaction that no server confirmed taking.</summary>
public enum BroadcastFailure
{
    /// <summary>No server took it in: it was not sent.</summary>
    NotSent,

    /// <summary>The network refused it, with a reason: it was not sent.</summary>
    Rejected,

    /// <summary>
    /// At least one server may have it: an answer was lost and a lookup did not find it. It may still go through, so paying again
    /// could pay twice. Sending the same signed bytes again is safe: they are the same payment.
    /// </summary>
    Unknown,
}

/// <summary>A broadcast that did not succeed, saying whether that means "not sent" (<see cref="BroadcastFailure"/>).</summary>
public sealed class BroadcastException(BroadcastFailure failure, string? txId, string? reason, Exception? inner = null)
    : Exception(Describe(failure, txId, reason), inner)
{
    public BroadcastFailure Failure { get; } = failure;

    /// <summary>The transaction's id, worked out from its bytes; null when they could not be read.</summary>
    public string? TxId { get; } = txId;

    /// <summary>The network's reason, when a server gave one.</summary>
    public string? Reason { get; } = reason;

    private static string Describe(BroadcastFailure failure, string? txId, string? reason) => failure switch
    {
        BroadcastFailure.Rejected => $"The network refused the transaction: {reason}",
        BroadcastFailure.Unknown =>
            "No clear answer came back, so it isn't known yet whether the transaction was sent. Look it up before you try again."
            + (txId is null ? "" : $" Transaction ID: {txId}") + (reason is null ? "" : $" One server answered: {reason}"),
        _ => $"Broadcast failed on all backends. Last error: {reason}",
    };
}

/// <summary>A server's answer to a broadcast that was not a success, with its status and text kept for <see cref="BroadcastReply"/>.</summary>
public sealed class BroadcastReplyException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Reads what one server's failed broadcast proves.</summary>
public static partial class BroadcastReply
{
    public enum Meaning
    {
        /// <summary>The network has it already (mempool or chain), so it is sent.</summary>
        AlreadyKnown,

        /// <summary>A node checked it and refused it.</summary>
        Rejected,

        /// <summary>The server never handled it.</summary>
        NotSent,

        /// <summary>It may have been taken: a lost connection, a timeout or a server error.</summary>
        Unclear,
    }

    // Core's words for a transaction it already has: sendrawtransaction's -27 and the mempool's own reasons.
    private static readonly string[] AlreadyKnownWords =
    [
        "already-in-mempool", "already in mempool", "already in the mempool", "txn-already-known", "already known",
        "already in block chain", "already in blockchain", "already in utxo set", "txn-same-nonwitness-data-in-mempool",
    ];

    // Core's reject reasons, and the text explorers put in front of any answer from their node.
    private static readonly string[] RejectWords =
    [
        "bad-txns", "missing-inputs", "missing inputs", "missingorspent", "txn-mempool-conflict", "too-long-mempool-chain",
        "fee not met", "insufficient fee", "insufficient priority", "absurdly-high-fee", "max-fee-exceeded", "exceeds maximum",
        "dust", "non-final", "non-BIP68-final", "script-verify-flag", "scriptpubkey", "scriptsig", "tx-size", "multi-op-return",
        "datacarrier", "bad-witness", "TX decode failed", "replacement", "network rejected the transaction",
        "sendrawtransaction RPC error",
    ];

    public static Meaning Read(Exception ex)
    {
        var text = ex.Message ?? "";
        if (Has(text, AlreadyKnownWords) || Code(text) == -27) return Meaning.AlreadyKnown;
        if (Code(text) == -28) return Meaning.NotSent; // the node is still starting and takes nothing in
        if (Has(text, RejectWords) || Code(text) is -22 or -25 or -26) return Meaning.Rejected;

        return ex switch
        {
            BroadcastReplyException { Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                or HttpStatusCode.MethodNotAllowed or HttpStatusCode.Gone or HttpStatusCode.RequestEntityTooLarge
                or HttpStatusCode.RequestUriTooLong or HttpStatusCode.UnsupportedMediaType } => Meaning.NotSent,
            // Only where the platform can tell that no connection was ever made. A browser can't: it says the same for a
            // connection lost after the transaction went out, so there it stays unclear.
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError } => Meaning.NotSent,
            GatewayDeclinedException or NotSupportedException => Meaning.NotSent,
            _ => Meaning.Unclear,
        };
    }

    /// <summary>The reason inside a server's answer, without the wrapping: <c>{"code":-26,"message":"dust"}</c> gives <c>dust</c>.</summary>
    public static string ReasonOf(Exception ex)
    {
        var text = ex.Message ?? "";
        var match = MessageField().Match(text);
        var reason = match.Success ? match.Groups[1].Value : text;
        foreach (var prefix in (string[])["Broadcast failed: ", "Broadcast rejected: ", "sendrawtransaction RPC error: ", "The network rejected the transaction: "])
            if (reason.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) reason = reason[prefix.Length..];
        reason = reason.Trim();
        return reason.Length <= 160 ? reason : reason[..160] + "…";
    }

    private static bool Has(string text, string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static int? Code(string text) =>
        CodeField().Match(text) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var code) ? code : null;

    [GeneratedRegex("\"code\"\\s*:\\s*(-?\\d{1,5})\\b")]
    private static partial Regex CodeField();

    // Node API: {"error":"dust","code":-26}; explorers: {"code":-26,"message":"dust"}; Blockbook: {"error":"-26: dust"}.
    [GeneratedRegex("\"(?:message|error)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex MessageField();
}

using System.Text.RegularExpressions;

namespace DigiByte.NodeApi.Console;

/// <summary>Whether a route only reads, or changes the node, its wallet or anything else.</summary>
public enum RouteEffect
{
    Read,
    Change,
}

/// <summary>One route as the test console sees it.</summary>
public sealed record ConsoleRoute(string Method, string Template, RouteEffect Effect, string? ExampleBody = null)
{
    public string Key => ConsoleRouteCatalog.KeyOf(Method, Template);
}

/// <summary>
/// Read/Change classification of every NodeApi route, for the read-only test console (specs/038, research R4).
///
/// The HTTP method does not decide this: <c>GET /api/wallet/newaddress</c> changes the wallet, while several POST
/// routes only read. A route that is not listed here counts as <see cref="RouteEffect.Change"/> (fail closed), and
/// a test fails when a mapped route is missing, so new routes must be classified on purpose.
/// </summary>
public static partial class ConsoleRouteCatalog
{
    private const string SampleAddress = "dgb1q0000000000000000000000000000000000000";
    private const string SampleHex = "0200000001...";

    /// <summary>A sample x-only owner key: the BIP341 NUMS point, which no one holds a key for.</summary>
    private const string SampleOwnerKey = "50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0";

    public static readonly ConsoleRoute[] Routes =
    [
        // System
        new("GET", "/api/health", RouteEffect.Read),
        new("GET", "/api/status", RouteEffect.Read),
        new("GET", "/api/status/history", RouteEffect.Read),

        // Blockchain
        new("GET", "/api/blockchain/info", RouteEffect.Read),
        new("GET", "/api/blockchain/height", RouteEffect.Read),
        new("GET", "/api/blockchain/block/{hashOrHeight}", RouteEffect.Read),
        new("GET", "/api/blockchain/blockhash/{height}", RouteEffect.Read),
        new("GET", "/api/blockchain/chaintips", RouteEffect.Read),
        new("GET", "/api/blockchain/block/{hash}/header", RouteEffect.Read),
        new("GET", "/api/blockchain/block/{hash}/filter", RouteEffect.Read),
        new("POST", "/api/blockchain/block/invalidate", RouteEffect.Change),
        new("POST", "/api/blockchain/block/reconsider", RouteEffect.Change),

        // Address
        new("GET", "/api/address/{address}/balance", RouteEffect.Read),
        new("GET", "/api/address/{address}/utxos", RouteEffect.Read),
        new("GET", "/api/address/{address}/validate", RouteEffect.Read),
        new("POST", "/api/address/utxos", RouteEffect.Read, $"[\"{SampleAddress}\"]"),
        new("POST", "/api/address/balances", RouteEffect.Read, $"[\"{SampleAddress}\"]"),

        // Transaction
        new("GET", "/api/tx/{txid}", RouteEffect.Read),
        new("GET", "/api/tx/{txid}/raw", RouteEffect.Read),
        new("POST", "/api/tx/broadcast", RouteEffect.Change),
        new("POST", "/api/tx/decode", RouteEffect.Read, $"{{\"hex\":\"{SampleHex}\"}}"),
        new("POST", "/api/tx/create", RouteEffect.Change),
        new("POST", "/api/tx/fund", RouteEffect.Change),
        new("POST", "/api/tx/testmempool", RouteEffect.Read, $"{{\"hex\":\"{SampleHex}\"}}"),

        // Node wallet (operator only). Reads stay reads; anything that creates, signs, sends or changes is Change.
        new("GET", "/api/wallet/info", RouteEffect.Read),
        new("GET", "/api/wallet/balance", RouteEffect.Read),
        new("GET", "/api/wallet/balances", RouteEffect.Read),
        new("GET", "/api/wallet/newaddress", RouteEffect.Change),
        new("GET", "/api/wallet/addressinfo/{address}", RouteEffect.Read),
        new("GET", "/api/wallet/unspent", RouteEffect.Read),
        new("POST", "/api/wallet/send", RouteEffect.Change),
        new("GET", "/api/wallet/transactions", RouteEffect.Read),
        new("GET", "/api/wallet/sinceblock/{hash}", RouteEffect.Read),
        new("POST", "/api/wallet/sign", RouteEffect.Change),
        new("POST", "/api/wallet/create", RouteEffect.Change),
        new("POST", "/api/wallet/load", RouteEffect.Change),
        new("POST", "/api/wallet/unload", RouteEffect.Change),
        new("GET", "/api/wallet/list", RouteEffect.Read),
        new("POST", "/api/wallet/backup", RouteEffect.Change),
        new("POST", "/api/wallet/encrypt", RouteEffect.Change),
        new("POST", "/api/wallet/setlabel", RouteEffect.Change),

        // Network
        new("GET", "/api/network/info", RouteEffect.Read),
        new("GET", "/api/network/peers", RouteEffect.Read),
        new("GET", "/api/network/connections", RouteEffect.Read),
        new("GET", "/api/network/mempool", RouteEffect.Read),
        new("GET", "/api/network/mempool/raw", RouteEffect.Read),
        new("GET", "/api/network/mempool/entry/{txid}", RouteEffect.Read),
        new("GET", "/api/network/fee/{blocks}", RouteEffect.Read),
        new("GET", "/api/network/totals", RouteEffect.Read),
        new("POST", "/api/network/ping", RouteEffect.Change),

        // Faucet
        new("POST", "/api/faucet/send", RouteEffect.Change),
        new("GET", "/api/faucet/balance", RouteEffect.Read),
        new("GET", "/api/faucet/status", RouteEffect.Read),

        // Mining
        new("GET", "/api/mining/info", RouteEffect.Read),
        new("GET", "/api/mining/difficulty", RouteEffect.Read),
        new("POST", "/api/mining/generate/{count}", RouteEffect.Change),
        new("GET", "/api/mining/hashrate", RouteEffect.Read),

        // Keys (operator only): dumping a key reads a secret, so it's treated as Change and never sent from a browser.
        new("GET", "/api/keys/dump/{address}", RouteEffect.Change),
        new("POST", "/api/keys/import/privkey", RouteEffect.Change),
        new("POST", "/api/keys/import/pubkey", RouteEffect.Change),
        new("POST", "/api/keys/import/address", RouteEffect.Change),
        new("POST", "/api/keys/import/multi", RouteEffect.Change),
        new("POST", "/api/keys/multisig", RouteEffect.Change),
        new("POST", "/api/keys/refill", RouteEffect.Change),

        // PSBT (operator only): processing signs with the node wallet.
        new("POST", "/api/psbt/create", RouteEffect.Change),
        new("POST", "/api/psbt/process", RouteEffect.Change),
        new("POST", "/api/psbt/combine", RouteEffect.Change),
        new("POST", "/api/psbt/finalize", RouteEffect.Change),

        // Descriptors (operator only)
        new("POST", "/api/descriptor/info", RouteEffect.Read, "{\"descriptor\":\"addr(" + SampleAddress + ")\"}"),
        new("POST", "/api/descriptor/derive", RouteEffect.Read, "{\"descriptor\":\"addr(" + SampleAddress + ")\"}"),
        new("POST", "/api/descriptor/scan", RouteEffect.Change),

        // Utility
        new("GET", "/api/util/version", RouteEffect.Read),
        new("POST", "/api/util/verify", RouteEffect.Read,
            "{\"address\":\"" + SampleAddress + "\",\"signature\":\"\",\"message\":\"\"}"),
        new("POST", "/api/util/stop", RouteEffect.Change),
        new("GET", "/api/util/uptime", RouteEffect.Read),
        new("POST", "/api/util/rescan", RouteEffect.Change),
        new("GET", "/api/util/txout/{txid}/{n}", RouteEffect.Read),
        new("GET", "/api/util/txoutset", RouteEffect.Read),
        new("POST", "/api/util/utxo/lock", RouteEffect.Change),
        new("POST", "/api/util/utxo/unlock", RouteEffect.Change),

        // Usage counters: recording an event writes a count.
        new("POST", "/api/metrics/event/{name}", RouteEffect.Change),
        new("GET", "/api/metrics/summary", RouteEffect.Read),

        // DigiDollar
        new("GET", "/api/digidollar/deployment", RouteEffect.Read),
        new("GET", "/api/digidollar/stats", RouteEffect.Read),
        new("GET", "/api/digidollar/oracle/price", RouteEffect.Read),
        new("GET", "/api/digidollar/protection", RouteEffect.Read),
        new("GET", "/api/digidollar/health", RouteEffect.Read),
        new("POST", "/api/digidollar/addresses/utxos", RouteEffect.Read, "{\"addresses\":[\"" + SampleAddress + "\"]}"),
        new("POST", "/api/digidollar/addresses/history", RouteEffect.Read, "{\"addresses\":[\"" + SampleAddress + "\"],\"count\":20}"),
        new("GET", "/api/digidollar/tx/{txid}/status", RouteEffect.Read),
        new("GET", "/api/digidollar/vaults", RouteEffect.Read),
        new("GET", "/api/digidollar/vaults/summary", RouteEffect.Read),
        new("GET", "/api/digidollar/vaults/{mintTxid}/{collateralVout}/neighbours", RouteEffect.Read),
        new("GET", "/api/digidollar/vaults/{mintTxid}/{collateralVout}", RouteEffect.Read),
        new("POST", "/api/digidollar/vaults/by-owner", RouteEffect.Read, "{\"ownerKeys\":[\"" + SampleOwnerKey + "\"]}"),
        new("GET", "/api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs", RouteEffect.Read),
        new("POST", "/api/digidollar/address/new", RouteEffect.Change),
        new("POST", "/api/digidollar/address/validate", RouteEffect.Read, "{\"address\":\"" + SampleAddress + "\"}"),
        new("GET", "/api/digidollar/addresses", RouteEffect.Read),
        new("GET", "/api/digidollar/balance", RouteEffect.Read),
        new("GET", "/api/digidollar/balance/{address}", RouteEffect.Read),
        new("GET", "/api/digidollar/unspent", RouteEffect.Read),
        new("GET", "/api/digidollar/transactions", RouteEffect.Read),
        new("POST", "/api/digidollar/send", RouteEffect.Change),
        new("POST", "/api/digidollar/send-many", RouteEffect.Change),
        new("POST", "/api/digidollar/mint", RouteEffect.Change),
        new("POST", "/api/digidollar/redeem", RouteEffect.Change),
        new("GET", "/api/digidollar/collateral/estimate", RouteEffect.Read),
        new("GET", "/api/digidollar/positions", RouteEffect.Read),
        new("GET", "/api/digidollar/positions/{positionId}/redemption", RouteEffect.Read),
    ];

    private static readonly Dictionary<string, ConsoleRoute> ByKey =
        Routes.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A stable key for a method and route template: upper-case method, leading slash, route constraints and
    /// defaults removed (<c>{height:int}</c> → <c>{height}</c>), no trailing slash, lower case.
    /// </summary>
    public static string KeyOf(string method, string template)
    {
        var path = ConstraintPattern().Replace(template.Trim(), "{$1}").TrimEnd('/');
        if (!path.StartsWith('/')) path = "/" + path;
        return $"{method.ToUpperInvariant()} {path.ToLowerInvariant()}";
    }

    /// <summary>The catalogue entry for a method and template, or null when the route isn't classified.</summary>
    public static ConsoleRoute? Find(string method, string template) =>
        ByKey.GetValueOrDefault(KeyOf(method, template));

    /// <summary>The effect of a route; anything not classified counts as <see cref="RouteEffect.Change"/>.</summary>
    public static RouteEffect EffectOf(string? method, string? template) =>
        method is null || template is null ? RouteEffect.Change : Find(method, template)?.Effect ?? RouteEffect.Change;

    [GeneratedRegex(@"\{\*{0,2}([A-Za-z0-9_]+)[^}]*\}")]
    private static partial Regex ConstraintPattern();
}

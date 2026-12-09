using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services;

/// <summary><see cref="IDigiDollarNodeApi"/> over HTTP. Isolated from the DGB services so a DD failure never affects DGB (Principle V).</summary>
public sealed class DigiDollarNodeApiClient : IDigiDollarNodeApi
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public DigiDollarNodeApiClient(HttpClient http, string baseUrl)
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
    }

    private string Url(string path) => $"{_baseUrl}{path}";

    // ------------------------------------------------------------------ health

    public async Task<NetworkHealth> GetHealthAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(Url("/api/digidollar/health"), ct);
            if (!resp.IsSuccessStatusCode) return Unavailable;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Unavailable;
            if (!(root.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True)) return Unavailable;

            long? price = null;
            int? oracleHeight = null;
            if (root.TryGetProperty("oracle", out var oracle) && oracle.ValueKind == JsonValueKind.Object)
            {
                price = ReadLong(oracle, "priceMicroUsd");
                oracleHeight = (int?)ReadLong(oracle, "height");
            }

            var err = false;
            var freeze = false;
            if (root.TryGetProperty("protection", out var protection) && protection.ValueKind == JsonValueKind.Object)
            {
                err = ReadBool(protection, "errActive");
                freeze = ReadBool(protection, "volatilityFreeze");
            }

            return new NetworkHealth
            {
                Available = true,
                DeploymentActive = !root.TryGetProperty("deploymentActive", out var dep) || dep.ValueKind != JsonValueKind.False,
                NodeHeight = (int)(ReadLong(root, "nodeHeight") ?? 0),
                NetworkHeight = (int?)ReadLong(root, "networkHeight"),
                OraclePriceMicroUsd = price,
                OracleHeight = oracleHeight,
                ErrActive = err,
                VolatilityFreeze = freeze,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return Unavailable;
        }
    }

    private static NetworkHealth Unavailable => new() { Available = false };

    // ------------------------------------------------------------------ utxos

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>> GetUtxosAsync(
        IReadOnlyCollection<string> addresses, int minConf, CancellationToken ct)
    {
        if (addresses.Count == 0) return new Dictionary<string, IReadOnlyList<DigiDollarUtxo>>();

        using var doc = await PostAsync("/api/digidollar/addresses/utxos", new { addresses, minConf }, ct);
        var result = new Dictionary<string, IReadOnlyList<DigiDollarUtxo>>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var list = new List<DigiDollarUtxo>();
            foreach (var u in prop.Value.EnumerateArray())
            {
                list.Add(new DigiDollarUtxo(
                    u.GetProperty("txid").GetString()!,
                    u.GetProperty("vout").GetInt32(),
                    prop.Name,
                    u.GetProperty("amountCents").GetInt64(),
                    u.GetProperty("scriptPubKey").GetString()!,
                    u.GetProperty("valueSats").GetInt64(),
                    u.GetProperty("confirmations").GetInt32(),
                    ReadBool(u, "spentByMempool")));
            }
            result[prop.Name] = list;
        }
        return result;
    }

    // ------------------------------------------------------------------ history

    public async Task<DdHistoryResult> GetHistoryAsync(
        IReadOnlyCollection<string> addresses, int count, string? before, CancellationToken ct)
    {
        using var doc = await PostAsync("/api/digidollar/addresses/history", new { addresses, count, before }, ct);
        var root = doc.RootElement;

        var items = new List<DdHistoryEntry>();
        foreach (var i in root.GetProperty("items").EnumerateArray())
        {
            items.Add(new DdHistoryEntry(
                i.GetProperty("txid").GetString()!,
                (int?)ReadLong(i, "blockHeight"),
                i.TryGetProperty("blockTime", out var bt) && bt.ValueKind == JsonValueKind.String
                    ? DateTimeOffset.Parse(bt.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : null,
                (int)(ReadLong(i, "confirmations") ?? 0),
                ReadLong(i, "feeSats"),
                ReadAmounts(i, "ddInputs"),
                ReadAmounts(i, "ddOutputs")));
        }
        var next = root.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return new DdHistoryResult(items, next);
    }

    private static List<DdAmountAt> ReadAmounts(JsonElement item, string name) =>
        item.GetProperty(name).EnumerateArray()
            .Select(a => new DdAmountAt(a.GetProperty("address").GetString()!, a.GetProperty("amountCents").GetInt64()))
            .ToList();

    // ------------------------------------------------------------------ tx status

    public async Task<DdTxStatusResult> GetTxStatusAsync(string txid, CancellationToken ct)
    {
        using var doc = await GetAsync($"/api/digidollar/tx/{Uri.EscapeDataString(txid)}/status", ct);
        var status = doc.RootElement.TryGetProperty("status", out var s) ? s.GetString() : null;
        var state = status switch
        {
            "mempool" => DdTxState.Mempool,
            "confirmed" => DdTxState.Confirmed,
            _ => DdTxState.Unknown,
        };
        return new DdTxStatusResult(state, (int)(ReadLong(doc.RootElement, "confirmations") ?? 0));
    }

    // ------------------------------------------------------------------ broadcast

    public async Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct)
    {
        using var doc = await PostAsync("/api/tx/broadcast", new { hex = rawTxHex }, ct);
        return doc.RootElement.GetProperty("txid").GetString()
               ?? throw new DdBackendUnavailableException("Broadcast returned no txid.");
    }

    // ------------------------------------------------------------------ mint and redeem reads (spec 016, contracts/node-api-client.md)

    /// <summary>The most owner keys one by-owner call carries (the server refuses more with 413).</summary>
    public const int MaxOwnerKeysPerRequest = 200;

    public async Task<DdRead<CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct)
    {
        var read = await ReadAsync(() => _http.GetAsync(Url(
            $"/api/digidollar/collateral/estimate?amountCents={amountCents.ToString(System.Globalization.CultureInfo.InvariantCulture)}&tier={tier.ToString(System.Globalization.CultureInfo.InvariantCulture)}"), ct), ct);
        if (read.Unavailable is not null) return DdRead<CollateralEstimate>.Down(read.Unavailable);
        if (read.Body is null) return DdRead<CollateralEstimate>.Fail("missing_field");
        return CollateralEstimateParser.TryParse(read.Body, out var estimate, out var failure)
            ? DdRead<CollateralEstimate>.Of(estimate!)
            : DdRead<CollateralEstimate>.Fail(failure!.Reason);
    }

    public async Task<DdRead<DigiDollarMint.DdOracleStatus>> GetOracleStatusAsync(CancellationToken ct)
    {
        var read = await ReadAsync(() => _http.GetAsync(Url("/api/digidollar/stats"), ct), ct);
        if (read.Unavailable is not null) return DdRead<DigiDollarMint.DdOracleStatus>.Down(read.Unavailable);
        return read.Body is { } body && DigiDollarMint.DdOracleStatus.Parse(body) is { } status
            ? DdRead<DigiDollarMint.DdOracleStatus>.Of(status)
            : DdRead<DigiDollarMint.DdOracleStatus>.Fail("missing_field");
    }

    public async Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct)
    {
        var merged = new Dictionary<string, IReadOnlyList<NodeVault>>(StringComparer.OrdinalIgnoreCase);
        var height = 0;
        for (var i = 0; i < ownerKeys.Count; i += MaxOwnerKeysPerRequest)
        {
            var batch = ownerKeys.Skip(i).Take(MaxOwnerKeysPerRequest).ToArray();
            // Owner keys travel only in the POST body, never in a URL (the HTTP client logs URLs, not bodies).
            var read = await ReadAsync(() => _http.PostAsJsonAsync(Url("/api/digidollar/vaults/by-owner"), new { ownerKeys = batch }, ct), ct);
            if (read.Unavailable is not null) return DdRead<VaultsByOwner>.Down(read.Unavailable);
            if (!TryParseVaults(read.Body, out var h, out var vaults)) return DdRead<VaultsByOwner>.Down(MintUnavailable.Unreachable);
            height = Math.Max(height, h);
            foreach (var (k, v) in vaults) merged[k] = v;
        }
        return DdRead<VaultsByOwner>.Of(new VaultsByOwner(height, merged));
    }

    public async Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct)
    {
        var read = await ReadAsync(() => _http.GetAsync(Url(
            $"/api/digidollar/vaults/{Uri.EscapeDataString(txid)}/{vout.ToString(System.Globalization.CultureInfo.InvariantCulture)}/redeem-needs"), ct), ct,
            notFoundCode: "vault_not_found");
        if (read.Unavailable is not null) return DdRead<RedeemNeeds>.Down(read.Unavailable);
        if (read.NotFound) return DdRead<RedeemNeeds>.Fail("vault_not_found");
        return TryParseNeeds(read.Body, out var needs)
            ? DdRead<RedeemNeeds>.Of(needs!)
            : DdRead<RedeemNeeds>.Down(MintUnavailable.Unreachable);
    }

    private readonly record struct RawRead(string? Body, MintUnavailable? Unavailable, bool NotFound = false);

    /// <summary>
    /// Run one read and map the failure table: <c>503</c> codes to their cause, any other 5xx, network failure, timeout or
    /// broken circuit to <see cref="MintUnavailable.Unreachable"/>, the named 404 to <see cref="RawRead.NotFound"/>, and any
    /// other 4xx (400, 413) to <see cref="DdApiException"/> because it is a client bug. Caller cancellation passes through.
    /// </summary>
    private static async Task<RawRead> ReadAsync(Func<Task<HttpResponseMessage>> send, CancellationToken ct, string? notFoundCode = null)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await send();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // HttpRequestException, a timeout, or the resilience pipeline's broken-circuit / timeout-rejected exceptions.
            return new RawRead(null, MintUnavailable.Unreachable);
        }

        using (resp)
        {
            string text;
            try { text = await resp.Content.ReadAsStringAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { return new RawRead(null, MintUnavailable.Unreachable); }

            var status = (int)resp.StatusCode;
            if (resp.IsSuccessStatusCode) return new RawRead(text, null);

            var (code, detail) = ReadError(text);
            if (status == 503)
            {
                return code switch
                {
                    "indexer_behind" => new RawRead(null, MintUnavailable.IndexBehind(LagOf(detail))),
                    "node_not_synced" => new RawRead(null, MintUnavailable.NodeSyncing),
                    "digidollar_disabled" or "digidollar_not_enabled" => new RawRead(null, MintUnavailable.DigiDollarDisabled),
                    // The node answered, so it is not unreachable: no signed oracle price for the next block yet. The node API names
                    // it oracle_quote_pending; an older one passes Core's own message through ("Waiting for a valid signed oracle
                    // quote for the next block…"), still matched by its wording.
                    "oracle_quote_pending" => new RawRead(null, MintUnavailable.OracleWaiting),
                    { } c when c.Contains("oracle", StringComparison.OrdinalIgnoreCase) => new RawRead(null, MintUnavailable.OracleWaiting),
                    _ => new RawRead(null, MintUnavailable.Unreachable),
                };
            }
            if (status >= 500) return new RawRead(null, MintUnavailable.Unreachable);
            if (status == 404 && notFoundCode is not null && code == notFoundCode) return new RawRead(null, null, NotFound: true);
            throw new DdApiException(code ?? $"http_{status}", status, detail?.ToString());
        }
    }

    private static (string? Code, JsonElement? Detail) ReadError(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null);
            var code = doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            JsonElement? detail = doc.RootElement.TryGetProperty("detail", out var d) ? d.Clone() : null;
            return (code, detail);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static int? LagOf(JsonElement? detail) =>
        detail is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("lagBlocks", out var l)
        && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var lag) ? lag : null;

    private static bool TryParseVaults(string? body, out int height, out Dictionary<string, IReadOnlyList<NodeVault>> vaults)
    {
        height = 0;
        vaults = new Dictionary<string, IReadOnlyList<NodeVault>>(StringComparer.OrdinalIgnoreCase);
        if (body is null) return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!TryInt(root, "height", out height)) return false;
            if (!root.TryGetProperty("vaults", out var map) || map.ValueKind != JsonValueKind.Object) return false;
            foreach (var key in map.EnumerateObject())
            {
                if (key.Value.ValueKind != JsonValueKind.Array) return false;
                var list = new List<NodeVault>();
                foreach (var v in key.Value.EnumerateArray())
                {
                    if (v.ValueKind != JsonValueKind.Object
                        || !TryString(v, "mintTxid", out var txid) || !TryInt(v, "collateralVout", out var vout)
                        || !TryLongReq(v, "collateralSats", out var sats) || !TryLongReq(v, "principalCents", out var cents)
                        || !TryInt(v, "tier", out var tier) || !TryInt(v, "unlockHeight", out var unlock)
                        || !TryString(v, "state", out var state) || !TryInt(v, "blocksToUnlock", out var blocks))
                        return false;
                    if (state is not ("pending" or "open" or "unlockable" or "expired" or "redeemed")) return false;
                    list.Add(new NodeVault(txid, vout, sats, cents, tier, unlock, OptInt(v, "mintHeight"), state, blocks,
                        OptString(v, "redeemTxid"), OptInt(v, "redeemHeight"), OptString(v, "pendingRedeemTxid"),
                        OptTime(v, "mintTime"), OptPrice(v, "mintPriceMicroUsd"), OptTime(v, "redeemTime"), OptPrice(v, "redeemPriceMicroUsd")));
                }
                vaults[key.Name] = list;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseNeeds(string? body, out RedeemNeeds? needs)
    {
        needs = null;
        if (body is null) return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object
                || !TryInt(r, "height", out var height) || !TryString(r, "mintTxid", out var txid)
                || !TryInt(r, "collateralVout", out var vout) || !TryLongReq(r, "principalCents", out var cents)
                || !TryInt(r, "unlockHeight", out var unlock) || !TryInt(r, "blocksToUnlock", out var blocks)
                || !TryBool(r, "canRedeem", out var canRedeem) || !TryBool(r, "errActive", out var errActive))
                return false;
            var reason = OptString(r, "reason");
            var health = OptInt(r, "health");
            var burn = ReadLong(r, "requiredBurnCents");
            // A redeemable vault must say what it needs; a default is never guessed.
            if (canRedeem && (health is null || burn is null)) return false;
            if (!canRedeem && reason is null) return false;
            needs = new RedeemNeeds(height, txid, vout, cents, unlock, blocks, canRedeem, reason, health, errActive,
                OptInt(r, "errRatioBps"), burn, ReadLong(r, "requiredBurnPer10000"));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryInt(JsonElement o, string name, out int value)
    {
        value = 0;
        return o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value);
    }

    private static bool TryLongReq(JsonElement o, string name, out long value)
    {
        value = 0;
        return o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out value);
    }

    private static bool TryString(JsonElement o, string name, out string value)
    {
        value = "";
        if (!o.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String) return false;
        value = p.GetString()!;
        return value.Length > 0;
    }

    private static bool TryBool(JsonElement o, string name, out bool value)
    {
        value = false;
        if (!o.TryGetProperty(name, out var p) || p.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = p.GetBoolean();
        return true;
    }

    private static int? OptInt(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v) ? v : null;

    private static string? OptString(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static DateTimeOffset? OptTime(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTimeOffset(out var t) ? t : null;

    // A price is a positive whole number of micro-USD; anything else reads as unknown.
    private static long? OptPrice(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) && v > 0 ? v : null;

    // ------------------------------------------------------------------ plumbing

    private Task<JsonDocument> GetAsync(string path, CancellationToken ct) =>
        SendAsync(() => _http.GetAsync(Url(path), ct), ct);

    private Task<JsonDocument> PostAsync<T>(string path, T body, CancellationToken ct) =>
        SendAsync(() => _http.PostAsJsonAsync(Url(path), body, ct), ct);

    /// <summary>
    /// Run a request and return the parsed 200 body. 5xx, network failures, timeouts and unusable bodies become
    /// <see cref="DdBackendUnavailableException"/>; 4xx become <see cref="DdApiException"/>. Caller cancellation passes through.
    /// </summary>
    private static async Task<JsonDocument> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await send();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DdBackendUnavailableException("DigiDollar backend is unreachable.", ex);
        }

        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);

            if ((int)resp.StatusCode >= 500)
                throw new DdBackendUnavailableException($"DigiDollar backend returned {(int)resp.StatusCode}.");

            if (!resp.IsSuccessStatusCode)
            {
                string code = $"http_{(int)resp.StatusCode}";
                string? detail = null;
                try
                {
                    using var err = JsonDocument.Parse(text);
                    if (err.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        if (err.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                            code = e.GetString()!;
                        if (err.RootElement.TryGetProperty("detail", out var d)) detail = d.ToString();
                    }
                }
                catch (JsonException) { /* keep the generic code */ }
                throw new DdApiException(code, (int)resp.StatusCode, detail);
            }

            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException ex)
            {
                throw new DdBackendUnavailableException("DigiDollar backend returned an unreadable response.", ex);
            }
        }
    }

    private static long? ReadLong(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;

    private static bool ReadBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigiByte.Wallet.Services;

/// <summary>
/// IBlockchainService implementation using the Blockbook REST API.
/// Blockbook returns scriptPubKey in UTXO responses, enabling correct tx signing.
/// Compatible with: digibyteblockexplorer.com, any Blockbook instance.
/// </summary>
public class BlockbookApiService : IBlockchainService
{
    private readonly HttpClient _http;
    private string _baseUrl;
    private readonly string? _priceApiBaseUrl;

    public string Name { get; }

    public BlockbookApiService(HttpClient http, string baseUrl, string name = "blockbook", string? priceApiBaseUrl = null)
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
        Name = name;
        _priceApiBaseUrl = priceApiBaseUrl?.TrimEnd('/');
    }

    public void SetBaseUrl(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
    }

    public async Task<long> GetBalanceAsync(string address)
    {
        var data = await _http.GetFromJsonAsync<BlockbookAddress>(
            $"{_baseUrl}/api/v2/address/{address}?details=basic");
        if (data == null) return 0;
        return long.TryParse(data.Balance, out var bal) ? bal : 0;
    }

    public async Task<long> GetBalanceAsync(IEnumerable<string> addresses)
    {
        var addressList = addresses.ToList();
        if (addressList.Count == 0) return 0;

        var semaphore = new SemaphoreSlim(10);
        var tasks = addressList.Select(async addr =>
        {
            await semaphore.WaitAsync();
            try { return await GetBalanceAsync(addr); }
            finally { semaphore.Release(); }
        });

        var results = await Task.WhenAll(tasks);
        return results.Sum();
    }

    public async Task<List<UtxoInfo>> GetUtxosAsync(string address)
    {
        var utxos = await _http.GetFromJsonAsync<List<BlockbookUtxo>>(
            $"{_baseUrl}/api/v2/utxo/{address}");
        return utxos?.Select(u => new UtxoInfo
        {
            TxId = u.TxId,
            OutputIndex = (uint)u.Vout,
            AmountSatoshis = long.TryParse(u.Value, out var v) ? v : 0,
            ScriptPubKey = u.ScriptPubKey ?? "",
            Confirmations = u.Confirmations,
        }).ToList() ?? [];
    }

    public async Task<List<UtxoInfo>> GetUtxosAsync(IEnumerable<string> addresses)
    {
        var addressList = addresses.ToList();
        if (addressList.Count == 0) return [];

        var semaphore = new SemaphoreSlim(10);
        var tasks = addressList.Select(async addr =>
        {
            await semaphore.WaitAsync();
            try { return await GetUtxosAsync(addr); }
            finally { semaphore.Release(); }
        });

        var results = await Task.WhenAll(tasks);
        return results.SelectMany(r => r).ToList();
    }

    public async Task<string> BroadcastTransactionAsync(byte[] rawTransaction)
    {
        var hex = Convert.ToHexString(rawTransaction).ToLower();
        using var response = await _http.GetAsync($"{_baseUrl}/api/v2/sendtx/{hex}");
        // Blockbook refuses with 400 and the node's reason in the body, so the body is read whatever the status is.
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new BroadcastReplyException($"Broadcast failed: {body}", response.StatusCode);

        if (JsonSerializer.Deserialize<BlockbookSendResult>(body)?.Result is { } txId)
            return txId;

        throw new BroadcastReplyException($"Broadcast failed: {body}", response.StatusCode);
    }

    public async Task<TransactionInfo?> GetTransactionAsync(string txId)
    {
        try
        {
            var tx = await _http.GetFromJsonAsync<BlockbookTx>($"{_baseUrl}/api/v2/tx/{txId}");
            if (tx == null) return null;

            return new TransactionInfo
            {
                TxId = tx.TxId,
                Confirmations = tx.Confirmations,
                Timestamp = tx.BlockTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(tx.BlockTime).UtcDateTime
                    : DateTime.UtcNow,
                FeeSatoshis = long.TryParse(tx.Fees, out var f) ? f : 0,
                Inputs = tx.Vin?.Select(v => new TxInput
                {
                    Address = v.Addresses?.FirstOrDefault() ?? "unknown",
                    AmountSatoshis = long.TryParse(v.Value, out var val) ? val : 0,
                }).ToList() ?? [],
                Outputs = tx.Vout?.Select(v => new TxOutput
                {
                    Address = v.Addresses?.FirstOrDefault() ?? "unknown",
                    AmountSatoshis = long.TryParse(v.Value, out var val) ? val : 0,
                    Index = (uint)v.N,
                    ScriptHex = v.Hex,
                }).ToList() ?? [],
            };
        }
        catch { return null; }
    }

    /// <summary>
    /// The address's history. Strict: a failed or unreadable reply throws instead of reading as no transactions, so an
    /// unreachable explorer is never shown as an empty wallet. An unused address (a reply with no transaction list) is empty.
    /// </summary>
    public async Task<List<TransactionInfo>> GetAddressTransactionsAsync(string address, int skip = 0, int take = 50)
    {
        var data = await _http.GetFromJsonAsync<BlockbookAddress>(
            $"{_baseUrl}/api/v2/address/{address}?details=txs&page=1&pageSize={take}")
            ?? throw new InvalidOperationException("The explorer's reply was empty.");
        if (data.Transactions == null) return [];

        return data.Transactions.Skip(skip).Select(ToInfo).ToList();
    }

    /// <summary>Blockbook's largest page size.</summary>
    private const int CompletePageSize = 1000;

    /// <summary>
    /// Every transaction of the address for the CSV export (spec 031, research R1): <c>page=N&amp;pageSize=1000</c> until
    /// <c>totalPages</c>. Strict: a failed or unreadable page throws, never a partial list.
    /// </summary>
    public async Task<List<TransactionInfo>> GetCompleteAddressHistoryAsync(string address, CancellationToken ct = default)
    {
        var all = new List<TransactionInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var page = 1; ; page++)
        {
            ct.ThrowIfCancellationRequested();
            var data = await _http.GetFromJsonAsync<BlockbookAddress>(
                $"{_baseUrl}/api/v2/address/{address}?details=txs&page={page}&pageSize={CompletePageSize}", ct)
                ?? throw new InvalidOperationException("The explorer's reply was empty.");
            foreach (var tx in data.Transactions ?? [])
                if (seen.Add(tx.TxId)) all.Add(ToInfo(tx));
            if (data.TotalPages is not { } totalPages || page >= totalPages || data.Transactions is not { Count: > 0 })
                return all;
            if (page >= 1_000)
                throw new InvalidOperationException("The explorer's history did not end.");
        }
    }

    private static TransactionInfo ToInfo(BlockbookTx tx) => new()
    {
        TxId = tx.TxId,
        Confirmations = tx.Confirmations,
        Timestamp = tx.BlockTime > 0
            ? DateTimeOffset.FromUnixTimeSeconds(tx.BlockTime).UtcDateTime
            : DateTime.UtcNow,
        FeeSatoshis = long.TryParse(tx.Fees, out var f) ? f : 0,
        Inputs = tx.Vin?.Select(v => new TxInput
        {
            Address = v.Addresses?.FirstOrDefault() ?? "unknown",
            AmountSatoshis = long.TryParse(v.Value, out var val) ? val : 0,
        }).ToList() ?? [],
        Outputs = tx.Vout?.Select(v => new TxOutput
        {
            Address = v.Addresses?.FirstOrDefault() ?? "unknown",
            AmountSatoshis = long.TryParse(v.Value, out var val) ? val : 0,
            Index = (uint)v.N,
            ScriptHex = v.Hex,
        }).ToList() ?? [],
    };

    public async Task<bool> HasAddressHistoryAsync(string address)
    {
        // No catch: a failure here must reach the caller instead of reading as an unused address.
        var counts = await _http.GetFromJsonAsync<BlockbookAddressCounts>($"{_baseUrl}/api/v2/address/{address}?details=basic");
        if (counts?.Txs is null)
            throw new InvalidOperationException("The explorer's reply had no transaction counts.");
        return counts.Txs + (counts.UnconfirmedTxs ?? 0) > 0;
    }

    public async Task<decimal> GetFeeRateAsync()
    {
        try
        {
            var data = await _http.GetFromJsonAsync<JsonElement>($"{_baseUrl}/api/v2/estimatefee/6");
            if (data.TryGetProperty("result", out var result))
                return result.GetDecimal();
        }
        catch { }
        return 0.00001m; // DGB default min fee
    }

    public async Task<decimal> GetDgbPriceAsync(string fiatCurrency = "USD")
    {
        try
        {
            var currency = fiatCurrency.ToLower();
            var url = _priceApiBaseUrl != null
                ? $"{_priceApiBaseUrl}/simple?currency={currency}"
                : $"https://api.coingecko.com/api/v3/simple/price?ids=digibyte&vs_currencies={currency}";
            var data = await _http.GetFromJsonAsync<JsonElement>(url);
            if (data.TryGetProperty("digibyte", out var dgb) &&
                dgb.TryGetProperty(currency, out var price))
                return price.GetDecimal();
        }
        catch { }
        return 0;
    }

    public async Task<int> GetBlockHeightAsync()
    {
        try
        {
            var data = await _http.GetFromJsonAsync<BlockbookStatus>($"{_baseUrl}/api/v2/api");
            return data?.Blockbook?.BestHeight ?? data?.Backend?.Blocks ?? 0;
        }
        catch { return 0; }
    }

    // ---- Blockbook API response DTOs ----

    private class BlockbookStatus
    {
        [JsonPropertyName("blockbook")]
        public BlockbookInfo? Blockbook { get; set; }

        [JsonPropertyName("backend")]
        public BackendInfo? Backend { get; set; }
    }

    private class BlockbookInfo
    {
        [JsonPropertyName("bestHeight")]
        public int BestHeight { get; set; }
    }

    private class BackendInfo
    {
        [JsonPropertyName("blocks")]
        public int Blocks { get; set; }
    }

    /// <summary>Nullable, so a reply without the counts can't read as zero transactions.</summary>
    private class BlockbookAddressCounts
    {
        [JsonPropertyName("txs")]
        public int? Txs { get; set; }

        [JsonPropertyName("unconfirmedTxs")]
        public int? UnconfirmedTxs { get; set; }
    }

    private class BlockbookAddress
    {
        [JsonPropertyName("balance")]
        public string Balance { get; set; } = "0";

        [JsonPropertyName("transactions")]
        public List<BlockbookTx>? Transactions { get; set; }

        [JsonPropertyName("page")]
        public int? Page { get; set; }

        [JsonPropertyName("totalPages")]
        public int? TotalPages { get; set; }
    }

    private class BlockbookUtxo
    {
        [JsonPropertyName("txid")]
        public string TxId { get; set; } = "";

        [JsonPropertyName("vout")]
        public int Vout { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; } = "0";

        [JsonPropertyName("confirmations")]
        public int Confirmations { get; set; }

        [JsonPropertyName("scriptPubKey")]
        public string? ScriptPubKey { get; set; }
    }

    private class BlockbookTx
    {
        [JsonPropertyName("txid")]
        public string TxId { get; set; } = "";

        [JsonPropertyName("confirmations")]
        public int Confirmations { get; set; }

        [JsonPropertyName("blockTime")]
        public long BlockTime { get; set; }

        [JsonPropertyName("fees")]
        public string Fees { get; set; } = "0";

        [JsonPropertyName("vin")]
        public List<BlockbookVin>? Vin { get; set; }

        [JsonPropertyName("vout")]
        public List<BlockbookVout>? Vout { get; set; }
    }

    private class BlockbookVin
    {
        [JsonPropertyName("addresses")]
        public List<string>? Addresses { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; } = "0";
    }

    private class BlockbookVout
    {
        [JsonPropertyName("n")]
        public int N { get; set; }

        [JsonPropertyName("addresses")]
        public List<string>? Addresses { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; } = "0";

        [JsonPropertyName("hex")]
        public string? Hex { get; set; }
    }

    private class BlockbookSendResult
    {
        [JsonPropertyName("result")]
        public string? Result { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }
}

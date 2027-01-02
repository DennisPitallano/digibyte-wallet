using System.Net.Http.Headers;
using System.Net.Http.Json;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.JSInterop;

namespace DigiByte.Pay.Web.Components.Shared;

/// <summary>
/// "Tell me when I'm paid": while a dashboard page is open and the merchant turned it on in this browser, asks for newly
/// paid payments every few seconds and announces them (js/paid-alerts.js). Off by default, and then it asks nothing. One per
/// visitor, so moving between dashboard pages never announces a payment twice.
/// </summary>
public sealed class PaidAlerts(IHttpClientFactory http, IJSRuntime js, ToastService toasts, ILogger<PaidAlerts> log) : IAsyncDisposable
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(12);

    private readonly SemaphoreSlim _once = new(1, 1);
    private IJSObjectReference? _module;
    private Timer? _timer;
    private HashSet<string>? _known;
    private int _pages;

    public bool On { get; private set; }
    /// <summary>The browser's answer about notifications: granted, denied, default or unsupported.</summary>
    public string Permission { get; private set; } = "default";
    public event Action? Changed;

    private sealed record Page(List<Payment>? Sessions);
    public sealed record Payment(string Id, long AmountSatoshis, long ReceivedSatoshis = 0, string? FiatCurrency = null, decimal? FiatAmount = null,
        string? Label = null, string Currency = "DGB", long? AmountCentsDd = null);

    /// <summary>A dashboard page is on screen. Call <see cref="Leave"/> when it goes.</summary>
    public async Task EnterAsync()
    {
        Interlocked.Increment(ref _pages);
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("listen");
            await SetAsync(await module.InvokeAsync<bool>("isOn"));
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException) { }
    }

    public void Leave() => Interlocked.Decrement(ref _pages);

    public async Task<IJSObjectReference> ModuleAsync() => _module ??= await js.InvokeAsync<IJSObjectReference>("import", "/js/paid-alerts.js");

    public async Task SetAsync(bool on)
    {
        On = on;
        Permission = await (await ModuleAsync()).InvokeAsync<string>("permission") ?? "default";
        if (!on) { _timer?.Dispose(); _timer = null; _known = null; }
        else if (_timer is null)
        {
            _timer = new Timer(_ => _ = CheckAsync(), null, Every, Every);
            await CheckAsync(); // what is paid already isn't news
        }
        Changed?.Invoke();
    }

    /// <summary>Asks once. The first answer only says where things stand.</summary>
    public async Task CheckAsync()
    {
        if (Volatile.Read(ref _pages) <= 0 || !await _once.WaitAsync(0)) return;
        try
        {
            var token = await js.InvokeAsync<string?>("localStorage.getItem", "digipay-token");
            if (string.IsNullOrEmpty(token)) return;
            using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/pay/sessions?status=paid,confirmed&take=50");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.CreateClient("PayApi").SendAsync(request);
            if (!response.IsSuccessStatusCode) return;
            var paid = (await response.Content.ReadFromJsonAsync<Page>())?.Sessions ?? [];
            if (!On) return;
            if (_known is null) { _known = paid.Select(p => p.Id).ToHashSet(); return; }
            var news = paid.Where(p => _known.Add(p.Id)).ToList();
            if (news.Count == 0) return;
            var text = Describe(news);
            if (await (await ModuleAsync()).InvokeAsync<bool>("announce", text, news.Count, news.Count == 1 ? $"/merchant/sessions/{Uri.EscapeDataString(news[0].Id)}" : "/merchant/sessions"))
                toasts.Success(text);
        }
        catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
        catch (Exception ex) { log.LogInformation(ex, "Paid alerts: the check failed; trying again shortly"); }
        finally { _once.Release(); }
    }

    public static string Describe(IReadOnlyList<Payment> news)
    {
        if (news.Count > 1) return $"{news.Count} payments received";
        var p = news[0];
        var amount = p.Currency == "DD" ? $"{((p.AmountCentsDd ?? 0) / 100m).ToString("#,0.00", System.Globalization.CultureInfo.InvariantCulture)} DD"
            : p.FiatAmount is { } fiat && !string.IsNullOrEmpty(p.FiatCurrency) ? Fiat.Format(fiat, p.FiatCurrency)
            : $"{((p.ReceivedSatoshis > 0 ? p.ReceivedSatoshis : p.AmountSatoshis) / 100_000_000m).ToString("#,0.########", System.Globalization.CultureInfo.InvariantCulture)} DGB";
        return $"{amount} received{(string.IsNullOrWhiteSpace(p.Label) ? "" : $" · {p.Label}")}";
    }

    public async ValueTask DisposeAsync()
    {
        _timer?.Dispose();
        if (_module is not null) { try { await _module.DisposeAsync(); } catch { } }
    }
}

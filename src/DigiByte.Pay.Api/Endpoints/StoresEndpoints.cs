using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using DigiByte.Server.Shared;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Endpoints;

/// <summary>
/// CRUD + store-scoped helpers (donation address, webhook test). Everything here
/// requires a Bearer token that resolves to the store's owning merchant, and the
/// store id in the path is verified to belong to that merchant.
/// </summary>
public static class StoresEndpoints
{
    // DD keys are checked against the store's network; regtest stores read as testnet (DigiDollar has no regtest keys).
    private static DigiByte.Crypto.KeyGeneration.DigiDollarAccountKey.ParseResult ParseDdKey(string? text, string network) =>
        DigiByte.Crypto.KeyGeneration.DigiDollarAccountKey.Parse(text, network == "mainnet" ? "mainnet" : "testnet");

    // The pasted text is never echoed back: it may be a private key (contract S1).
    private static IResult DdKeyInvalid(string reason) => Results.BadRequest(new { error = "dd_key_invalid", reason });

    public static RouteGroupBuilder MapStoresEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("", async (HttpRequest http, DigiPayDbContext db) =>
        {
            var caller = await MerchantAuthenticator.GetCallerAsync(http, db);
            if (caller is null) return Results.Unauthorized();
            var stores = await db.Stores.AsNoTracking()
                .Where(s => s.MerchantId == caller.Merchant.Id)
                .OrderBy(s => s.CreatedAt)
                .ToListAsync();
            // A store-bound POS tablet only sees its own store.
            return Results.Ok(stores.Where(s => caller.CanUseStore(s.Id)).Select(s => MerchantMeEndpoints.StoreDto(s, http)));
        }).AllowPosKey();

        group.MapPost("", async (CreateStoreRequest body, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var merchant = await MerchantAuthenticator.AuthenticateAsync(http, db);
            if (merchant is null) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(body.Name))
                return Results.BadRequest(new { error = "name is required" });

            var network = string.IsNullOrWhiteSpace(body.Network) ? "mainnet" : body.Network.ToLowerInvariant();
            if (network is not ("mainnet" or "testnet" or "regtest"))
                return Results.BadRequest(new { error = "network must be mainnet | testnet | regtest" });

            if (!TryNormaliseCurrency(body.DefaultCurrency, out var defaultCurrency, out var currencyError))
                return Results.BadRequest(new { error = currencyError });

            var store = new PayStore
            {
                Id = $"sto_{RandomId(16)}",
                MerchantId = merchant.Id,
                Name = body.Name.Trim(),
                Network = network,
                DefaultCurrency = defaultCurrency,
            };
            db.Stores.Add(store);
            await db.SaveChangesAsync();

            await audit.LogAsync(merchant.Id, "store.create", "Store", store.Id,
                summary: $"Created store \"{store.Name}\" ({network})",
                metadata: new { name = store.Name, network, defaultCurrency });

            return Results.Ok(MerchantMeEndpoints.StoreDto(store, http));
        });

        group.MapGet("/{storeId}", async (string storeId, HttpRequest http, DigiPayDbContext db) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;
            var caller = await MerchantAuthenticator.GetCallerAsync(http, db);
            if (caller is not null && !caller.CanUseStore(store!.Id)) return ApiCaller.OutsideStore();
            var runs = await MerchantMeEndpoints.DdUnpaidRunsAsync(db, [store!.DdKeyId]);
            return Results.Ok(MerchantMeEndpoints.StoreDto(store!, http,
                store.DdKeyId is { } k && runs.TryGetValue(k, out var run) ? run : 0));
        }).AllowPosKey();

        group.MapPatch("/{storeId}", async (
            string storeId, UpdateStoreRequest body, HttpRequest http, DigiPayDbContext db, AuditLogger audit,
            IOptions<OutboundOptions> outbound, IOutboundResolver resolver, DdSurfacesGate ddGate, CancellationToken ct) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;

            var changed = new List<string>();
            // Set only when this request creates the store's first signing secret: it is returned
            // once in the response and can't be read again (rotate it to get a new one).
            string? createdSecret = null;
            if (body.Name is not null)
            {
                var trimmed = body.Name.Trim();
                if (trimmed.Length == 0 || trimmed.Length > 120)
                    return Results.BadRequest(new { error = "name must be 1-120 chars" });
                if (store!.Name != trimmed) changed.Add("name");
                store!.Name = trimmed;
            }
            if (body.Network is not null)
            {
                var net = body.Network.ToLowerInvariant();
                if (net is not ("mainnet" or "testnet" or "regtest"))
                    return Results.BadRequest(new { error = "network must be mainnet | testnet | regtest" });
                if (store!.Network != net)
                {
                    // A store must not keep keys for the network it's leaving. The receive key may be replaced in the same
                    // request (addressOrXpub is checked against the new network below); the DigiDollar key has its own route.
                    var savedReceive = !string.IsNullOrEmpty(store.Xpub) ? store.Xpub : store.ReceiveAddress;
                    if (body.AddressOrXpub is null && !string.IsNullOrEmpty(savedReceive)
                        && MerchantAddressService.Classify(savedReceive, net, out _, out _) is null)
                        return Results.Conflict(new { error = "network_change_strands_keys", reason = "receive" });
                    if (store.DdAccountKey is not null
                        && !DigiByte.Crypto.KeyGeneration.DigiDollarAccountKey.Parse(store.DdAccountKey, net == "mainnet" ? "mainnet" : "testnet").Ok)
                        return Results.Conflict(new { error = "network_change_strands_keys", reason = "dd_key" });
                    changed.Add("network");
                }
                store!.Network = net;
            }
            if (body.AddressOrXpub is not null)
            {
                var trimmed = body.AddressOrXpub.Trim();
                if (trimmed.Length == 0)
                {
                    store!.Xpub = null;
                    store.ReceiveAddress = null;
                }
                else
                {
                    var kind = MerchantAddressService.Classify(trimmed, store!.Network, out var classifyError, out var classifyReason);
                    if (kind is null) return Results.BadRequest(new { error = classifyError, reason = classifyReason });
                    if (kind == MerchantAddressService.MerchantKeyKind.Xpub)
                    {
                        store.Xpub = trimmed;
                        store.ReceiveAddress = null;
                    }
                    else
                    {
                        store.ReceiveAddress = trimmed;
                        store.Xpub = null;
                    }
                }
                changed.Add("receive");
            }
            // specs/045: the pay page hands out a new address per shopper, so it needs an xpub. Leaving the xpub turns
            // it off rather than leaving a page that can't take a payment.
            if (body.PayPageEnabled == true && string.IsNullOrEmpty(store!.Xpub))
                return Results.BadRequest(new { error = "pay_page_needs_xpub" });
            var payPage = body.PayPageEnabled ?? (store!.PayPageEnabled && !string.IsNullOrEmpty(store.Xpub));
            if (store!.PayPageEnabled != payPage)
            {
                store.PayPageEnabled = payPage;
                changed.Add("pay_page");
            }
            if (body.WebhookUrl is not null)
            {
                var trimmed = body.WebhookUrl.Trim();
                if (trimmed.Length == 0)
                {
                    store!.WebhookUrl = null;
                    store.WebhookSecret = null;
                }
                else
                {
                    // Same validator as registration and dispatch; loopback only when Outbound:AllowLoopback is set (development).
                    var refusal = await OutboundUrlGuard.ValidateAsync(trimmed, outbound.Value.Webhook(), resolver, ct);
                    if (refusal is not null)
                        return Results.BadRequest(new { error = $"webhookUrl: {refusal.Value.ToText()}" });

                    store!.WebhookUrl = trimmed;
                    if (string.IsNullOrEmpty(store.WebhookSecret))
                    {
                        store.WebhookSecret = NewWebhookSecret();
                        createdSecret = store.WebhookSecret;
                    }
                }
                changed.Add("webhook");
            }
            if (body.DefaultSessionExpiryMinutes is not null)
            {
                var mins = body.DefaultSessionExpiryMinutes.Value;
                if (mins is < 1 or > 24 * 60)
                    return Results.BadRequest(new { error = "defaultSessionExpiryMinutes must be 1-1440" });
                if (store!.DefaultSessionExpiryMinutes != mins) changed.Add("expiry");
                store!.DefaultSessionExpiryMinutes = mins;
            }
            if (body.DigiDollarEnabled is not null)
            {
                // specs/035 FR-004: every DD address comes from the store's own key, so DD needs one.
                if (body.DigiDollarEnabled.Value && store!.DdAccountKey is null)
                    return Results.Conflict(new { error = "dd_key_required" });
                if (store!.DigiDollarEnabled != body.DigiDollarEnabled.Value) changed.Add("digidollar");
                store!.DigiDollarEnabled = body.DigiDollarEnabled.Value;
            }
            if (body.BuyerChoiceEnabled is bool choice && store!.BuyerChoiceEnabled != choice)
            {
                // specs/033 FR-029: the store's switch for the buyer's DGB/DD choice at checkout.
                changed.Add("buyer_choice");
                store!.BuyerChoiceEnabled = choice;
            }
            if (body.PosItems is not null)
            {
                // The whole list at once; {} clears it.
                if (!PosItems.TryWrite(body.PosItems, out var posItems, out var itemsError))
                    return Results.BadRequest(new { error = itemsError });
                if (store!.PosItems != posItems) changed.Add("posItems");
                store!.PosItems = posItems;
            }
            // Absent = leave as is; null or "" = clear; otherwise DGB, a fiat code, or DD while the store can offer
            // DigiDollar (specs/033 FR-008). Turning DD off later keeps a saved "DD": readers treat it as USD.
            if (body.DefaultCurrency.ValueKind != JsonValueKind.Undefined)
            {
                if (body.DefaultCurrency.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                    return Results.BadRequest(new { error = "defaultCurrency must be a string or null" });
                var requested = body.DefaultCurrency.ValueKind == JsonValueKind.String ? body.DefaultCurrency.GetString() : null;
                if (!TryNormaliseCurrency(requested, out var currency, out var currencyError,
                        allowDd: store!.DigiDollarEnabled && ddGate.Enabled))
                    return Results.BadRequest(new { error = currencyError });
                if (store!.DefaultCurrency != currency) changed.Add("defaultCurrency");
                store!.DefaultCurrency = currency;
            }

            if (changed.Contains("receive") || changed.Contains("network"))
                store!.DgbKeyId = string.IsNullOrEmpty(store.Xpub) ? null : DgbKeySequences.IdOf(store.Xpub, store.Network);

            if (changed.Contains("receive"))
            {
                // The old key's counter is remembered before the store leaves it, and the new one goes on where it stopped.
                // That also covers entering the same key again.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await DgbKeySequences.RetireAsync(db, storeId, ct);
                store!.NextAddressIndex = store.Xpub is null ? 0 : await DgbKeySequences.StartIndexAsync(db, store.Xpub, store.Network);
                // Written even when it equals the number loaded earlier: a payment may have raised the saved one since.
                db.Entry(store).Property(s => s.NextAddressIndex).IsModified = true;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            else
            {
                await db.SaveChangesAsync();
            }

            if (changed.Count > 0)
            {
                await audit.LogAsync(merchant!.Id, "store.update", "Store", store!.Id,
                    summary: $"Updated store \"{store.Name}\" ({string.Join(", ", changed)})",
                    metadata: new { fields = changed });
            }

            return Results.Ok(WithSecret(store!, createdSecret, http));
        });

        // POST /v1/pay/stores/{storeId}/webhook-secret/rotate
        // Replaces the store's webhook signing secret and returns the new one, once.
        // The old secret stops working at once: deliveries are signed with the new one.
        group.MapPost("/{storeId}/webhook-secret/rotate", async (
            string storeId, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;

            store!.WebhookSecret = NewWebhookSecret();
            await db.SaveChangesAsync();

            await audit.LogAsync(merchant!.Id, "store.update", "Store", store.Id,
                summary: $"Rotated the webhook signing secret of store \"{store.Name}\"",
                metadata: new { fields = new[] { "webhookSecret" } });

            return Results.Ok(new { webhookSecret = store.WebhookSecret });
        });

        group.MapDelete("/{storeId}", async (string storeId, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;
            // Guardrail: don't orphan the account — force at least one store to remain.
            var count = await db.Stores.CountAsync(s => s.MerchantId == merchant!.Id);
            if (count <= 1) return Results.BadRequest(new { error = "cannot delete your only store" });
            var snapshotName = store!.Name;
            var snapshotNetwork = store.Network;
            await using var transaction = await db.Database.BeginTransactionAsync();
            await DgbKeySequences.RetireAsync(db, storeId);
            // The database deletes the store's map listing with it (specs/048), but not the reports about that listing.
            db.MapReports.RemoveRange(await db.MapReports.Where(r => db.MapListings.Any(l => l.StoreId == storeId && l.Id == r.TargetId)).ToListAsync());
            db.Stores.Remove(store!);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            await audit.LogAsync(merchant!.Id, "store.delete", "Store", storeId,
                summary: $"Deleted store \"{snapshotName}\"",
                metadata: new { name = snapshotName, network = snapshotNetwork });

            return Results.Ok(new { ok = true });
        });

        // specs/035 contract S1: check a pasted DigiDollar key and show the first address it gives. Stores nothing.
        group.MapPost("/{storeId}/dd-key/preview", async (string storeId, DdKeyRequest body, HttpRequest http, DigiPayDbContext db) =>
        {
            var (_, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;
            var parsed = ParseDdKey(body.Key, store!.Network);
            if (!parsed.Ok) return DdKeyInvalid(parsed.Reason!);
            return Results.Ok(new { network = parsed.Key!.Network, firstAddress = parsed.Key.Address(0), keyFingerprint = parsed.Key.Fingerprint });
        });

        // specs/035 contract S2: set or replace the key, once the merchant has checked its first address against the wallet.
        group.MapPut("/{storeId}/dd-key", async (string storeId, DdKeyRequest body, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;
            var parsed = ParseDdKey(body.Key, store!.Network);
            if (!parsed.Ok) return DdKeyInvalid(parsed.Reason!);
            var key = parsed.Key!;
            if (!string.Equals(body.ConfirmFirstAddress?.Trim(), key.Address(0), StringComparison.Ordinal))
                return Results.Conflict(new { error = "first_address_mismatch" });

            var replaced = store.DdAccountKey is not null;
            if (store.DdKeyId != key.KeyId)
            {
                // Stores with the same key share its sequence; putting an old key back continues where it stopped (FR-008).
                if (!await db.DdKeySequences.AnyAsync(k => k.Id == key.KeyId))
                    db.DdKeySequences.Add(new DdKeySequence { Id = key.KeyId, Network = key.Network });
                store.DdDonationAddress = null;
            }
            store.DdAccountKey = key.Canonical;
            store.DdKeyId = key.KeyId;
            store.DdAccountKeySetAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            await audit.LogAsync(merchant!.Id, replaced ? "store.dd_key_replaced" : "store.dd_key_set", "Store", store.Id,
                summary: $"{(replaced ? "Replaced" : "Set")} the DigiDollar key of store \"{store.Name}\" ({key.Fingerprint})",
                metadata: new { fingerprint = key.Fingerprint, network = key.Network });

            return Results.Ok(MerchantMeEndpoints.StoreDto(store, http));
        });

        // specs/035 contract S3: remove the key. DigiDollar turns off; open DD payments are still watched until they finish.
        group.MapDelete("/{storeId}/dd-key", async (string storeId, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;
            if (store!.DdAccountKey is null) return Results.NoContent();
            var fingerprint = store.DdKeyId?[..8];
            store.DdAccountKey = null;
            store.DdKeyId = null;
            store.DdAccountKeySetAt = null;
            store.DigiDollarEnabled = false;
            store.DdDonationAddress = null;
            await db.SaveChangesAsync();

            await audit.LogAsync(merchant!.Id, "store.dd_key_removed", "Store", store.Id,
                summary: $"Removed the DigiDollar key of store \"{store.Name}\"; DigiDollar is off",
                metadata: new { fingerprint });
            return Results.NoContent();
        });

        group.MapGet("/{storeId}/donation-address", async (
            string storeId, string? currency, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate ddGate, DdAddressAllocator ddAddresses, CancellationToken ct) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db, tracked: true);
            if (err is not null) return err;

            // specs/033 US4, 035 FR-009: the store's DD donation address takes one index of its key's sequence on first ask
            // and keeps it, until the key changes.
            if (string.Equals(currency, "DD", StringComparison.OrdinalIgnoreCase))
            {
                if (!store!.DigiDollarEnabled || store.DdAccountKey is null || !ddGate.Enabled)
                    return Results.BadRequest(new { error = "digidollar_not_enabled_for_store" });
                if (store.DdDonationAddress is null)
                {
                    store.DdDonationAddress = await ddAddresses.AllocateAsync(store, DdAddress.KindDonation, null, ct);
                    await db.SaveChangesAsync(ct);
                }
                return Results.Ok(new { address = store.DdDonationAddress, mode = "dd" });
            }

            if (!string.IsNullOrEmpty(store!.ReceiveAddress))
                return Results.Ok(new { address = store.ReceiveAddress, mode = "address" });
            if (!string.IsNullOrEmpty(store.Xpub))
            {
                var address = MerchantAddressService.DeriveAddress(store.Xpub, store.Network, 0);
                // Reserve index 0 for donations, for every store with this key. It can't rewind an index a payment took in
                // the meantime (StoreAddressAllocator).
                await DgbKeySequences.ReserveFirstAsync(db, store, ct);
                return Results.Ok(new { address, mode = "xpub" });
            }
            return Results.BadRequest(new { error = "store has no receive configured" });
        });

        group.MapPost("/{storeId}/webhook/test", async (
            string storeId, HttpRequest http, DigiPayDbContext db, WebhookDispatcher dispatcher) =>
        {
            var (merchant, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;
            if (string.IsNullOrWhiteSpace(store!.WebhookUrl))
                return Results.BadRequest(new { error = "store has no webhookUrl configured" });

            var dummy = new PaySession
            {
                Id = "ses_test_" + Guid.NewGuid().ToString("N")[..12],
                MerchantId = merchant!.Id,
                StoreId = store.Id,
                AddressIndex = 0,
                Address = store.ReceiveAddress ?? "dgb1qtest",
                AmountSatoshis = 100_000_000,
                ExpiresAt = DateTime.UtcNow.AddMinutes(10),
                Label = "test",
            };
            var delivery = await dispatcher.DispatchAsync(store, dummy, "webhook.test");
            return Results.Ok(new
            {
                ok = true,
                webhookUrl = store.WebhookUrl,
                deliveryId = delivery?.Id,
                statusCode = delivery?.StatusCode,
                error = delivery?.ErrorMessage,
            });
        });

        // GET /v1/pay/stores/{storeId}/webhook-deliveries — recent delivery attempts.
        // Returned newest-first; default 25 rows to match sessions pagination.
        // Optional ?sessionId= filter narrows to a single session's delivery chain
        // (including manual replays, which carry the same SessionId with incremented Attempt).
        // ?format=csv returns a downloadable spreadsheet (cap 10 000 rows).
        group.MapGet("/{storeId}/webhook-deliveries", async (
            string storeId, HttpRequest http, DigiPayDbContext db,
            int? take = null, string? sessionId = null, string? format = null) =>
        {
            var (_, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;

            var wantsCsv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
            var count = wantsCsv ? Math.Clamp(take ?? 10_000, 1, 10_000) : Math.Clamp(take ?? 25, 1, 100);
            var query = db.WebhookDeliveries.AsNoTracking()
                .Where(d => d.StoreId == store!.Id);
            if (!string.IsNullOrWhiteSpace(sessionId))
                query = query.Where(d => d.SessionId == sessionId);
            var rows = await query
                .OrderByDescending(d => d.CreatedAt)
                .Take(count)
                .ToListAsync();

            if (wantsCsv)
            {
                // Same column shape as DeliveryDto, sans the response snippet
                // (which is often binary-ish HTML and breaks spreadsheets) —
                // we keep just its length so merchants can spot suspiciously
                // empty receivers without having to hand-edit the CSV.
                var sb = new System.Text.StringBuilder(64 + rows.Count * 192);
                CsvWriter.WriteRow(sb, new object?[]
                {
                    "id", "sessionId", "eventName", "url", "attempt",
                    "statusCode", "success", "errorMessage", "durationMs",
                    "responseSnippetLength", "createdAt", "deliveredAt",
                });
                foreach (var d in rows)
                {
                    var success = d.StatusCode is >= 200 and < 300;
                    CsvWriter.WriteRow(sb, new object?[]
                    {
                        d.Id, d.SessionId, d.EventName, d.Url, d.Attempt,
                        d.StatusCode, success, d.ErrorMessage, d.DurationMs,
                        d.ResponseSnippet?.Length ?? 0, d.CreatedAt, d.DeliveredAt,
                    });
                }
                var filename = $"digipay-deliveries-{store!.Id}-{DateTime.UtcNow:yyyyMMdd}.csv";
                return Results.File(System.Text.Encoding.UTF8.GetBytes(sb.ToString()),
                    contentType: "text/csv; charset=utf-8",
                    fileDownloadName: filename);
            }

            return Results.Ok(rows.Select(DeliveryDto));
        });

        // POST /v1/pay/stores/{storeId}/webhook-deliveries/{deliveryId}/replay
        // Re-fires a previous delivery using the same event + session payload.
        // Creates a new row with Attempt incremented so the audit trail is preserved.
        group.MapPost("/{storeId}/webhook-deliveries/{deliveryId}/replay", async (
            string storeId, string deliveryId,
            HttpRequest http, DigiPayDbContext db, WebhookDispatcher dispatcher) =>
        {
            var (_, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;
            if (string.IsNullOrWhiteSpace(store!.WebhookUrl))
                return Results.BadRequest(new { error = "store has no webhookUrl configured" });

            var prev = await db.WebhookDeliveries.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == deliveryId && d.StoreId == store.Id);
            if (prev is null) return Results.NotFound(new { error = "delivery not found" });

            // Synthetic events (webhook.test) don't persist a session — nothing to replay.
            if (string.IsNullOrEmpty(prev.SessionId))
                return Results.BadRequest(new { error = "test deliveries can't be replayed — fire a fresh test instead" });

            var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == prev.SessionId);
            if (session is null)
                return Results.BadRequest(new { error = "original session no longer exists" });

            var fresh = await dispatcher.ReplayAsync(prev, store, session);
            return Results.Ok(DeliveryDto(fresh!));
        });

        // GET /v1/pay/stores/{storeId}/analytics?days=30
        // Aggregated sales data for the dashboard chart. Returns one bucket per
        // UTC day for the requested window (default 30, max 365). We count both
        // sessions and confirmed DGB so the front-end can toggle between volume
        // (session count) and revenue (DGB) with one payload.
        //
        // Why server-side: the sessions list is paginated/capped at 10k, so a
        // naïve client-side rollup would miss older data. Pushing the GROUP BY
        // to Postgres keeps the response tiny and accurate.
        group.MapGet("/{storeId}/analytics", async (
            string storeId, HttpRequest http, DigiPayDbContext db, int days = 30) =>
        {
            var (_, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;

            days = Math.Clamp(days, 1, 365);
            var now = DateTime.UtcNow;
            var since = now.Date.AddDays(-(days - 1));

            // Pull every session in window once; aggregate in-memory. For a
            // typical store this is hundreds of rows — cheap, and avoids
            // provider-specific date truncation SQL.
            var rows = await db.Sessions.AsNoTracking()
                .Where(s => s.StoreId == store!.Id && s.CreatedAt >= since)
                .Where(StorefrontCheckoutService.Listed)
                .Select(s => new { s.CreatedAt, s.Status, s.AmountSatoshis })
                .ToListAsync();

            // Dense series: emit every day in range even when zero so the chart
            // draws a continuous line. Day key = UTC midnight.
            var buckets = Enumerable.Range(0, days)
                .Select(i => since.AddDays(i))
                .ToDictionary(d => d, d => new DayBucket { Day = d });
            foreach (var r in rows)
            {
                var key = r.CreatedAt.Date;
                if (!buckets.TryGetValue(key, out var bucket)) continue;
                bucket.Total++;
                if (r.Status is PaySessionStatus.Paid or PaySessionStatus.Confirmed)
                {
                    bucket.Paid++;
                    bucket.VolumeSats += r.AmountSatoshis;
                }
                else if (r.Status is PaySessionStatus.Refunded)
                {
                    bucket.Refunded++;
                }
                else if (r.Status is PaySessionStatus.Voided)
                {
                    bucket.Voided++;
                }
                else if (r.Status is PaySessionStatus.Expired or PaySessionStatus.Underpaid)
                {
                    bucket.Failed++;
                }
            }

            // Top-line KPIs — derived over the same window as the chart so the
            // summary and the bars always agree.
            //
            // A refunded session was paid first; counting it only in the
            // "Refunded" bucket would zero out the refund rate. So for KPI
            // purposes "successful" = paid + refunded (both received funds).
            var totalCurrentlyPaid = buckets.Values.Sum(b => (long)b.Paid);
            var totalRefunded = buckets.Values.Sum(b => (long)b.Refunded);
            var totalSuccess = totalCurrentlyPaid + totalRefunded;
            var totalSessions = buckets.Values.Sum(b => (long)b.Total);
            var grossSats = buckets.Values.Sum(b => b.VolumeSats);
            var conversionPct = totalSessions == 0
                ? 0m
                : Math.Round((decimal)totalSuccess / totalSessions * 100m, 1);
            var refundRatePct = totalSuccess == 0
                ? 0m
                : Math.Round((decimal)totalRefunded / totalSuccess * 100m, 1);

            return Results.Ok(new
            {
                storeId = store!.Id,
                days,
                since,
                until = now,
                summary = new
                {
                    totalSessions,
                    totalPaid = totalSuccess,
                    totalRefunded,
                    grossVolumeDgb = grossSats / 100_000_000m,
                    conversionPct,
                    refundRatePct,
                },
                series = buckets.Values
                    .OrderBy(b => b.Day)
                    .Select(b => new
                    {
                        day = b.Day,
                        total = b.Total,
                        paid = b.Paid,
                        refunded = b.Refunded,
                        voided = b.Voided,
                        failed = b.Failed,
                        volumeDgb = b.VolumeSats / 100_000_000m,
                    }),
            });
        });

        // GET /v1/pay/stores/{storeId}/stats/daily?days=30&tz=Europe/Amsterdam
        // Sales per day for the dashboard's Overview, on the merchant's own calendar days: one entry
        // per local day (zero days included), totals for the window, and the same totals for the
        // period just before it, so the page can say "+12% vs previous 30 days". `previous` is null
        // when the store didn't exist yet before the window (nothing fair to compare with).
        group.MapGet("/{storeId}/stats/daily", async (
            string storeId, HttpRequest http, DigiPayDbContext db, int? days, string? tz) =>
        {
            var (_, store, err) = await LoadOwnedAsync(storeId, http, db);
            if (err is not null) return err;
            var n = days ?? 30;
            if (n is < 1 or > DailyStats.MaxDays)
                return Results.BadRequest(new { error = $"days must be between 1 and {DailyStats.MaxDays}" });
            if (!DailyStats.TryZone(tz, out var zone))
                return Results.BadRequest(new { error = "tz must be a time zone name such as Europe/Amsterdam" });

            var window = DailyStats.WindowFor(DateTime.UtcNow, n, zone);
            var hasPrevious = store!.CreatedAt < window.FromUtc;
            var since = hasPrevious ? window.PreviousFromUtc : window.FromUtc;
            // Only the columns the totals need, for a UTC range; the local-day bucketing happens in
            // DailyStats so no provider-specific date SQL is needed (SQLite has no zone support).
            var rows = (await db.Sessions.AsNoTracking()
                    .Where(s => s.StoreId == store.Id && s.CreatedAt >= since && s.CreatedAt < window.ToUtc)
                    .Where(StorefrontCheckoutService.Listed)
                    .Select(s => new { s.CreatedAt, s.Status, s.AmountSatoshis, s.Currency, s.AmountCentsDd })
                    .ToListAsync())
                .Select(r => new DailyStats.Row(r.CreatedAt, r.Status, r.AmountSatoshis, r.Currency, r.AmountCentsDd));
            var (series, current, previous) = DailyStats.Aggregate(rows, window, zone);
            var storeHasPayments = current.Payments > 0
                || await db.Sessions.AsNoTracking().AnyAsync(s => s.StoreId == store.Id);

            return Results.Ok(new
            {
                storeId = store.Id,
                days = n,
                timeZone = zone.Id,
                from = window.From,
                to = window.To,
                fromUtc = window.FromUtc,
                toUtc = window.ToUtc,
                storeHasPayments,
                totals = current,
                previous = hasPrevious
                    ? new { from = window.PreviousFrom, to = window.From.AddDays(-1), totals = previous }
                    : null,
                series = series.Select(d => new
                {
                    date = d.Date,
                    d.Totals.Payments,
                    d.Totals.Paid,
                    d.Totals.Open,
                    d.Totals.Expired,
                    d.Totals.Underpaid,
                    d.Totals.Refunded,
                    d.Totals.Voided,
                    d.Totals.RevenueDgb,
                    d.Totals.RevenueDdCents,
                }),
            });
        });

        return group;
    }

    private sealed class DayBucket
    {
        public DateTime Day { get; set; }
        public int Total { get; set; }
        public int Paid { get; set; }
        public int Refunded { get; set; }
        public int Voided { get; set; }
        public int Failed { get; set; }
        public long VolumeSats { get; set; }
    }

    internal static object DeliveryDto(WebhookDelivery d) => new
    {
        d.Id,
        d.StoreId,
        d.SessionId,
        d.EventName,
        d.Url,
        d.Attempt,
        d.StatusCode,
        d.ErrorMessage,
        d.DurationMs,
        d.ResponseSnippet,
        d.CreatedAt,
        d.DeliveredAt,
        // When set, the WebhookRetrier will re-dispatch at the given UTC time.
        // Null on succeeded deliveries, permanent 4xx, and dead-lettered rows
        // (retry budget exhausted). Lets the merchant distinguish "still
        // retrying" from "gave up" at a glance in the dashboard.
        d.NextRetryAt,
        Success = d.StatusCode is >= 200 and < 300,
    };

    private static async Task<(PayMerchant? Merchant, PayStore? Store, IResult? Error)> LoadOwnedAsync(
        string storeId, HttpRequest http, DigiPayDbContext db, bool tracked = false)
    {
        var merchant = await MerchantAuthenticator.AuthenticateAsync(http, db);
        if (merchant is null) return (null, null, Results.Unauthorized());
        var q = tracked ? db.Stores : db.Stores.AsNoTracking();
        var store = await q.FirstOrDefaultAsync(s => s.Id == storeId);
        if (store is null) return (merchant, null, Results.NotFound(new { error = "store not found" }));
        if (store.MerchantId != merchant.Id) return (merchant, null, Results.NotFound(new { error = "store not found" }));
        return (merchant, store, null);
    }

    /// <summary>
    /// Checks a store default currency: "DGB" or a fiat code the DigiByte wallet offers
    /// (<see cref="DigiByte.Wallet.Models.FiatCurrencies"/>), any case. Null or blank means "not set".
    /// </summary>
    /// <param name="allowDd">True when the store can offer DigiDollar (DD on and the DD surfaces switch on).</param>
    internal static bool TryNormaliseCurrency(string? value, out string? currency, out string? error, bool allowDd = false)
    {
        currency = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        var code = value.Trim().ToUpperInvariant();
        if (code == "DD")
        {
            if (!allowDd) { error = "digidollar_not_enabled_for_store"; return false; }
            currency = code;
            return true;
        }
        if (code != "DGB" && DigiByte.Wallet.Models.FiatCurrencies.Find(code) is null)
        {
            error = "defaultCurrency must be DGB or a supported fiat currency code (e.g. USD, EUR, PHP)";
            return false;
        }
        currency = code;
        return true;
    }

    /// <summary>A new webhook signing secret: 24 random bytes as lowercase hex.</summary>
    private static string NewWebhookSecret()
    {
        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>The store as the API returns it, plus <c>webhookSecret</c>: the new secret, or null.</summary>
    private static JsonObject WithSecret(PayStore store, string? webhookSecret, HttpRequest http)
    {
        var node = JsonSerializer.SerializeToNode(MerchantMeEndpoints.StoreDto(store, http), JsonSerializerOptions.Web)!.AsObject();
        node["webhookSecret"] = webhookSecret;
        return node;
    }

    private static string RandomId(int lengthChars)
    {
        const string alphabet = "abcdefghijkmnpqrstuvwxyz23456789";
        Span<byte> bytes = stackalloc byte[lengthChars];
        RandomNumberGenerator.Fill(bytes);
        var chars = new char[lengthChars];
        for (int i = 0; i < lengthChars; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
        return new string(chars);
    }
}

public record CreateStoreRequest(string Name, string? Network, string? DefaultCurrency = null);
/// <summary>specs/035: a pasted DigiDollar account key, and (on save) the first address the merchant checked.</summary>
public record DdKeyRequest(string? Key, string? ConfirmFirstAddress);

public record UpdateStoreRequest(
    string? Name,
    string? Network,
    string? AddressOrXpub,
    string? WebhookUrl,
    int? DefaultSessionExpiryMinutes,
    bool? DigiDollarEnabled,
    bool? BuyerChoiceEnabled = null,
    bool? PayPageEnabled = null,
    Dictionary<string, List<PosItem>>? PosItems = null)
{
    /// <summary>"DGB" or a fiat code; null or "" clears it. A JsonElement so an explicit null (clear)
    /// differs from a missing field (keep).</summary>
    public JsonElement DefaultCurrency { get; init; }
}

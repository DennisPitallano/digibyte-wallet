using System.Globalization;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

public enum MintStep { Amount, Lock, Review, Sealing, Done }

/// <summary>
/// The three-step mint (spec 016 US8): amount, tier, quote, confirm, and the plain-language answer for anything that stops it.
/// Holds no keys: signing happens inside <see cref="IDigiDollarMintService"/>. Leaving before confirm sends nothing.
/// </summary>
public sealed class DigiDollarMintViewModel : IDisposable, IDdMintDisplay
{
    public const long MinCents = 10_000;
    public const long MaxCents = 10_000_000;

    /// <summary>How long a quote is shown as fresh (research R5).</summary>
    public static readonly TimeSpan QuoteLife = TimeSpan.FromSeconds(60);

    /// <summary>How often Review checks the tip against the quote's usable-until height.</summary>
    public static readonly TimeSpan TipCheck = TimeSpan.FromSeconds(15);

    public static readonly long[] QuickPicksCents = [10_000, 50_000, 100_000, 250_000];

    private readonly IDigiDollarMintService _mint;
    private readonly IDigiDollarNodeApi _api;
    private readonly Func<Task<long>> _available;
    private readonly Func<Task<long?>>? _incoming;
    private readonly Func<DateTimeOffset> _now;
    private CancellationTokenSource? _tipLoop;
    private int _quoteSeq;
    private readonly Func<string?> _walletKey;
    private string? _forWallet;

    /// <summary>Bumped when the wallet changes: a probe or balance read still running for the old one is dropped.</summary>
    private int _walletGen;

    /// <param name="availableSats">Confirmed DGB on this wallet (the wallet's balance read).</param>
    /// <param name="walletKey">The open wallet and its network, e.g. "id|mainnet": the screen's state belongs to one wallet.</param>
    /// <param name="incomingUnconfirmed">
    /// DGB received but not confirmed yet (spec 044), from the wallet's history; null when the history couldn't be read in full.
    /// Without it the screen never says DGB is on its way.
    /// </param>
    public DigiDollarMintViewModel(IDigiDollarMintService mint, IDigiDollarNodeApi api, Func<Task<long>> availableSats,
        Func<DateTimeOffset>? now = null, Func<string?>? walletKey = null, DdOracleFeed? oracle = null,
        Func<Task<long?>>? incomingUnconfirmed = null)
    {
        _incoming = incomingUnconfirmed;
        _mint = mint;
        _api = api;
        _walletKey = walletKey ?? (() => null);
        _available = availableSats;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        OracleFeed = oracle ?? new DdOracleFeed(api, _now);
        OracleFeed.Changed += () => Changed?.Invoke();
    }

    /// <summary>The shared price feed (one per app: the hub and the Redeem screen read the same).</summary>
    public DdOracleFeed OracleFeed { get; }

    public event Action? Changed;

    public long AmountCents { get; private set; }

    /// <summary>1–9 normally; 0 for the one-hour trial vault (FR-041).</summary>
    public int Tier { get; private set; } = 1;

    public bool Trial { get; private set; }

    public MintQuote? Quote { get; private set; }

    public DateTimeOffset? QuotedAt { get; private set; }

    /// <summary>The last tip Review saw.</summary>
    public int? Tip { get; private set; }

    public bool Quoting { get; private set; }

    /// <summary>Which part of the quote in flight is running (asking the node, checking it, counting DGB); null when none is.</summary>
    public QuotePhase? Phase { get; private set; }

    /// <summary>When the quote in flight started, for the "0:12" beside its current step.</summary>
    public DateTimeOffset? QuoteStartedAt { get; private set; }

    /// <summary>When <see cref="Phase"/> last changed: a long count of the DGB gets a word that it can take a while.</summary>
    public DateTimeOffset? PhaseSince { get; private set; }

    private void StartPhases()
    {
        QuoteStartedAt = _now();
        Phase = null;
        PhaseSince = QuoteStartedAt;
    }

    private void EndPhases()
    {
        Phase = null;
        QuoteStartedAt = null;
        PhaseSince = null;
    }

    /// <summary>Reports a phase at once (not through a sync context, as <see cref="Progress{T}"/> would), and only while still current.</summary>
    private sealed class PhaseReporter(DigiDollarMintViewModel vm, Func<bool> current) : IProgress<QuotePhase>
    {
        public void Report(QuotePhase value)
        {
            if (!current() || vm.Phase == value) return;
            vm.Phase = value;
            vm.PhaseSince = vm._now();
            vm.Changed?.Invoke();
        }
    }

    public bool Sending { get; private set; }

    public DdNotice? Notice { get; private set; }

    public MintAttempt? Minted { get; private set; }

    /// <summary>When <see cref="Minted"/> was sent: the sealing clock, also after leaving the page and coming back.</summary>
    public DateTimeOffset? MintedAt { get; private set; }

    /// <summary>
    /// Confirmed DGB free to mint with, for the Amount step: the wallet's balance until the first quote, then the quote's figure,
    /// which leaves out DGB held by mints, redeems or sends still waiting for a block.
    /// </summary>
    public long? AvailableSats { get; private set; }

    /// <summary>Confirmed DGB held by mints, redeems or sends still waiting for a block (from the last quote).</summary>
    public long HeldSats { get; private set; }

    private bool _availableFromQuote;

    /// <summary>True once <see cref="AvailableSats"/> comes from a quote (DGB held by pending work left out).</summary>
    public bool AvailableFromQuote => _availableFromQuote;

    public static IReadOnlyList<LockTier> Tiers => DigiDollarConsensus.AllTiers;

    public LockTier CurrentTier => DigiDollarConsensus.TierByIndex(Tier)!;

    public bool AmountInRange => AmountCents is >= MinCents and <= MaxCents;

    /// <summary>Expired by time (60 s from arrival) or by height (tip past usable-until).</summary>
    public bool QuoteExpired => Quote is { } q
        && ((QuotedAt is { } at && _now() - at >= QuoteLife) || (Tip is int tip && tip > q.UsableUntilHeight));

    public TimeSpan QuoteLeft => Quote is null || QuotedAt is not { } at ? TimeSpan.Zero
        : QuoteExpired ? TimeSpan.Zero
        : (QuoteLife - (_now() - at)) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>Start a fresh mint (or the trial: tier 0, fixed).</summary>
    public void Start(bool trial)
    {
        StopTipWatch();
        DropQuoteInFlight();
        Trial = trial;
        Tier = trial ? 0 : 1;
        if (trial && AmountCents == 0) AmountCents = MinCents;
        Quote = null;
        QuotedAt = null;
        Notice = null;
        Minted = null;
        MintedAt = null;
        HeldSats = 0;
        _availableFromQuote = false; // re-read: DGB held by the last mint may be free by now
        _probe = null;
        StopArrivalWatch();
        ForgetArrival();
        Changed?.Invoke();
    }

    /// <summary>
    /// This view model lives as long as the app, across wallet switches. Called when the Mint screen opens: if another wallet (or
    /// network) is open now than the one this state was built for, forget everything (amount, quote, DGB available, a sent mint)
    /// and drop answers still on their way for the old wallet, so the screen never shows the last wallet's DGB. True if it reset.
    /// </summary>
    public bool FollowWallet()
    {
        var key = _walletKey();
        if (key == _forWallet) return false;
        var first = _forWallet is null && AmountCents == 0 && Quote is null && AvailableSats is null;
        _forWallet = key;
        if (first) return false;
        _walletGen++;
        _quoteSeq++; // a quote in flight for the old wallet no longer counts
        StopTipWatch();
        StopOracleWatch();
        StopArrivalWatch();
        ForgetArrival();
        ArrivingSats = null;
        Trial = false;
        Tier = 1;
        AmountCents = 0;
        Quote = null;
        QuotedAt = null;
        Tip = null;
        Notice = null;
        Minted = null;
        MintedAt = null;
        AvailableSats = null;
        HeldSats = 0;
        _availableFromQuote = false;
        _probe = null;
        _base = null;
        Quoting = false;
        Probing = false;
        EndPhases();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// The amount tried in the guide's demonstration (spec 042 FR-013): a fresh real mint at it, on the usual 30-day lock, quoted
    /// as if typed. Only the amount is carried, also when it matches the one already here.
    /// </summary>
    public void TakeGuideAmount(long cents)
    {
        Start(trial: false);
        AmountCents = Math.Max(0, cents);
        Changed?.Invoke();
    }

    /// <summary>Pick up a mint sent earlier (the page was reloaded mid-seal): its amount, tier and sealing clock.</summary>
    public void Resume(MintAttempt attempt)
    {
        StopTipWatch();
        Trial = attempt.Tier == 0;
        Tier = attempt.Tier;
        AmountCents = attempt.AmountCents;
        Quote = null;
        QuotedAt = null;
        Notice = null;
        Minted = attempt;
        MintedAt = attempt.CreatedAt;
        Changed?.Invoke();
    }

    /// <summary>When the minted vault unlocks, estimated at 15 seconds a block from when it was sent.</summary>
    public DateTimeOffset? MintedUnlockEstimate => Minted is { } m && MintedAt is { } at
        ? at.AddSeconds((m.UnlockHeight - m.BuildHeight) * 15.0)
        : null;

    public async Task LoadAvailableAsync()
    {
        var gen = _walletGen;
        long? balance;
        try { balance = await _available(); }
        catch { balance = null; }
        if (gen != _walletGen) return; // read for a wallet no longer open
        if (!_availableFromQuote) AvailableSats = balance; // a quote's figure is the better one
        Changed?.Invoke();
    }

    public void SetAmount(long cents)
    {
        if (cents == AmountCents) return;
        DropQuoteInFlight();
        AmountCents = Math.Max(0, cents);
        Quote = null;
        Notice = null;
        JustConfirmed = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// A quote still on its way was asked for the old amount (or the last mint): its answer must not land as this one's, and
    /// the screen must be free to ask again (spec 042 review). As <see cref="FollowWallet"/> does for another wallet.
    /// </summary>
    private void DropQuoteInFlight()
    {
        if (!Quoting) return;
        _quoteSeq++;
        Quoting = false;
        EndPhases();
    }

    /// <summary>A lock picked by the person: the wallet stops choosing one for them (<see cref="PickCoveringTierIfShort"/>).</summary>
    public void SetTier(int tier)
    {
        _autoCover = false;
        JustConfirmed = false;
        SetTierCore(tier);
    }

    private void SetTierCore(int tier)
    {
        if (Trial || tier is < 1 or > 9 || tier == Tier) return;
        Tier = tier;
        Quote = null;
        Notice = null;
        _probe = null;
        Changed?.Invoke();
    }

    /// <summary>A quote for the smallest mint at this lock period, asked before an amount is picked. Never shown or minted.</summary>
    private MintQuote? _probe;

    /// <summary>True while <see cref="ProbeAsync"/> waits for the node.</summary>
    public bool Probing { get; private set; }

    /// <summary>
    /// Before an amount is picked: quote the smallest mint, so the amount tiles can say which ones the DGB covers and the DGB
    /// available is the quote's figure (held DGB left out) from the start. A real quote, once there, wins.
    /// </summary>
    public async Task ProbeAsync(CancellationToken ct = default)
    {
        if (Trial || Quote is not null || _probe is not null || Probing) return;
        var gen = _walletGen;
        Probing = true;
        if (!Quoting) StartPhases();
        Changed?.Invoke();
        try
        {
            // The amount's own quote, once asked, owns the steps shown.
            var phases = new PhaseReporter(this, () => !Quoting && gen == _walletGen);
            if (await _mint.GetQuoteAsync(MinCents, Tier, ct, phases) is QuoteResult.Quoted q && Quote is null && gen == _walletGen)
            {
                _probe = q.Quote;
                if (!_availableFromQuote)
                {
                    AvailableSats = q.Quote.AvailableSats;
                    HeldSats = q.Quote.HeldSats;
                    _availableFromQuote = true;
                }
            }
        }
        catch { /* the amount's own quote says what went wrong */ }
        finally
        {
            // A probe for a wallet no longer open leaves the new wallet's state alone (FollowWallet already cleared it).
            if (gen == _walletGen)
            {
                Probing = false;
                if (!Quoting) EndPhases();
            }
            Changed?.Invoke();
        }
    }

    /// <summary>Ask for a quote for the current amount and tier. Later calls win over earlier ones still in flight.</summary>
    public async Task<bool> QuoteAsync(CancellationToken ct = default)
    {
        var ok = await QuoteOnceAsync(ct);
        // The lock the wallet picked came from an estimate (2% over). If the price moved and its own quote is short, go on to
        // the next lock the DGB covers, rather than leave the person a lock that can't be minted. Never past one they picked.
        while (_autoCover && Quote is { FundsCover: false } && CoveringTier() is { } longer && longer.Index > Tier)
        {
            SetTierCore(longer.Index);
            ok = await QuoteOnceAsync(ct);
        }
        if (Quote is { FundsCover: true }) _autoCover = false;
        return ok;
    }

    /// <summary>Set by <see cref="PickCoveringTierIfShort"/>: the lock is the wallet's choice until the person picks one.</summary>
    private bool _autoCover;

    private async Task<bool> QuoteOnceAsync(CancellationToken ct)
    {
        if (!AmountInRange) return false;
        var seq = ++_quoteSeq;
        Quoting = true;
        StartPhases();
        Notice = null;
        Changed?.Invoke();
        try
        {
            // The confirmed balance this quote starts from (spec 044 R3): the arrival watch quotes again only once it grows. Not
            // the quote's own figure, which leaves out DGB held by a mint in progress.
            long? confirmed = null;
            if (_incoming is not null)
            {
                try { confirmed = await _available(); }
                catch { confirmed = null; }
                if (seq != _quoteSeq) return false;
            }
            var result = await _mint.GetQuoteAsync(AmountCents, Tier, ct, new PhaseReporter(this, () => seq == _quoteSeq));
            if (seq != _quoteSeq) return false;
            if (result is QuoteResult.Quoted q)
            {
                if (confirmed is not null) _confirmedAtQuote = confirmed;
                Quote = q.Quote;
                AvailableSats = q.Quote.AvailableSats;
                HeldSats = q.Quote.HeldSats;
                _availableFromQuote = true;
                if (DigiDollarConsensus.TierByIndex(q.Quote.Tier) is { } quotedTier)
                    _base = (q.Quote.AmountCents, q.Quote.CollateralSats, quotedTier.RatioPercent, q.Quote.FeeSats);
                QuotedAt = _now();
                Tip = q.Quote.Height;
                Notice = q.Quote.FundsCover ? null
                    // Enough once a mint, redeem or send still waiting for a block is in one: say wait, not "receive DGB".
                    : q.Quote.HeldSats >= q.Quote.ShortfallSats
                        ? new DdNotice("dd.mint.err.heldDgb", [Dgb(q.Quote.HeldSats)], DdNextAction.WaitForNode)
                        // A longer lock needs less DGB: offer it before "receive DGB".
                        : CoveringTier() is not null
                            ? new DdNotice("dd.mint.err.longerLock", [Dgb(q.Quote.ShortfallSats)], DdNextAction.UseLongerLock)
                            : new DdNotice("dd.mint.err.insufficientDgb", [Dgb(q.Quote.ShortfallSats)], DdNextAction.GetMoreDgb);
                return true;
            }
            Quote = null;
            Notice = DdMintNotices.For(result, Dgb, Usd);
            if (result is QuoteResult.Unavailable { Cause.Kind: MintUnavailableKind.OracleWaiting })
            {
                // Show what the oracle says, and quote again by itself once the next block has a signed price.
                _ = RefreshOracleAsync();
                WatchOracle();
            }
            return false;
        }
        finally
        {
            if (seq == _quoteSeq)
            {
                Quoting = false;
                EndPhases();
                Changed?.Invoke();
            }
        }
    }

    /// <summary>The network's price feed (price, next-block readiness, volatility, health); null until read.</summary>
    public DdOracleStatus? Oracle => OracleFeed.Status;

    /// <summary>When <see cref="Oracle"/> was read.</summary>
    public DateTimeOffset? OracleReadAt => OracleFeed.ReadAt;

    public bool OracleLoading => OracleFeed.Loading;

    /// <summary>True while the screen waits for the oracles and will quote again by itself.</summary>
    public bool WatchingOracle => _oracleLoop is not null;

    /// <summary>How often the oracle is read while the network waits for a price.</summary>
    public static readonly TimeSpan OracleCheck = TimeSpan.FromSeconds(15);

    private CancellationTokenSource? _oracleLoop;

    public Task RefreshOracleAsync(CancellationToken ct = default) => OracleFeed.RefreshAsync(ct);

    /// <summary>
    /// One check while waiting for the oracles: read the price feed, and once the next block has a signed price, quote again.
    /// Stops watching when the wait is over (or another notice replaced it). True when it quoted again.
    /// </summary>
    public async Task<bool> OracleTickAsync(CancellationToken ct = default)
    {
        if (Notice?.Key != "dd.mint.err.oracleWaiting") { StopOracleWatch(); return false; }
        await RefreshOracleAsync(ct);
        if (Oracle is not { NextBlockReady: true } || Quoting) return false;
        StopOracleWatch(); // cancels the loop's token: the new quote runs on its own
        await QuoteAsync();
        return true;
    }

    private void WatchOracle()
    {
        if (_oracleLoop is not null) return;
        var cts = _oracleLoop = new CancellationTokenSource();
        Changed?.Invoke();
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(OracleCheck);
            try
            {
                while (_oracleLoop == cts && await timer.WaitForNextTickAsync(cts.Token))
                    await OracleTickAsync(cts.Token);
            }
            catch (OperationCanceledException) { }
        });
    }

    public void StopOracleWatch()
    {
        if (_oracleLoop is not { } cts) return;
        _oracleLoop = null;
        cts.Cancel();
        cts.Dispose();
        Changed?.Invoke();
    }

    /// <summary>Check the tip every 15 seconds while Review is open, so an old quote is swapped for "Get a fresh price".</summary>
    public void StartTipWatch()
    {
        StopTipWatch();
        var cts = _tipLoop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TipCheck);
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                    await CheckTipAsync(cts.Token);
            }
            catch (OperationCanceledException) { }
        });
    }

    public void StopTipWatch()
    {
        _tipLoop?.Cancel();
        _tipLoop?.Dispose();
        _tipLoop = null;
    }

    public async Task CheckTipAsync(CancellationToken ct = default)
    {
        try
        {
            var health = await _api.GetHealthAsync(ct);
            if (health.Available && health.NodeHeight > 0) Tip = health.NodeHeight;
        }
        catch (OperationCanceledException) { throw; }
        catch { /* the ring still counts down */ }
        Changed?.Invoke();
    }

    /// <summary>Sign and send the quoted mint. True when it went out.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        if (Quote is not { } quote || Sending) return false;
        if (QuoteExpired)
        {
            Notice = new DdNotice("dd.mint.err.quoteExpired", DdNextAction.FreshPrice);
            Changed?.Invoke();
            return false;
        }
        StopTipWatch();
        Sending = true;
        Notice = null;
        Changed?.Invoke();
        try
        {
            var result = await _mint.MintAsync(quote, ct);
            if (result is MintResult.Minted m)
            {
                Minted = m.Attempt;
                MintedAt = _now();
                return true;
            }
            Notice = DdMintNotices.For(result, Dgb, Usd);
            if (result is MintResult.QuoteExpired or MintResult.Rejected) Quote = null;
            return false;
        }
        finally
        {
            Sending = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The unlock-day reminder (on by default on the done screen).</summary>
    public Task SetReminderAsync(bool enabled) =>
        Minted is { } m ? _mint.SetReminderAsync(new VaultKey(m.Txid, MintAttempt.CollateralVout), enabled) : Task.CompletedTask;

    /// <summary>A tier's lock length in words-ready parts: (count, unit) with unit one of hour, day, year.</summary>
    /// <summary>
    /// The most DigiDollar the available DGB covers, estimated from a quote: collateral grows in step with the amount and the fee
    /// does not. Kept 2% under, for price moves before the next quote, and rounded down to whole dollars; capped at
    /// <see cref="MaxCents"/>. Null when the quote can't say (no collateral); below <see cref="MinCents"/> when even the
    /// smallest mint is out of reach.
    /// </summary>
    public static long? MostAffordableCents(long quotedCents, long collateralSats, long feeSats, long availableSats)
    {
        if (quotedCents <= 0 || collateralSats <= 0) return null;
        var spendable = Math.Max(0, availableSats - feeSats);
        var cents = (decimal)spendable * quotedCents / collateralSats * 0.98m;
        var dollars = Math.Floor(cents / 100m);
        return (long)Math.Min(dollars * 100m, MaxCents);
    }

    /// <summary><see cref="MostAffordableCents(long, long, long, long)"/> from the current quote (or, before one, the smallest mint's) and the DGB available.</summary>
    public long? MostAffordableCents() => (Quote ?? _probe) is { } q && AvailableSats is long avail
        ? MostAffordableCents(q.AmountCents, q.CollateralSats, q.FeeSats, avail)
        : null;

    /// <summary>
    /// The most DigiDollar the DGB covers with the longest lock (the lowest ratio): an amount above it can't be minted with any
    /// lock. The amount tiles say "More DGB" only past this, since a longer lock needs much less DGB than the 30-day one.
    /// </summary>
    public long? MostAffordableAnyLockCents() =>
        (Quote ?? _probe) is { } q && AvailableSats is long avail && DigiDollarConsensus.TierByIndex(q.Tier) is { } quoted
        && LongestLock is { } longest
            ? MostAffordableCents(q.AmountCents, EstimateCollateralSats(q.CollateralSats, quoted.RatioPercent, longest.RatioPercent), q.FeeSats, avail)
            : null;

    private static LockTier? LongestLock => DigiDollarConsensus.TierByIndex(9);

    /// <summary>
    /// What the smallest mint ($100) costs at its cheapest, the longest lock (10 years, 200%), at the oracle price and system
    /// health: Core's collateral with the wallet's 1% margin, plus the 0.1 DGB fee floor. An estimate for the empty Vaults
    /// tab ("about"), before any quote; 0 without a price.
    /// </summary>
    public static long SmallestVaultSats(long priceMicroUsd, int? healthPercent)
    {
        if (priceMicroUsd <= 0 || LongestLock is not { } longest) return 0;
        var required = CollateralCalculator.RequiredSats(MinCents, longest, healthPercent ?? 150, priceMicroUsd);
        return required <= 0 ? 0 : CollateralCalculator.WithWalletMargin(required) + DigiDollarConsensus.MinDdTxFee;
    }

    /// <summary>
    /// When the quote's lock isn't covered: the shortest longer lock whose estimate (collateral scaled by its ratio, 2% over for
    /// price moves, plus the fee) the DGB covers. Null when the quote is covered, it's a trial, or no lock is.
    /// </summary>
    public LockTier? CoveringTier() =>
        Trial || Quote is not { FundsCover: false } q || AvailableSats is not long avail ? null : CoveringTier(q, avail);

    /// <summary>
    /// The Amount step may go on once the amount is quoted, whether or not the DGB covers it: the Lock step shows what each
    /// lock period takes and how much more DGB is needed, and its own button stays off until a lock is covered. A trial has
    /// no Lock step, so it goes on only when covered.
    /// </summary>
    public bool AmountCanContinue => AmountInRange && !Quoting && Quote is { } q && (!Trial || q.FundsCover);

    /// <summary>The DGB covers no lock period for this amount: the Amount step's button says "See lock periods" (spec 042 FR-001a).</summary>
    public bool AmountIsPreviewOnly => !Trial && Quote is { FundsCover: false } && CoveringTier() is null;

    /// <summary>
    /// The DGB is short for the picked lock: the Lock step's notice also offers "Change amount", back to the Amount step with the
    /// amount kept, since a smaller mint is one of the ways out (spec 042). Never for the trial, whose amount is fixed.
    /// </summary>
    public bool OffersChangeAmount => !Trial && Notice is { Action: DdNextAction.GetMoreDgb or DdNextAction.UseLongerLock };

    /// <summary>
    /// What the missing DGB is worth at the quote's signed price, rounded up to the cent, so "5.6M DGB more" has a size people know
    /// (spec 042 FR-015). Null unless the DGB is short for a real mint.
    /// </summary>
    public long? ShortfallUsdCents => OffersChangeAmount && ArrivalState != DdArrivalState.Covers
        && Quote is { FundsCover: false, ShortfallSats: > 0, PriceMicroUsd: > 0 } q
            // Spec 044: with DGB on its way, what is still missing after it.
            ? (long)Math.Ceiling((RemainingShortfallSats ?? q.ShortfallSats) * (decimal)q.PriceMicroUsd / 1_000_000_000_000m)
            : null;

    /// <summary>
    /// The most the DGB covers at the picked lock, offered on the Lock step as "Mint $X instead" (spec 042 FR-016): whole dollars,
    /// 2% under for price moves, so it is covered when quoted. Null when not short, or when even the smallest mint is out of reach.
    /// </summary>
    public long? MintInsteadCents => OffersChangeAmount && ArrivalState != DdArrivalState.Covers // spec 044 FR-002: wait instead
        && MostAffordableCents() is long most && most >= MinCents && most < AmountCents
        ? most
        : null;

    /// <summary>Leaving Amount for Lock: when the current lock isn't covered, start on the shortest one that is (priced there).</summary>
    public void PickCoveringTierIfShort()
    {
        if (Quote is not { FundsCover: false } || CoveringTier() is not { } cover) return;
        SetTierCore(cover.Index);
        _autoCover = true;
    }

    public static LockTier? CoveringTier(MintQuote q, long availableSats)
    {
        if (DigiDollarConsensus.TierByIndex(q.Tier) is not { } quoted) return null;
        for (var i = 1; i <= 9; i++)
        {
            if (DigiDollarConsensus.TierByIndex(i) is not { } t || t.RatioPercent >= quoted.RatioPercent) continue;
            var sats = EstimateCollateralSats(q.CollateralSats, quoted.RatioPercent, t.RatioPercent);
            if (sats * 102 / 100 + q.FeeSats <= availableSats) return t;
        }
        return null;
    }

    /// <summary>The last quote for this amount, kept across tier changes: what the lock-period tiles estimate from.</summary>
    private (long AmountCents, long CollateralSats, int RatioPercent, long FeeSats)? _base;

    /// <summary>
    /// The DGB a tier would lock for the current amount, estimated from the last quote (collateral scales with the tier's
    /// ratio at one price). Null until there is a quote for this amount. The tier's own quote gives the exact figure.
    /// </summary>
    public long? EstimateCollateralSats(LockTier tier) =>
        _base is { } b && b.AmountCents == AmountCents ? EstimateCollateralSats(b.CollateralSats, b.RatioPercent, tier.RatioPercent) : null;

    public static long EstimateCollateralSats(long quotedSats, int quotedRatioPercent, int ratioPercent) =>
        quotedRatioPercent <= 0 ? 0 : (long)Math.Round((decimal)quotedSats * ratioPercent / quotedRatioPercent);

    /// <summary>True when the estimate for a tier, plus the fee, is more than the DGB available. False when either is unknown.</summary>
    public bool EstimateShort(LockTier tier) =>
        EstimateCollateralSats(tier) is long sats && AvailableSats is long avail && _base is { } b && sats + b.FeeSats > avail;

    /// <summary>
    /// The DGB available as a share of <paramref name="needSats"/> (spec 043 FR-001): rounded down to a whole percent, "under 1%"
    /// for a little, 0% for none, and never 100%, since it is only asked for a lock the DGB doesn't cover. Null without a need.
    /// </summary>
    public static DdCoverShare? CoverShare(long availableSats, long needSats)
    {
        if (needSats <= 0) return null;
        if (availableSats <= 0) return new DdCoverShare(DdCoverShareKind.Zero);
        var percent = (long)Math.Floor((decimal)availableSats * 100m / needSats);
        return percent < 1
            ? new DdCoverShare(DdCoverShareKind.UnderOne)
            : new DdCoverShare(DdCoverShareKind.Percent, (int)Math.Min(percent, 99));
    }

    /// <summary>
    /// How close the DGB is to a lock tile it doesn't cover (spec 043 US1). The picked tile goes by its own quote, the others by
    /// the estimate they show plus the last quote's fee; covered by the tiles' own test (as <see cref="EstimateShort"/>), it has
    /// none. None for the trial or while the DGB available isn't known.
    /// </summary>
    public DdCoverShare? CoverShare(LockTier tier)
    {
        if (Trial || AvailableSats is not long avail) return null;
        if (Quote is { } q && q.Tier == tier.Index)
            return q.FundsCover ? null : CoverShare(avail, q.CollateralSats + q.FeeSats);
        return EstimateShort(tier) && EstimateCollateralSats(tier) is long sats && _base is { } b
            ? CoverShare(avail, sats + b.FeeSats)
            : null;
    }

    /// <summary>
    /// What "Receive DGB" asks for (spec 043 FR-006): the picked lock's shortfall plus 2% for price moves, rounded up to whole DGB.
    /// Null unless the quote is short. The trial gets it too. With DGB on its way (spec 044): only what is missing after it, and
    /// nothing when it covers the lock.
    /// </summary>
    public long? ReceiveShortfallSats => ArrivalState == DdArrivalState.Covers ? null
        : Quote is { FundsCover: false, ShortfallSats: > 0 } q
            ? (long)Math.Ceiling((RemainingShortfallSats ?? q.ShortfallSats) * 1.02m / SatsPerDgb) * SatsPerDgb
            : null;

    private const long SatsPerDgb = 100_000_000;

    /// <summary>
    /// No lock tile reads "Covered": every tier short by the tiles' own test (the picked one by its quote), without the 2% margin
    /// <see cref="CoveringTier()"/> keeps, so the 10-year line never shows beside a covered tile (spec 043 FR-012).
    /// </summary>
    public bool NoTileCovered =>
        !Trial && Quote is { FundsCover: false } q && AvailableSats is not null
        && Enumerable.Range(1, 9).All(i => i == q.Tier || DigiDollarConsensus.TierByIndex(i) is { } t && EstimateShort(t));

    /// <summary>What the 10-year lock needs for this amount: the DGB its tile shows plus the last quote's fee (spec 043 FR-012).</summary>
    public long? LongestLockNeedSats =>
        LongestLock is { } longest && EstimateCollateralSats(longest) is long sats && _base is { } b ? sats + b.FeeSats : null;

    /// <summary>How much more than the DGB available the 10-year lock needs; never below 0.</summary>
    public long? LongestLockMoreSats => LongestLockNeedSats is long need && AvailableSats is long avail ? Math.Max(0, need - avail) : null;

    /// <summary>"You'd need 2.3M DGB at 10 years" (spec 043 US4): when no tile is covered and a shorter lock is picked.</summary>
    public bool ShowsLongestLock => NoTileCovered && Tier != 9 && LongestLockNeedSats is not null;

    /// <summary>
    /// Back from Receive (spec 043 FR-007a): a fresh real mint at this amount and lock, quoted anew so DGB that arrived counts.
    /// </summary>
    public void TakeLockStep(long cents, int tier)
    {
        Start(trial: false);
        AmountCents = Math.Max(0, cents);
        SetTier(tier);
        Changed?.Invoke();
    }

    /// <summary>DGB for a small tile: whole coins, or millions to one decimal ("72.1M") from a million up.</summary>
    public static string CompactDgb(long sats, CultureInfo culture)
    {
        var whole = Math.Round(sats / 100_000_000m, MidpointRounding.AwayFromZero);
        return whole >= 1_000_000m
            ? (Math.Floor(whole / 100_000m) / 10m).ToString("0.#", culture) + "M"
            : whole.ToString("#,##0", culture);
    }

    /// <summary>
    /// DGB for the Lock step's figures row: whole coins from a million up, where hundredths say nothing and the digits would not
    /// fit a phone's column (spec 042). Review shows the exact figure.
    /// </summary>
    public static string FigureDgb(long sats, CultureInfo culture)
    {
        var dgb = sats / 100_000_000m;
        return (dgb >= 1_000_000m ? Math.Floor(dgb).ToString("#,##0", culture) : dgb.ToString("#,##0.##", culture)) + " DGB";
    }

    public static (int Count, string Unit) Length(LockTier tier) => tier.LockBlocks switch
    {
        <= 240 => (1, "hour"),
        < 2_102_400 => ((int)Math.Round(tier.LockBlocks * 15.0 / 86_400), "day"),
        _ => ((int)Math.Round(tier.LockBlocks * 15.0 / 31_536_000), "year"),
    };

    /// <summary>The culture amounts in messages are written in (the page sets the app's).</summary>
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>The real mint (spec 040 IDdMintDisplay): never the guide's sample.</summary>
    public bool IsDemo => false;

    public string Dgb(long sats) => (sats / 100_000_000m).ToString("#,##0.##", Culture) + " DGB";

    public string Usd(long cents) => "$" + (cents / 100m).ToString("#,##0.00", Culture);

    // ---------- Spec 044: DGB on its way ----------

    /// <summary>DGB received but without a confirmation yet; null until read. Never counted as DGB available (FR-004).</summary>
    public long? ArrivingSats { get; private set; }

    /// <summary>When DGB on its way was first seen in this visit; null when none is (FR-002a).</summary>
    public DateTimeOffset? ArrivingSince { get; private set; }

    /// <summary>How long arriving DGB may wait before the notice suggests checking the payment.</summary>
    public static readonly TimeSpan SlowArrival = TimeSpan.FromMinutes(10);

    /// <summary>"This is taking longer than usual" (FR-002a).</summary>
    public bool TakesLong => ArrivingSince is { } since && _now() - since >= SlowArrival;

    /// <summary>"Your DGB is confirmed — you can mint now" (FR-005a): the first quote after DGB on its way was seen covers.</summary>
    public bool JustConfirmed { get; private set; }

    /// <summary>DGB was seen on its way; kept until the quote after it is in, so the notice doesn't fall back to the full shortfall.</summary>
    private bool _sawArriving;

    /// <summary>The confirmed balance read when the last quote was taken (research R3).</summary>
    private long? _confirmedAtQuote;

    /// <summary>
    /// How DGB on its way stands against the picked lock (research R4). None when the quote covers, there is none, nothing is on
    /// its way, or DGB held by a mint in progress already explains the shortfall.
    /// </summary>
    public DdArrivalState ArrivalState =>
        Quote is { FundsCover: false, ShortfallSats: > 0 } q && q.HeldSats < q.ShortfallSats && ArrivingSats is > 0 and var arriving
            ? (arriving >= q.ShortfallSats ? DdArrivalState.Covers : DdArrivalState.Partly)
            : DdArrivalState.None;

    /// <summary>What is still missing once the DGB on its way confirms; only when it isn't enough.</summary>
    public long? RemainingShortfallSats => ArrivalState == DdArrivalState.Partly && Quote is { } q && ArrivingSats is long arriving
        ? q.ShortfallSats - arriving
        : null;

    /// <summary>
    /// A lock tile short by spec 043's test that the DGB on its way would cover: it says "Arriving", never "Covered" (FR-004a).
    /// The picked tile goes by its quote, the others by their estimate plus the last quote's fee.
    /// </summary>
    public bool ArrivingCovers(LockTier tier)
    {
        if (Trial || AvailableSats is not long avail || ArrivingSats is not (> 0 and var arriving)) return false;
        if (Quote is { } q && q.Tier == tier.Index)
            return !q.FundsCover && q.HeldSats < q.ShortfallSats && arriving >= q.ShortfallSats;
        return EstimateShort(tier) && EstimateCollateralSats(tier) is long sats && _base is { } b
            && sats + b.FeeSats <= avail + arriving;
    }

    /// <summary>
    /// Why the Lock step's Next is disabled, under the button: "Needs more DGB for this lock", or, while enough DGB is on its way,
    /// that it waits for a confirmation, so it agrees with the notice above (spec 044). Null when Next isn't held back by DGB.
    /// </summary>
    public string? LockNextReasonKey => Quote is { FundsCover: false } && !Quoting
        ? ArrivalState == DdArrivalState.Covers ? "dd.mint.lock.nextWaiting" : "dd.mint.lock.nextReason"
        : null;

    /// <summary>The person left the Amount or Lock step (or the screen): this visit's notices and clock end (FR-002a, FR-005a).</summary>
    public void LeaveStep()
    {
        JustConfirmed = false;
        _sawArriving = false;
        ArrivingSince = null;
        Changed?.Invoke();
    }

    private void ForgetArrival()
    {
        JustConfirmed = false;
        _sawArriving = false;
        ArrivingSince = null;
        _confirmedAtQuote = null;
    }

    private void SetArriving(long sats)
    {
        ArrivingSats = sats;
        if (sats > 0)
        {
            _sawArriving = true;
            ArrivingSince ??= _now();
        }
        else ArrivingSince = null;
    }

    /// <summary>How often the Mint screen looks for DGB on its way while it is short (FR-005).</summary>
    public static readonly TimeSpan ArrivalCheck = TimeSpan.FromSeconds(15);

    private CancellationTokenSource? _arrivalLoop;

    /// <summary>True while the screen looks for DGB on its way.</summary>
    public bool WatchingArrival => _arrivalLoop is not null;

    /// <summary>
    /// One check (research R3): read confirmed DGB and DGB on its way. Once the confirmed balance is higher than when the last
    /// quote was taken, quote again (a fresh price) and say so if it now covers. True when it quoted again.
    /// </summary>
    public async Task<bool> ArrivalTickAsync(CancellationToken ct = default)
    {
        if (_incoming is null) return false;
        if (Quote is { FundsCover: true } && !_sawArriving) { StopArrivalWatch(); return false; }
        var gen = _walletGen;
        long? confirmed, arriving;
        try { confirmed = await _available(); }
        catch { confirmed = null; }
        try { arriving = await _incoming(); }
        catch { arriving = null; }
        if (gen != _walletGen || ct.IsCancellationRequested) return false;

        var quoted = false;
        if (confirmed is long now && _confirmedAtQuote is long before && now > before && !Quoting && AmountInRange)
        {
            // Keep the arriving figure until the fresh quote is in: the notice stays on "waiting", not the full shortfall.
            _availableFromQuote = false;
            await QuoteAsync();
            if (gen != _walletGen) return true;
            if (_sawArriving && Quote is { FundsCover: true }) JustConfirmed = true;
            _sawArriving = false;
            quoted = true;
        }
        else if (_confirmedAtQuote is null && confirmed is not null && Quote is not null)
            _confirmedAtQuote = confirmed; // the quote couldn't read it: start from now

        if (arriving is long a) SetArriving(a); // a failed read keeps what was known
        if (Quote is { FundsCover: true }) StopArrivalWatch();
        Changed?.Invoke();
        return quoted;
    }

    /// <summary>
    /// Look for DGB on its way now and every <see cref="ArrivalCheck"/> while the page shows a shortfall or arriving DGB on the
    /// Amount or Lock step (FR-005). Stops once the quote covers, and on <see cref="StopArrivalWatch"/>.
    /// </summary>
    public void WatchArrival()
    {
        if (_incoming is null || _arrivalLoop is not null) return;
        var cts = _arrivalLoop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(ArrivalCheck);
            try
            {
                do await ArrivalTickAsync(cts.Token);
                while (_arrivalLoop == cts && await timer.WaitForNextTickAsync(cts.Token));
            }
            catch (OperationCanceledException) { }
        });
    }

    public void StopArrivalWatch()
    {
        if (_arrivalLoop is not { } cts) return;
        _arrivalLoop = null;
        cts.Cancel();
        cts.Dispose();
    }

    public void Dispose()
    {
        StopTipWatch();
        StopOracleWatch();
        StopArrivalWatch();
    }
}

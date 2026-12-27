# Process Flows

## For Users (Plain Language)

### Creating a New Wallet
1. Open the app → tap **"Create New Wallet"**
2. The app generates 24 secret words (your recovery phrase)
3. **Write them down on paper** — this is your backup
4. Confirm 3 random words to prove you wrote them down
5. Set a 6-digit PIN to lock/unlock the app
6. Done! Your wallet is ready to receive DigiByte

### Receiving DigiByte
1. Open the app → tap **"Receive"**
2. Show the QR code to the sender, or copy the address. To ask for an amount by chat or email, set the amount and tap **Copy payment link**: the link opens Send for someone with this wallet, or shows the address and amount to anyone else
3. Choose **Legacy** (D...) or **SegWit** (dgb1...) format
4. Wait for the sender to send — it confirms in ~15 seconds

### Requesting a Payment
1. Tap **Request** in the menu. A keypad opens: type the amount, in DGB or in your own currency (tap the switch), or type nothing for "any amount". **Add a note** adds a label and a message
2. Tap **Request**. The request gets an address of its own (your Receive address doesn't change) and shows its QR code and links: **Copy payment link**, **Share**, **Copy digibyte: link**, **Download QR**
3. Show the QR code or send the link. The request shows where it stands: **Waiting**, **Payment arriving** (seen on the network, not yet confirmed), **Partly paid**, **Paid** or **Overpaid**
4. When it's paid while you're looking at it, a full-screen **Paid!** card appears and the phone vibrates. Elsewhere in the wallet you get a message you can tap; with the wallet in the background, a notification (if you allowed them). If the wallet locked meanwhile, the lock screen says **Request paid**, and after unlocking you get one "paid since you were last here" message. The **Request** tab shows a count of paid requests you haven't opened
5. In your own currency, the DGB amount is fixed at today's price for 15 minutes, with a countdown. After that the request expires and **Renew at today's price** makes a new one (for only what's still owed, if part was paid). The link tells the payer until when the price holds
6. **Your requests** lists them all with filters (Open, Paid, Expired, All). Open one to **Cancel request** (money sent later still reaches you) or **Remove** it from the list (money already received stays in your wallet and Activity)

Notifications never show the address. The amount and label appear in them only if you turn on **Settings → Show amount and label in notifications**.

### Sending DigiByte
1. Tap **"Send"** → enter the recipient's address (or paste or scan a code, or pick a contact). On a computer, **Paste / Scan** in the menu takes a copied address, a payment link, a screenshot of a QR code, or a QR code shown in another tab
2. Enter the amount (tap the currency badge to switch between USD and DGB)
3. Tap **"Review Transaction"** → confirm the details
4. The app builds and signs the transaction in your browser, then broadcasts it
5. Green checkmark = sent!

### Importing from Another Wallet (Private Key)
1. Export your private key from the old wallet (starts with K, L, or 5)
2. Open our app → **"Recover Existing Wallet"** → **"Private Key"** tab
3. Paste the key (or scan its QR code)
4. Set a PIN → the app imports the key and shows your address + history

### Forgot Your PIN
1. On the unlock screen, tap **"Forgot PIN?"**
2. Choose **"Reset PIN with recovery phrase"**
3. Enter your 24 words → set a new PIN → you're back in

### Exporting Your Transactions for Bookkeeping
1. Open **Activity** → tap **Export CSV** (for DigiDollar, use **Export CSV** on the DigiDollar screen)
2. Choose **Everything**, **What the list shows**, or a **date range** (this month, last month, this year, or your own dates)
3. Tap **Export**: the file is saved, or offered to share on a phone. Each row has the date and time zone, the signed amount,
   the network fee, the value in your currency on that day, the contact name and the transaction ID
4. If the wallet can't read your whole history from the network, nothing is saved: try again when you're back online

### A Restored Wallet Looks Empty, or a Payment Is Missing
The wallet looks 20 addresses past the last one that was paid. If the same recovery phrase or account key also hands out
addresses somewhere else (a shop, a deposit page that gives every order its own address), a payment can sit further along.
1. On Home, an empty wallet that was restored or added as watch-only shows **"Expecting funds in this wallet?"** → tap
   **Search further** (or open **More → Settings → Recovery Tools → Current Wallet — Missing Payments**)
2. Choose how many addresses to search, counted from the first one (up to 5,000) → **Search**
3. Watch the progress, or **Cancel**: what was found so far is kept. Keep the page open: the wallet stays unlocked
   while the search runs
4. Anything found joins your balance. Nothing has to be moved, and it can be spent like any other funds

Good to know: the search asks the public block explorer about each address, whichever source your wallet normally uses.
Addresses the search adds stay in the wallet: a search cannot be undone, short of removing the wallet from the device
and restoring it. Addresses that were unpaid during the search are not watched afterwards, so search again if you
expect a later payment to one of them.

---

## Blockchain Backend Flows

### Read Operations (Balance, UTXOs, Tx History, Fees, Block Height)
```
Esplora (digiexplorer.info)
  ↓ failed? (2-min cooldown)
Own Pruned Node (Railway, scantxoutset)
  ↓ failed?
Development → Mock (fake demo data)
Production  → Error (InvalidOperationException)
```

### Write Operations (Broadcast Transaction)
```
Own Pruned Node (sendrawtransaction — most reliable)
  ↓ failed?
Esplora (digiexplorer.info, POST /tx)
  ↓ failed?
Error — "Broadcast failed on all backends"
```
Broadcast **never** falls back to mock, even in development.

### Balance and history refresh (spec 023)
```
GetBalanceAsync / GetTransactionHistoryAsync (they share one refresh cycle)
  → gateway answering history? → one pass over the gateway record (history only)
  → change-only sync on and summaries available?
      1. one summary per watched address (reused if read in the last 30 s, e.g. by discovery); any failure fails the balance
      2. balance = Σ confirmed, pending = Σ (pending received − pending spent)
      3. history pages only for addresses whose summary changed (newest page, then older until a saved one); merge by txid
      4. confirmations from each block height and one tip read; save history, then the summaries of addresses that merged
      5. first history result of the unlock → background full re-read (2 at a time, waits for foreground refreshes)
  → otherwise: every address's balance and full history, as before
      tiered refresh (spec 024): step 1 reads only the hot addresses (30 s reuse) and a time-proportional share of the oldest cold
      ones (5 min reuse); unlock, a send and a user-started refresh (Home button or pull, Activity pull) read every address
After a send: Fallback cache invalidated (in-flight reads included) + summary snapshot dropped + page snapshot cleared by wallet id
Send, batch send, consolidate (spec 024): coins read fresh from addresses whose summary (< 5 min old) shows funds or pending,
  then the rest if those can't cover the amount + 0.01 DGB; no such summaries → every address, as before
```

### Light-client gateway flows (optional)

**Read (balance, history).** With the gateway ready and answering: sync headers from the checkpoint and check them (and, every two minutes, compare them with
a public explorer) -> refresh the wallet record from the last synced height minus 6, sending the wallet's addresses and its unspent outpoints in requests of at
most 100 -> match every returned transaction to the wallet's own header at its height -> rebuild the part of the record that changed -> answer from the
record. Any step that cannot be completed correctly makes the gateway decline and the next source answer.

**Send.** The explorers or node carry the send as before. When the gateway carries it, it relays to at least 4 peers and reports accepted, rejected (with
the reason) or no response (sent, not yet confirmed by peers). In every case the wallet records the send at once: its inputs leave the available list and
its change is spendable immediately while shown as pending.

**Restore.** Optional date -> birth height estimate (a day early) -> scan the blocks since then in chunks, extending the set of addresses by the gap limit and
re-reading earlier chunks for newly used addresses -> progress saved after each chunk -> one incremental refresh builds the wallet record. A history older
than the gateway keeps is restored through the explorers, with a message.

### Regtest Mode
```
Own Node (only backend available)
  ↓ failed?
Development → Mock
Production  → Error
```
No public explorers exist for regtest.

### What Each Operation Needs

| Operation | Blockchain Calls? | Mock (Dev)? | Mock (Prod)? |
|-----------|-------------------|-------------|-------------|
| Create wallet | None (local) | N/A | N/A |
| Generate address | None (local) | N/A | N/A |
| Get balance | Read chain | Yes (fallback) | No (throws) |
| Get UTXOs | Read chain | Yes (fallback) | No (throws) |
| Build & sign tx | None (local, NBitcoin) | N/A | N/A |
| Broadcast tx | Write chain | No (throws) | No (throws) |
| Tx history | Read chain | Yes (fallback) | No (throws) |
| Fee estimation | Read chain | Yes (fallback) | No (throws) |
| Price (fiat) | CoinGecko direct | Falls back to 0 | Falls back to 0 |

---

## For Developers (Technical)

### Wallet Creation Flow
```
User clicks "Create"
  → MnemonicGenerator.Generate() creates 24 BIP39 words
  → User confirms 3 random words
  → User sets 6-digit PIN
  → ICryptoService.EncryptAsync(mnemonic, pin) → AES-256-GCM
  → WalletKeyStore.StoreSeedAsync(walletId, encryptedSeed)
  → HdKeyDerivation(mnemonic, network) → m/84'/20'/0'/0/0
  → Redirect to Home dashboard
```

### Send Transaction Flow
```
User enters address + amount
  → AddressValidator.IsValid(address) across all networks
  → User taps "Review" → Confirm modal
  → User slides "Slide to send"
  → WalletService.SendAsync():
    1. Collect all HD addresses (20 receiving + 10 change)
    2. Fetch UTXOs via IBlockchainService.GetUtxosAsync()
    3. Match UTXOs to HD-derived private keys
    4. NBitcoin TransactionBuilder: build + sign tx
    5. IBlockchainService.BroadcastTransactionAsync(rawTx)
    6. TransactionTracker.RecordSendAsync() → save to IndexedDB
    7. Return txid → success animation
```

### WIF Import Flow
```
User pastes WIF key
  → PrivateKeyImporter.IsValidWif(wif) validates format
  → PrivateKeyImporter.DetectNetwork(wif) → mainnet/testnet/regtest
  → User sets PIN
  → ICryptoService.EncryptAsync(wif, pin) → AES-256-GCM
  → WalletKeyStore stores encrypted WIF
  → WalletInfo.WalletType = "privatekey", WifNetwork = detected
  → Single key stored in memory (no HD derivation)
  → Both Legacy + SegWit addresses scanned for balance
```

### PIN Reset Flow
```
User enters seed phrase on Unlock page
  → MnemonicGenerator.IsValid(seedPhrase) validates
  → User sets new PIN
  → WalletService.ResetPinAsync(walletId, seedPhrase, newPin):
    1. Re-encrypt seed with new PIN
    2. Overwrite in WalletKeyStore
  → Auto-unlock with new PIN
```

### Blockchain Data Flow
```
Balance/UTXO/History Request (reads):
  FallbackBlockchainService.TryRead()
    → Esplora (digiexplorer.info)                [2-min cooldown on failure]
    → Own pruned node (scantxoutset)             [last resort for reads]
    → Development: MockBlockchainService (demo data)
    → Production: InvalidOperationException

Transaction Broadcast (writes):
  FallbackBlockchainService.BroadcastTransactionAsync(rawTx)
    → Own node first (sendrawtransaction — most reliable)
    → Esplora (POST /tx)
    → Error — "Broadcast failed on all backends"
    → NEVER falls back to mock, even in development
```

---

## Per-Page Technical Flows

### Welcome (`/welcome`)
```
App start
  → AuthGuard: WalletExists?
    → No  → render Welcome page
    → Yes → redirect /unlock
  → User taps "Create New Wallet" → navigate /create-wallet
  → User taps "Recover"           → navigate /recover-wallet
  → Footer links: /help, /about, /roadmap, /analytics, /deployment
```
No services called. Pure navigation page.

### CreateWallet (`/create-wallet`)
```
Step 1 — Generate Mnemonic:
  OnInitialized()
    → MnemonicGenerator.Generate() → 24 BIP39 words
    → Display words in numbered 3-column grid
    → Warning: "Write these down on paper"
  User taps "I've Written It Down" → GoToConfirm()

Step 2 — Confirm 3 Random Words:
  → Pick 3 random indices from 24 words
  → For each: show "Word #X?" → user types answer
  → VerifyWord() checks match (case-insensitive)
  → All 3 correct → GoToSetPin()

Step 3 — Set PIN:
  → PinInput component (6 digits, masked)
  → User enters PIN → enters again to confirm
  → PINs must match
  → CreateWalletAsync():
    1. ICryptoService.EncryptAsync(mnemonic, pin) → AES-256-GCM ciphertext
    2. WalletKeyStore.StoreSeedAsync(walletId, encryptedSeed)
    3. HdKeyDerivation(mnemonic, network) → m/84'/20'/0'/0/0
    4. AppState.IsUnlocked = true
    5. Navigate to / (Home)
```

### RecoverWallet (`/recover-wallet`)
```
Tab 1 — Seed Phrase:
  Input modes (toggle):
    "Paste All" — masked textarea (CSS -webkit-text-security: disc)
      → Accepts space/comma/newline-separated words
      → Word counter shows "N / 12" or "N / 24"
    "Word by Word" — 3-column numbered grid of individual inputs
      → BIP39 auto-suggest dropdown (up to 6 prefix matches)
      → Keyboard navigation: Arrow Up/Down, Enter/Tab to accept, Escape to dismiss
      → Privacy mode: suggestions show first 2 chars + dots when hidden
      → Red border validation for non-BIP39 words (binary search)
      → Multi-word paste auto-splits across fields (space/comma/newline/tab)
      → Auto-expands to 24 words if >12 pasted
      → 12/24 word count toggle buttons
  Show/hide toggle (eye icon):
    → Textarea: CSS text-security mask ↔ plain text
    → Word inputs: type="password" ↔ type="text"
  Mode switch transfers data between Paste All ↔ Word by Word
  → ValidateMnemonic(): check word count, BIP39 checksum
  → Valid → proceed to PIN step

Tab 2 — Private Key (WIF):
  → Password input for WIF (starts with K, L, or 5)
  → QR scanner button → OnQrScanned()
  → ValidateWif():
    1. PrivateKeyImporter.IsValidWif(wif)
    2. PrivateKeyImporter.DetectNetwork(wif) → mainnet/testnet/regtest
    3. Generate address preview (Legacy + SegWit)
  → Valid → proceed to PIN step

PIN Step (same as CreateWallet Step 3):
  → RecoverAsync():
    1. Encrypt seed/WIF with PIN
    2. Store in WalletKeyStore
    3. WalletInfo.WalletType = "hd" or "privatekey"
    4. Navigate to / (Home)
```

### Unlock (`/unlock`)
```
Normal unlock:
  → PinInput (6 digits)
  → UnlockAsync():
    1. WalletService.UnlockAsync(pin)
    2. Decrypt seed/WIF from IndexedDB
    3. Derive keys into memory
    4. Success → navigate to /

Forgot PIN:
  → Expand "Forgot PIN?" section
  → Option 1: Reset PIN with recovery phrase
    1. Enter 24 words → VerifySeed() validates
    2. Set new PIN (6 digits, confirm)
    3. WalletService.ResetPinAsync(walletId, seed, newPin)
    4. Re-encrypt with new PIN → auto-unlock
  → Option 2: Delete wallet & start over
    1. Confirmation dialog ("This is permanent")
    2. WalletService.DeleteWalletAsync()
    3. Clear IndexedDB → navigate to /welcome
```

### Home (`/`)
```
OnInitializedAsync():
  → AuthGuard check (redirect if locked)
  → WalletSnapshotCache.LoadAsync(walletId) → saved balance + history shown at once
  → WalletService.GetBalanceAsync() → change-only sync or FallbackBlockchainService (see "Balance and history refresh")
    → main figure = confirmed DGB (and its fiat value); "Pending ±X DGB" line when the net pending amount is not zero
  → WalletService.GetTransactionsAsync() → recent tx list
  → ContactService.GetContactsAsync() → quick-send list
  → CoinGecko API → fiat price conversion

Pull-to-refresh (touch gesture):
  → OnTouchStart/Move/End()
  → Threshold reached → refresh balance + transactions

UI Sections:
  → Balance card (DGB + fiat) with network indicator
  → 5 action buttons: Send, Receive, Contacts, Scan, [advanced info]
  → Quick contacts horizontal scroll → SendToContact(addr) → /send?to=addr
  → Transaction list (Virtualize for infinite scroll)
  → OpenTxDetail(tx) → TransactionDetailModal

Confirmation poller (15-second timer):
  → Started after LoadTransactionsAsync() when any tx has Confirmations < 6
  → PollPendingConfirmationsAsync():
    1. Filter txs where Confirmations < 6
    2. For each: TransactionTracker.UpdateConfirmationsAsync(txId)
    3. Fetch current confirmation count from Esplora
    4. If count changed → update tx.Confirmations + persist to IndexedDB
    5. StateHasChanged() → ConfirmationBadge re-renders
  → Timer stops once all txs reach 6+ confirmations or page is disposed
```

### Send (`/send`)
```
Recipient entry:
  → Text input (address) or Select contact or Scan QR
  → QR scan → parse digibyte: URI (address, amount, label, message)
  → AddressValidator.IsValid(address) → validate across all networks

Amount entry:
  → Numeric input with DGB ↔ Fiat toggle (ToggleAmountMode)
  → Conversion display using CoinGecko rate
  → "Max" button → use full balance minus estimated fee

Fee selection (Advanced mode only):
  → Slow / Normal / Fast presets
  → Custom sat/vB input
  → FallbackBlockchainService.EstimateFeeAsync() for defaults

Review:
  → PreviewSend() → validate all fields
  → SpendingLimitService.CheckLimitAsync(walletId, sendAmount)
    → If hard block exceeded → set sendError, abort (no confirm modal)
    → If threshold warning → store spendingCheck for amber banner
  → Show confirmation modal
  → Modal shows: recipient, amount, fee, total
  → If spendingCheck.Warning → amber banner with limit message

Confirm:
  → ConfirmSend():
    1. WalletService.SendAsync(address, amount, feeRate):
       a. Collect all HD addresses (20 receiving + 10 change)
       b. FallbackBlockchainService.GetUtxosAsync(addresses) → explorer chain
       c. UtxoSelector picks UTXOs (largest-first)
       d. Match UTXOs to HD-derived private keys
       e. NBitcoin TransactionBuilder: build + sign
       f. FallbackBlockchainService.BroadcastTransactionAsync(rawHex) → node first
       g. TransactionTracker.RecordSendAsync() → IndexedDB
    2. Success → "Sent" card stays until Done, then /?refresh=1 (a website payment offers return or stay instead)
    3. Error → show error in modal
```

### Receive (`/receive`)
```
OnInitializedAsync():
  → Detect wallet type (HD vs WIF)
  → WalletService.GetReceiveAddressAsync(format)
  → GenerateQrCode(address) → QRCoder → Base64 PNG data URL

Address format toggle:
  → SetLegacy() / SetSegwit() → regenerate address + QR

Actions:
  → CopyAddress() → JS interop clipboard.writeText()
  → CopyPayLink() (amount set) → PaymentLink.Create(base, request) = {base}pay#digibyte:… (spec 030)
  → ShareAddress() → navigator.share() native API; with an amount set it shares the payment link
  → GenerateNewAddress() → HD only: increment address index

Layout (spec 030): the address block comes first in the markup. Phones show the QR code on top (CSS order); at
≥1024px the address and buttons lead and the QR code follows, smaller, captioned "Scan with your phone".

Your addresses (HD only, folded on every visit, spec 012):
  → "Your addresses (N)" row; first open derives the newest 10 via GetReceivingAddressesAsync(count, startIndex),
    "Show more" adds 10 at a time; ReceiveAddressList builds the entries (pure, in DigiByte.Wallet)
  → Choosing an entry changes only what the page shows (QR, copy, share, download); the amount and note stay, nothing is
    saved and NextReceivingIndex is not touched. Receive always opens on the newest address
  → Status per entry: Used · N / Unused / Status unknown, from the saved history (WalletSnapshotCache,
    cache:transactions:<walletId>) at once, then one background GetTransactionHistoryAsync; an answer that couldn't reach
    the chain (WalletService.LastHistoryIncomplete) or carries no wallet-address data replaces nothing, so a status is never
    turned into "unused" by an outage
  → A used address on show shows a short privacy notice under the QR code (never blocks copy or share)
  → Names: AddressLabelService (the same labels as the Activity page); the pencil per entry and the "Label this address"
    box edit the same name
  → "View activity" (used addresses only): writes pref:activityAddress:<walletId> and navigates to /transactions

WIF wallets: fixed Legacy + SegWit addresses (no "generate new", no list)
HD wallets: can generate unlimited addresses from derivation path

After a wider search has found addresses far along (spec 027):
  → GenerateNewAddress() hands out the index after the highest found one, and records it as a watched address
  → "Your addresses" lists WalletService.GetListedReceiveIndexes(): the run from the first address plus the watched
    addresses up to the one on show, not every index in between. Paging is by position in that list

Write NFC tag (spec 047, NfcTagSheet; https or localhost only, not for shared wallets or DigiDollar):
  → Details: optional amount (DGB or own currency, stored as fixed DGB) and public name
  → Single-key wallet: warning that the tag shows the whole balance and history → I understand
  → NfcTagService.PrepareAsync: the unfinished tag's address, or a new one; saved and labelled before Review
  → Review → Write (Chrome on Android) → hold the tag → written → read back → Tag ready → Write another copy / Lock tag
             other browsers: Copy payment link + steps for a tag-writing app
  → Checked or copied: the draft ends. Cancelled or failed: the next try uses the same address
  → "Your addresses" also lists tag addresses, which are past the one on show, with "Write tag again"
```

### Request a payment (`/payments`, spec 036)
```
OnInitializedAsync():
  → locked? return (AuthGuard sends to /unlock)
  → PaymentRequestService.GetAllAsync(walletId, wallet addresses)   per wallet: payment_requests:{walletId}
      first load moves this wallet's old device-wide requests (payment_requests) over, as Not tracked
  → PriceQuoteService.GetAsync() in the background (price + fetched-at; null = currency option off)

Keypad (RequestKeypad, rules in RequestKeypadEntry) → Request:
  → in DGB:       PaymentRequestService.CreateAsync(walletId, NewRequest(amount, label, message))
  → in currency:  PriceQuoteService.GetAsync(fresh) → NewRequest(FiatAmount, Quote)
                  AmountDgb = RequestAmounts.ToDgb(fiat, price)   ExpiresAt = CreatedAt + 15 min
  CreateAsync → IRequestAddressSource.HandOutRequestAddressAsync()   (WalletService)
      same gate, discovery wait and 20-unused limit as Receive's new address; never moves NextReceivingIndex,
      raises WalletInfo.HandedOutTop; ReceiveScanSet.NextNewIndex = max(shown+1, Anchor, HandedOutTop+1)
      single-key wallet → CreateUntrackedAsync on its one address (Not tracked)
      label → AddressLabelService (Activity, details and CSV show it)

RequestWatcher (app-wide, started at app load for the last watched wallet; no unlock needed):
  → every 3 s the request on screen, every 30 s (60 s hidden) the live ones, and any request whose address
    WalletService.TransactionsChanged names
  → IBlockchainService.GetAddressTransactionsAsync(address)   only the address is sent
  → RequestStatusCalculator.Compute(request, txs, now)   recomputed from scratch: a dropped tx stops counting
  → RequestAnnouncementRule.Decide(request, view, firstCheckSinceStart)
      locked: LockNotice / LockedNotification (once, LockNotifiedAt) — not the announcement
      first check after start, unlock or switch: AwaySummary
      else Overlay (request on screen) / Toast / SystemNotification (hidden)
    PaidAnnouncedAt is re-read from storage before announcing, so one tab announces
  → PaymentRequestService.ApplyAsync; WalletService.SetExtraHotAddresses(open requests' addresses)

RequestAnnouncer: toast with a tap action, request-notify.js (Notification API; no push), summary toast
RequestAttentionState: the Request tab count (paid, not opened)
Unlock: "Request paid" notice from RequestWatcher.PaidUnopened

Links: a currency request's digibyte: link adds fiat, currency and expires (PriceLockFields), read as a group;
       ScanRouter / ScanHandOff / PaymentHandoff carry them; Send and /pay show "Price held until …"
```

### Recovery — Missing Payments (`/recovery`, spec 027)
```
Which receive addresses a wallet checks (ReceiveScanSet, pure, in DigiByte.Wallet):
  → a base run from the first address: max(20, UsedReceivingCount, ReceiveBaseFloor, address on show + 1)
  → watched indexes beyond it (WalletInfo.WatchedReceiveIndexes): found paid by a search, or handed out since
  → a tail: the 20 indexes after the highest paid watched index
  → With nothing watched this is the range the wallet always checked

Home offer (SearchFurtherOffer, SearchOfferRule):
  → shown in Home's plain empty state when the wallet is hd or xpub, was not created on this device
    (walletOrigin:<walletId>), a completed load recorded it as empty (FirstReceiveState.Empty) and the offer is
    unanswered (searchOffer:<walletId>)
  → "Search further" → /recovery?search=receive (focus on the count field); "Dismiss" → never shown again
  → answered as "searched" only when a search finishes

Search (WalletService.SearchReceiveAddressesAsync(upTo)):
  → upTo is a count from the first address, 1 to 5,000; default = 500 past what is already covered
  → control address first (a key made and thrown away): reported used → Untrusted, nothing changed;
    lookup failed → Failed, nothing checked
  → every index below upTo that is not in the base run and not already a paid watched index, in batches of 20,
    10 lookups in flight, straight to IBlockchainService.HasAddressHistoryAsync (the public explorer chain,
    not the history sync and not the gateway)
  → per batch with finds: each find is asked for a second time, then a fresh control address is looked up
    (the explorers fail over per lookup, so the first control vouches for one answer only); a find that does not
    repeat is dropped, a control reported used ends the search as Failed with the batch not applied
  → then: FirstReceiveStore → History (so found funds are never celebrated as a first payment),
    then the indexes become paid watched entries and the wallet record is saved; progress is reported
  → Cancel and wallet lock are honoured between batches → Cancelled; a failed lookup → Failed; both report the
    count covered and keep what was found. Only Finished raises WalletInfo.ReceiveSearchedTo
  → one search per wallet at a time; leaving the page cancels it
  → while it runs, each batch resets AppState's inactivity lock (a full search takes minutes); lock-on-hide still
    applies and ends it
  → the address on show moves one at a time per wallet (a new address, a Digi-ID sweep), so two overlapping moves
    whose saves fail cannot leave it unrecorded

After a find:
  → balance, history and sending read the checked set, so found funds are spendable with nothing to sweep
  → each unlock, after the usual search: every unpaid watched index is looked up, then a walk from the highest paid
    one until 20 in a row are unused (capped at 500 lookups; if the cap is hit nothing from that pass is applied)
  → a paid mark is never removed. There is no undo other than removing and restoring the wallet
```

### Contacts (`/contacts`)
```
OnInitializedAsync():
  → Check query param ?add=ADDRESS (pre-fill from TransactionDetailModal)
  → ContactService.GetContactsAsync() → load all

Search:
  → SearchContacts(query) → filter by name or address substring

Add/Edit:
  → ShowAddForm() or EditContact(contact)
  → Name (required), Address (required + validated), Notes (optional)
  → QR scanner for address field
  → SaveContact() → ContactService.AddAsync() or UpdateAsync()

Actions per contact:
  → SendToContact() → navigate /send?to=address
  → EditContact() → pre-fill form
  → DeleteContact() → confirm → ContactService.DeleteAsync()
```

### Export transaction history (Activity and DigiDollar, spec 031)
```
Export CSV (Activity → DGB, DigiDollar screen → DD) → ExportCsvSheet
  → choose: Everything | What the list shows (DGB) | Date range (This month, Last month, This year, Custom)
  → Export: TransactionExportService.ExportAsync(request, env)
      wallet locked                         → "Unlock your wallet to export"        (no file)
      read the complete history (strict, progress + Cancel after 1 s)
        any address/page fails              → "Couldn't read your full history…" + Try again (no file)
      map to rows (local time + offset, signed amount, DGB fee, names, labels)
      filter by the choice (local dates, Activity's own filter rules)
        nothing matches                     → "Nothing to export for this choice" (no file)
      one daily-price request: GET /api/price/range?currency&asset&from-1&to+1
        unavailable / some days missing     → those Price/Value cells empty, counted in the message
      write CSV (BOM, header line 1, newest first, separator per device region, formula-safe text)
  → saveCsvFile: share sheet on phones, download elsewhere
  → toast "Exported N transactions." (or "…M have no {currency} value")
```

### Payments (`/payments`)
```
Create payment request:
  → ShowCreateForm()
  → Fields: Amount (optional), Label, Message
  → CreateRequest():
    1. WalletService.GetReceiveAddressAsync()
    2. Build BIP21 URI: digibyte:ADDRESS?amount=X&label=Y&message=Z
    3. PaymentRequestService.SaveAsync(request)
    4. GenerateQr(uri) → QRCoder PNG

View request:
  → Request details and buttons first; QR code under them (smaller on wide screens, spec 030)
  → URI display (monospace)
  → CopyPayLink() → PaymentLink.Create(base, request) = {base}pay#digibyte:… → clipboard
  → ShareUri() → navigator.share() with the payment link; falls back to copying it
  → CopyUri() → the digibyte: request itself (for other wallets) → clipboard

History:
  → List of past payment requests with label, amount, date
  → Click to expand/view QR
```

### Scan panel — paste, drop or scan (`QrScannerModal`, spec 030)
```
Every scan button (the menu's middle button and 10 pages) opens QrScannerModal:
  → qrScanner.deviceFacts(): pointer type, camera present, screen sharing and clipboard support (no prompt)
  → ScanInputMode.Decide(facts, remembered): remembered choice (localStorage dgb-scan-mode) wins; else paste first
    on a mouse/trackpad or no-camera device, camera first on a touch device
  → Paste view: field (Enter or paste submits), Paste from clipboard, picture paste and drag-and-drop, Upload image,
    Scan from screen (where getDisplayMedia exists), Use camera
  → Camera view: as before, plus Paste instead
  → Menu and Send, where the browser can read NFC (spec 047): Tap a tag → the camera stops → digiNfc.read → hold the tag
    → its text goes through HandOffAsync like a code. Reading stops on a tag, closing, leaving or a hidden page

Pictures and screen frames are read in qrscanner.js (jsQR); only the decoded text reaches .NET.
Scan from screen samples ~4 frames/s and stops on a code, Stop, close, leaving, the browser's own Stop, or 60 s.

HandOffAsync(raw) acts on ScanHandOff.Decide (tested):
  → PastedCode.Clean (white space, one pair of quotes, ≤ 8,192 chars)
  → Menu and Send (spec 047): {MerchantDashboardUrl}/pay/store/{id} → "Open {host}?" → a new tab
                             a payment for another DigiByte network → refused, nothing filled in
                             from a tag: a secret or unknown text is refused and never shown
  → Menu only: PastedCode.LooksSecret → clear the field, "cleared and not used", nothing routed
  → Menu only: text ScanRouter cannot open stays in the field with a message
  → Other pages: this wallet's own payment link → its digibyte: request without label/message (FR-011a)
  → qrScanner.announce("Code found. Opening…") in a live region that outlives the panel
  → OnScanned(value) → the page's own handler; the menu routes it with ScanRouter, except a personal-wallet
    payment link, which goes to Send through PaymentHandoff (/send?link=N, N only a counter)
```

### Payment link (`/pay`, spec 030)
```
Link: {base}pay#digibyte:ADDRESS?amount=X&label=Y&message=Z (the request is after #: never sent to the host)
Installed app: web+digibyte: links open /pay#%s (manifest protocol_handlers)

OnInitializedAsync() (no AuthGuard), and again on every # change:
  → PaymentLink.TryRead(fragment, base, network): own host/port/path only; address valid for the network;
    0 < amount < 21,000,000,000, ≤ 8 decimals, point only; label/message ≤ 256 chars, control characters removed
  → Invalid → "Not a valid payment link", nothing filled in
  → No wallet on the device → read-only page: amount, address, note, QR code, Copy address/amount, Set up this wallet,
    and Copy payment link for a wallet installed on the same phone (an iPhone opens tapped links in the browser)
  → Wallet → PaymentHandoff.Set(link) (memory only) → /send, or /unlock?returnUrl=%2Fsend when locked
     → Send.OnInitializedAsync takes the hand-off before reading its query; the note never reaches the memo
```

### Identity — Digi-ID (`/identity`)
```
How it works (info section):
  1. Website shows Digi-ID QR code
  2. Scan with wallet
  3. Wallet signs challenge → sends to website

Scan flow:
  → ScanDigiId() → open QrScannerModal
  → OnQrScanned(result):
    1. Parse digiid:// URI
    2. Extract domain, callback URL, nonce
    3. Show confirmation popup (domain + security warning if HTTP)

Approve:
  → ConfirmAuthAsync():
    1. Derive Digi-ID key: m/13'/siteIndex'/0'/0
    2. Sign challenge message with derived key
       (the API proxy derives the callback URL from the signed URI, verifies the signature, refuses http,
        redirects and private addresses, and answers refusals with {"source":"proxy","reason":...})
    3. POST signature to callback URL
    4. Success → show "Authenticated with {domain}"
    5. Prepend entry (domain, address, UTC timestamp) to history list
    6. Trim to 50 entries → SaveAsync("digiid_login_history") → IndexedDB
    7. Error → show error message + "Try Again" button

Login history:
  → OnInitializedAsync() → LoadHistoryAsync():
    1. Storage.GetAsync("digiid_login_history") → deserialize JSON
    2. Render entries: domain, truncated address (dgb1abc…xyz), relative time
  → ClearHistoryAsync():
    1. Clear list in memory
    2. Storage.RemoveAsync("digiid_login_history")

Manual entry:
  → Paste digiid:// URI → press Sign → same flow as scan

Address warning (every place a Digi-ID address is shown in full or can be copied):
  → DigiIdAddressWarning: "identity address, not watched by the wallet, never use it to receive payments",
    with a link to /identity#recover-funds. Shown under the signing address (approval panel), under
    "Address used" (success panel), in the login detail dialog, and in Help. The shortened address in a
    history row is exempt: tapping the row opens the dialog, which carries the warning.
```

#### Recover funds (`/identity#recover-funds`)

A Digi-ID address is a real DigiByte address that the wallet never watches. If someone sends DGB to one, the
funds are not lost, since the key comes from the seed, but they are invisible. This section finds and moves them.
It needs an unlocked wallet made from a seed phrase (watch-only and single-key wallets have no Digi-ID addresses).

```
Sites to check: login history (digiid_login_history) + websites the user types in
  → DigiIdDomain.Normalize(): same host string a login signs with (lowercase, no scheme/port/path)
  → the address is derived from the site with THIS wallet; the address saved in the history is never trusted

Check (ScanDigiIdFundsAsync):
  → one GetVerifiedUtxosAsync request PER ADDRESS (4 at a time), never batched:
    an explorer must not learn that two sites belong to the same person
  → a lookup that fails is "Could not check" (with Retry), never "nothing found"
  → confirmed and pending are shown; only confirmed can be swept
  → outputs the address's own standard script does not describe (a token, say) are left untouched
    and reported as "other outputs left untouched"

Sweep (PlanDigiIdSweepAsync → review → ExecuteDigiIdSweepAsync):
  → plan: re-check each address, estimate the fee (Legacy inputs, never below 100 sat/vB),
    drop addresses whose net would be under 0.0001 DGB, give each remaining address its OWN fresh
    receive address; nothing is saved or sent, so Cancel leaves the wallet as it was
  → at most 18 to 19 addresses per confirmation: the highest destination plus one is saved as the next
    receive index, and must stay inside the 20 unused addresses a restore from seed can reach
    (the address the Receive page already shows is one of those 20)
  → confirm once: save the new receive index first (if that fails, nothing is sent), then for each
    address in turn: record "Sending" (this blocks a second sweep of it), re-check, sign with the site key,
    broadcast ONE transaction for that address alone, record "Pending" and add it to the history
  → one address failing does not stop the others; its funds stay on the Digi-ID address
  → if the wallet locks part way, nothing more is sent and the rest are recorded "Failed: wallet locked"

Status (GetDigiIdSweepsAsync, RefreshDigiIdSweepsAsync):
  → records are saved per wallet (digiid_sweeps_{walletId}) and hold no key; the list shows at once on
    open, then is refreshed in the background, on the Refresh button, and about every 30 seconds
    while the section is open and a sweep is pending (never while the page is closed)
  → Pending → Confirmed at one confirmation; Pending → Failed if the network does not know it for 10 minutes;
    a sweep interrupted before sending, with the funds still there, becomes Failed so it can be tried again
```

### Settings (`/settings`)
```
Sections:
  → Theme toggle (Light/Dark) → ThemeService.Toggle()
  → Display mode (Simple/Advanced) → AppState.DisplayMode
  → Currency selector (USD, EUR, PHP, JPY, etc.) → AppState.Currency
  → Network selector (Mainnet/Testnet/Regtest) → AppState.Network
  → Language (English, Español) → LanguagePickerSheet → LocalizationService.SetLocaleAsync()
    (startup: saved choice → browser language if offered → English; switches live, no reload)
  → "Back Up Seed Phrase" → navigate /backup-seed
  → "Spending Limits" → navigate /settings/spending-limits (hidden for xpub)
  → Links: About, Roadmap, Analytics, Deployment
  → "Delete Wallet" (danger zone) → confirmation
    → SpendingLimitService.DeleteSettingsAsync(walletId)
    → BiometricService.DisableAsync()
    → WalletService.WipeAllDataAsync()

All preferences persisted to localStorage via AppState.
```

### Spending Limits (`/settings/spending-limits`)
```
Step 1 — PIN verification:
  → PinInput (6 digits)
  → WalletService.UnlockWalletAsync(walletId, pin)
  → Incorrect → error message + shake
  → Correct → pinVerified = true, show settings controls

Step 2 — Configure limits:
  → Enable/disable toggle → auto-save
  → Daily / Weekly / Monthly DGB limit inputs (number, min 0)
  → Alert threshold selector (60% / 70% / 80% / 90%)
  → Hard block toggle (Block Sends vs Warn Only)
  → Each change → SaveSettingsAsync() → 2s green confirmation toast

Current spending summary:
  → GetSpentInPeriodAsync(24h / 7d / 30d)
  → Progress bars: green (<threshold), amber (>=threshold), red (>limit)
  → Label: "X / Y DGB" for each period
```

### Sign a PSBT (`/settings/psbt-sign`, Advanced mode)
```
Load (paste base64 or upload a .psbt file, up to 1 MB):
  → PsbtSigningService.LoadAsync → PsbtDocument.FromText / FromBytes
      Refused before review: TooLarge, NotAPsbt, InvalidStructure
  → IPsbtKeyProvider.GetOwnedScriptsAsync (waits up to 20s for address discovery)
  → Chain facts per input:
      This wallet's inputs → IBlockchainService.GetVerifiedUtxosAsync (throws → ChainStatus Unavailable)
      Inputs with no data  → GetTransactionAsync (failed or not found → InputNotIdentified, with Retry)
      Other participants' inputs with data → not looked up (fee unverified until Story 4)
  → PsbtAnalyzer.Analyze → ReviewSummary
      Owner by script only; PSBT key paths ignored
      Refusals checked in order; the first that applies wins
      Warnings: lock time, unconfirmed, non-standard output, high fee (>10%),
                unverified fee, shared outputs not checked, out-of-range note

Review shows: total leaving (or received), every output with full address,
              fee and its status, inputs to sign, inputs belonging to others

Sign (only when CanSign):
  → PsbtConfirmationFlow, stopping at the first failure:
      1. Required acknowledgment
      2. SpendingLimitService.CheckLimitAsync(NetAmount, or 0 when the wallet gains)  — fails open
      3. Baku send-risk warning when every input is the wallet's                   — fails open
      4. Biometrics if enabled for sending, else PIN (VerifyPinAsync + PinAttemptThrottle)
  → PsbtSigningService.SignAsync
      Repeats every chain check, fills missing SegWit data from the chain,
      signs only the wallet's unsigned inputs (one at a time, SIGHASH_ALL)
  → Result: complete / N inputs still need signatures; copy base64 or download .psbt

Broadcast (complete, with a wallet input and spending keys):
  → Confirmation listing outputs and fee
  → PsbtSigningService.BroadcastAsync: finalizes again, sends, records one history entry
  → Same cache clearing as Send
Already fully signed PSBT: same confirmation flow → PrepareSignedAsync → broadcast confirmation

Locking the wallet discards the PSBT. Watch-only wallets can review only.
```

### BackupSeed (`/backup-seed`)
```
Step 1 — PIN verification:
  → PinInput (6 digits)
  → VerifyPin() → WalletService.UnlockAsync(pin)
  → Incorrect → error message + shake

Step 2 — Seed display:
  → GetSeedPhraseAsync() → decrypt from IndexedDB
  → Show 24 words in numbered 3-column grid
  → Warning banner: "Never share these words"
  → Done button → navigate /settings
```

### Analytics (`/analytics`)
```
OnInitializedAsync():
  → LoadPrice() → CoinGecko API: /api/v3/coins/digibyte
  → LoadBlockHeight() → FallbackBlockchainService.GetBlockHeightAsync()

Displays:
  → Price card: DGB/USD + 24h change %
  → Market stats grid: market cap, 24h volume, circulating supply, block height
  → Network stats: block time (~15s), 5 MultiAlgo, 21B max supply, SegWit status
  → 7-day sparkline chart from CoinGecko
```

### P2P Marketplace (`/p2p`)
```
Placeholder page — "Coming soon"
  → Tab structure: Buy DGB | Sell DGB | My Orders
  → No functional logic yet
  → Will use: SignalR (TradeChatHub), 2-of-3 multisig escrow, DigiByte.Api backend
```

### Remittance (`/remittance`)
```
Recipient lookup:
  → Enter username/phone → Find button
  → Resolve to DGB address via directory API
  → Show resolved address → Send button → navigate /send

Fee comparison:
  → Enter dollar amount
  → Display comparison table: Western Union, Wise, Remitly, DigiByte
  → Highlight DGB as lowest cost with "You save $X" callout
```

### Multisig Wallets (`/multisig`)

#### Ownership and scoping (spec 016)
```
Every multisig list entry carries OwnerWalletIds (the app wallets that own it); drafts carry one OwnerWalletId.
  → Create/Import add the active wallet id as an owner
  → ListWalletsAsync(ownerWalletId, ownPublicKeyHex) returns only entries the active wallet owns
  → Entries saved before scoping (no owner) are attributed to a wallet whose public key is one of the
    co-signer keys (two wallets that both hold keys each become owners); nothing is deleted
  → Unmatched entries are hidden everywhere and shown under "Unassigned multisigs" with a Claim action
  → GetAccessStateAsync → Owned | OtherWallet | Unassigned | NotFound (direct links never reveal other wallets' data)
  → DeleteWalletAsync(id, ownerWalletId) removes only that wallet as owner; data is deleted with the last owner
  → Names and co-signer labels are local, shared by all owner wallets, never part of the script
```

#### Dashboard, Activity (`/multisig/{id}`, `/multisig/{id}/activity`)
```
Dashboard: header (editable name, M-of-N) → balance (loading/unavailable states, never 0 when unknown)
  → address (Copy, QR) → Send / Receive / Pending → "needs your signature" call to action
  → backup card (until BackupAt is set by Download or Copy) → collapsible Co-signers (full keys) and Recent activity
Activity: GetActivityAsync(config, skip, take = 25) = chain transactions (paged) + local proposals
  → MultisigActivityBuilder: Received / Sent (change excluded) / proposal kinds; a broadcast proposal shows once
  → chain unreachable → local proposals only, marked partial
```

#### Create Multisig Wallet (`/multisig/create`)
```
Step 1 — Set Threshold:
  → Choose M (required signatures) and N (total signers)
  → Validate: 1 ≤ M ≤ N ≤ 15

Step 2 — Add Co-Signers:
  → Own public key auto-added from WalletService.GetPublicKey()
  → Add N-1 external co-signers (name + compressed public key hex)
  → Validate each key (33 bytes, starts with 02 or 03)

Step 3 — Confirm & Create:
  → MultisigService.CreateRedeemScript(M, publicKeys) → BIP67 sorted keys
  → MultisigService.GetP2SH_P2WSH_Address() or GetP2WSH_Address()
  → MultisigWalletService.CreateMultisigWalletAsync() → persist to IndexedDB
  → Navigate to /multisig/{walletId}
```

#### Import Multisig Wallet (`/multisig/import`)
```
User pastes redeem script (hex):
  → MultisigWalletService.ImportMultisigWalletAsync(redeemScriptHex)
  → Parse script: extract M, N, and public keys
  → Detect if user's key is among co-signers (ownKeyIndex ≥ 0 = signing, -1 = watch-only)
  → Derive address → persist config → navigate to detail
```

#### Send from Multisig (`/multisig/{id}/send`)
```
User types, pastes, scans (address or digibyte: link) or picks a contact; amount or MAX:
  → MultisigSendHelper.ValidateDestination / ClassifyScan / EstimateSend (fee = vsize x sat/vB, change below the
    0.001 DGB dust threshold is added to the fee) → review screen → Confirm
  → MultisigWalletService.CreateSpendingPSBTAsync(config, address, amount, feeRate, memo, submissionToken)
    1. Fetch UTXOs for multisig address, choose coins (largest first)
    2. MultisigService.CreateMultisigPSBTWithFee(redeemScript, coins, dest, amount, change, fee, dust)
    3. Create PendingMultisigTransaction (with UnsignedTxId) → persist to IndexedDB
    4. Return PSBT base64 for sharing with co-signers; the same submissionToken never creates a second proposal

Several recipients (Multiple Recipients toggle; specs/029-multisig-multiple-recipients):
  → RecipientRows: 2 to 20 rows (address + amount each; paste, scan or contact fills only its own row); no Max/quick shares
  → MultisigSendHelper.ValidateRecipients per row (network, checksum, repeated address, the multisig's own address,
    0.001 DGB minimum) → EstimateSend(amounts) prices every output; over the balance says how much is short
  → Review lists every recipient → CreateSpendingPSBTAsync(config, [(address, amount), ...], feeRate, memo, token)
    → MultisigService.CreateMultisigPSBTWithFee(redeemScript, coins, payments, change, fee, dust): payments in the order
      entered, then the memo, then change → PendingMultisigTransaction.Recipients (DestinationAddress = first,
      AmountSatoshis = total; records saved before this read as one recipient)
  → Done screen notes that co-signers need an up-to-date wallet to open a payment to several recipients
  → Co-signers: MultisigProposalReader returns every recipient in order plus non-blocking warnings (below 0.001 DGB,
    an address paid twice, more than 20 recipients) for proposals made elsewhere; CheckProposalMatches compares every
    saved line in order. PaymentSummary lists each line (names only from that device's contacts) and the change.
  → Share: the QR code is shown only up to QrCapacity.MaxProposalChars (2,200); larger proposals use Copy, Save as
    file or a signing room

Signing flow:
  → User signs: MultisigWalletService.SignPendingTransactionAsync(walletId, txId)
    1. WalletService.GetPrivateKeyForMultisig() → get signing key
    2. MultisigService.SignPSBT(psbt, privateKey, redeemScript)
    3. Update PendingMultisigTransaction.SignedBy list
  → Co-signer signs: MultisigWalletService.ImportSignedPSBTAsync(pending, signedPsbtBase64)
    1. Verify the copy is for the same unsigned transaction (UnsignedTxId) and signed only by keys of the redeem script
       (otherwise PsbtImportException with a plain reason)
    2. MultisigService.CombinePSBTs(original, signed)
    3. Update SignedBy; at the threshold status becomes ReadyToFinalize
  → Receive a co-signer's proposal (Pending → Receive proposal panel, or Scan on the dashboard; specs/022-multisig-proposal-scan-import):
    scan its QR, paste it, or choose a file; all three go through one handler. No server involved.
    1. MultisigSendHelper.ClassifyScan must say Psbt (an address or payment link is refused with a plain reason)
    2. MultisigWalletService.ReceiveProposalAsync(config, psbt): recipient/amount/fee come from the PSBT itself
       (MultisigProposalReader); a PSBT spending coins of another multisig, or carrying a signature from a key that is not
       a co-signer, is refused in full (PsbtImportException) and nothing is saved
    3. Outcome: Added (new item, ReceivedFromCoSigner = true, labelled "Received from a co-signer"), Merged (verified
       signatures added), AlreadyUpToDate (one entry per UnsignedTxId, never a duplicate), Cancelled, Closed (already sent)
    4. Cancelled here → "Restore this proposal" asks first; RestoreCancelledAsync re-checks and merges, nothing silent
    5. Spends another multisig of the same owner → FindWalletForProposalAsync offers "Open <name>"; the PSBT travels
       in memory only (ProposalHandoff), never in a URL, and is not added automatically
    6. Open proposals whose coins are already spent elsewhere (GetSpentInputIdsAsync; marks nothing when the chain is
       unreachable) show "Can't be signed – coins already spent": Sign, Sign together online and Broadcast are disabled,
       Cancel and Share stay
  → Cancel: CancelPendingAsync marks Cancelled on this device only (co-signers with a copy could still broadcast)
  → Remove: RemoveCancelledAsync(walletId, pendingId?) deletes Cancelled proposals from this device (one, or all when no id);
    only Cancelled can be removed; local only; they also leave Activity; "Clear all cancelled" asks for confirmation first

Finalize & broadcast:
  → MultisigWalletService.FinalizeAndBroadcastAsync(walletId, txId)
    1. MultisigService.CanFinalize(psbt) → verify enough signatures
    2. MultisigService.FinalizePSBT(psbt) → complete transaction
    3. Extract raw tx → IBlockchainService.BroadcastTransactionAsync()
    4. Update status → Broadcast, store txid
```

#### Sign Together Online (`/multisig/sign-room`, specs/017-multisig-online-signing)
```
Optional, next to the offline Share/Import flow. Hub: DigiByte.Api /hubs/multisig-signing (co-signer coordination
relay, constitution 1.2.0): public data only, in memory, anonymous counts in logs, never needed for signing.

Open (Pending → Sign together online, co-signers only, never watch-only):
  → SigningRoomClient.CheckAvailabilityAsync (5 s; only now is the hub contacted) → GetOptions (15/30/60/120 min, operator cap)
  → RequestChallenge → CoSignerProof.Sign(key, SigningRoomDomain, "open", UnsignedTxId, nonce, connectionId)
  → OpenRoom: hub checks proof, key ∈ co-signers, every input spends the multisig (P2WSH or P2SH-P2WSH)
    → room exists for this payment? ExistingRoom(code) only to a key of that room, else "Invalid or expired code"
    → else new room (6-char code), RoomState with the PSBT

Join (/multisig/sign-room?code=…; locked wallet → /unlock?returnUrl=… → back):
  → RequestChallenge → proof ("join", code) → JoinRoom; unknown code, bad proof and non-member key all look the same
    (5 failures/min per connection → "Too many attempts, try again shortly")
  → Wallet: same network? → FindByRedeemScriptAsync(keys, M) (own key required) → CheckProposalMatches
    → AdoptProposalAsync: recipient/amount/fee/memo read from the PSBT (MultisigProposalReader), never from the room
    → MergeRoomSignaturesAsync for each room copy (each signature checked against its input's sighash)
    → signatures held only here (e.g. imported offline) → SubmitSignature

Sign: SignPendingTransactionAsync (saved locally first) → SubmitSignature → hub verifies every signature, stores,
  relays SignatureAdded + RoomState → every wallet merges (verified) into its own proposal
Broadcast (local copy has M signatures): ClaimBroadcast (one holder; released on failure, after 60 s or on
  disconnect) → FinalizeAndBroadcastAsync ("already known" = success) → ReportBroadcast → Broadcasted(txid) →
  every wallet MarkBroadcastAsync → shows once in Activity as Sent
Reconnect: automatic, then Rejoin with a fresh proof; offline participants keep their place and signature
End: lifetime over / creator closes / broadcast + 60 s → RoomEnded; proposals and signatures stay on every device
```

### About, Roadmap, DeploymentInfo, NotFound
```
/about        → Static: version, license, tech stack, GitHub contributors (fetched from API)
/roadmap      → Static: visual timeline with Done/In Progress/Planned milestones
/deployment   → Infrastructure status, cost breakdown, donation address with:
                 - Live DGB balance + USD conversion (CoinGecko via IBlockchainService)
                 - Cached data (5-min TTL via MemoryCacheService, donation:balance/price keys)
                 - Refresh button (clears cache prefix, re-fetches)
                 - Copy address button (clipboard + "Copied!" feedback)
                 - Mainnet-forced queries (SetNetworkMode temporary switch)
/donations    → Interactive donation transaction history:
                 - Per-transaction USD value at current price
                 - Cached tx list (donation:txs key, 5-min TTL)
                 - Refresh button + mainnet-forced queries
                 - ScriptPubKey hex matching for accurate tx filtering
/help         → Static: accordion help sections (14 topics), search/filter, report issue / suggest feature (pre-filled GitHub URL)
/help/multisig → Static: comprehensive multisig guide — visual flows, real-world scenarios (2-of-2 joint, 2-of-3 backup/escrow, 3-of-5 treasury), step-by-step walkthroughs (create, send, import), technical details (BIP67, BIP174, P2SH-P2WSH/P2WSH), wallet type comparison table
/not-found    → 404 error page
```

### DigiDollar: mint, vaults and redeem (spec 016)

```
Home → DigiDollar card → /digidollar: the menu turns to DigiDollar (spec 039)
  Menu: Overview | Activity | Scan | Vaults (Receive while Vaults is hidden) | More; "DigiDollar" name tab → Home
  Scan: DigiDollar address → /digidollar/send with the recipient filled in (in memory, never in the URL)
        DGB address or request → DGB Send, with a note that it leaves DigiDollar
  Switching wallet → that wallet's Home, personal menu
/digidollar hub: Overview | Vaults | Activity (one page; the menu changes the URL, not the page)
  Mint shows when DigiDollar:MintEnabled (on in the shipped settings) or the wallet's labs toggle is on, and is disabled while the node isn't online
/digidollar/mint → Amount → Lock period → Review (?trial=1: $100 for about an hour, no lock step)
  Amount quoted but the DGB covers no lock period → "See lock periods": the Lock step previews every lock and the shortfall;
    Review stays closed until the picked lock is covered. The Lock step shows "Minting $X"; its notice gives the shortfall in DGB and dollars,
    "Mint $X instead" (the most the DGB covers at that lock, re-quoted in place) and "Change amount" (back with the amount kept) (spec 042). ?amount= (from the guide's demo) fills the amount once
  Short (spec 043): uncovered lock tiles say "You have N%"; with no tile covered the notice adds the 10-year lock's need;
    on phones (under 1024 px) the Lock step's Next stays pinned above the menu, with why it is disabled.
    "Receive DGB" → /receive?amount=<shortfall + 2%, whole DGB>&mint=<$>&tier=<n> (or &trial=1): the request is filled in,
    and "Back to mint" → /digidollar/mint?step=lock&amount=&tier= sets that mint again and re-quotes it
  DGB on its way (spec 044): while Amount or Lock is short, every 15 s → the balance and the newest 50 transactions;
    received with 0 confirmations counts as "on its way" (never as available, Covered or Next). Enough → "has arrived and is
    waiting for a confirmation" with only "Change amount"; not enough → the rest still missing, and "Receive DGB" asks for that + 2%;
    tiles it would cover say "Arriving"; after 10 minutes on this step, "check the payment with whoever sent it".
    Confirmed balance higher than at the last quote → quote again; covered after DGB was on its way → "you can mint now" (no move)
  Receive from the Mint notice: the first complete history read is the starting list; each 15 s check → "Your DGB arrived"
    (X or X of Y, waiting for a confirmation while any is unconfirmed) with "Back to mint" as the main button; it never leaves by itself
  Review → GET collateral/estimate → quote checked against the wallet's own calculator, good for 60 s (tip watched every 15 s)
  Slide → build + sign in the browser → broadcast → Sealing (history entry replaced): signed, sent, waiting for a block, sealed
  Not mined within the window → the attempt shows under "Didn't go through" with its reason; its DGB is free again
Vault list: saved list first, then POST vaults/by-owner in the background
  Read fails → last list kept, marked stale with "last confirmed", node actions hidden
  A vault turns Unlockable with its reminder on → reminder card on Home and the hub until opened or dismissed
/digidollar/vaults/{txid}/{vout} → door, figures, time-lock bar; Redeem only when Unlockable and the list is current
/digidollar/vaults/{txid}/{vout}/redeem → GET redeem-needs → review: DGB back, DD to return, DD after, fixed fee
  Health below 100% → emergency note: the extra DD in dollars and as a percentage
  DD short → the shortfall and Receive, no slide; no confirmed DGB for the fee → Get DGB
  Slide → figures moved since the review ("requirement changed") → back to the review, moved figures marked, new slide
        → else broadcast → Opening (history entry replaced) → Done once the redeem is in a block
/digidollar/core-vaults (vaults minted in DigiByte Core, watch-only)
  Paste Core's listdescriptors output → any private key: refused whole, box cleared, nothing kept
                                      → only other-network keys or a legacy wallet's error: refused with why
  → Taproot xpubs saved on this device → POST vaults/by-owner, gap search per branch → "From DigiByte Core" on the Vaults tab
  Core vaults: watch-only rows with an explorer link; "Ready in Core" when unlockable; redeemed in Core, never here
```

### DigiPay: buyer pays in DGB or DigiDollar (spec 033)

```
Merchant prices a payment in a regular currency (payment link, POS sale, or API with buyerChoice: true)
  → POST /v1/pay/sessions → session (DGB) + DGB option
Checkout / POS shows a DGB | DigiDollar switch while the payment is unpaid
  → buyer picks DigiDollar → POST /sessions/{id}/options/dd → DD option (fixed amount, its own DD address)
  → buyer switches back and forth: same addresses, same amounts
InvoiceMonitor, every 10 s, for an unlocked session: check every option's address
  → first funds seen on an option → lock: session takes that option's currency, address and amount (lockedAt)
  → normal flow: seen → paid → confirmed, webhooks in the currency actually paid
After the lock (until the 3-day late window ends)
  → funds on the other option → extra payment on the session → session.extra_payment webhook + audit (once)
  → merchant refunds the buyer from their own wallet (the extra DD is already there, specs/035)
DigiDollar off or the explorer unreachable while unpaid → the DD choice disappears and the buyer is moved back to DGB
```

### DigiPay: DigiDollar on the merchant's own key (spec 035)

```
Merchant: DigiByte Wallet → Settings → DigiDollar key for DigiPay → copy the key (xpub/tpub at m/86'/coin'/0')
  → Dashboard → store's DigiDollar card → paste → POST /v1/pay/stores/{id}/dd-key/preview
      refused: private key (never echoed), wrong network, not an account key, not a key
      ok: first address shown → merchant checks it against the wallet
  → PUT /v1/pay/stores/{id}/dd-key { key, confirmFirstAddress } → key saved (audit: fingerprint only)
  → DigiDollar can now be turned on (409 dd_key_required without a key)
Every DD address (explicit DD payment, the buyer's DD option, the donation address)
  → next index of the key's shared sequence (one atomic UPDATE … RETURNING; stores with the same key share it)
  → derived 0/index Taproot address → recorded in DdAddresses → no outside call
InvoiceMonitor, every 10 s, for each watched DD address
  → explorer reported down (cached 30 s) → skip: the payment waits, DGB unaffected
  → GetHistoryAsync on the public explorer → total received + confirmations of the completing tx
  → pending → seen → paid (1 conf) → confirmed (6 conf); underpaid stays watched for the 3-day late window
DD lands in the merchant's own wallet. DigiPay never holds DD or any private key.
Remove the key → DigiDollar off for the store; open DD payments still complete
```

### DigiPay: storefront QR sign and store pay page (spec 045)

```
Dashboard → Storefront QR → (needs an xpub store) → Turn on pay page → choose format, style, logo
  → Print / Save as PDF / Download PNG        the QR is {web base}/pay/store/{storeId}
  → NFC tag card: Write (Chrome on Android) → hold the tag → written → read back → Tag ready → Lock (recommended) or Not now
                  other browsers: Copy link + steps for a tag-writing app        same link as the QR
Shopper scans or taps → /pay/store/{storeId} → amount + optional note → Continue
  → POST /v1/pay/public/stores/{id}/checkouts   (off / limits / 15 open checked first)
  → fresh address (or a proven-unused old one) → 10-minute session → /pay/{sessionId}
Dashboard → Payments refreshes every 5 s while on screen; rows show "Storefront" and the note
Never paid and expired → hidden from lists, counts and exports; no webhook
Turn pay page off → the sign and tags stop working until it is turned on again
```

### DigiPay: merchant map listing and review (spec 048)

```
Dashboard → Merchant map → exact address or only the area
  → find the address (if the lookup is on) or the town → place the pin (click, drag or arrow keys)
      → POST /v1/pay/map/near → country, time zone, and what an area listing shows
  → name, category, details, hours → Show preview → Publish
      → PUT /v1/pay/stores/{id}/map-listing { publish: true }     (test store, no address, or hidden → refused)
      → public once the map is open; waits under "To look over"
Operator → /operator/map → Looks good | Hide (reason) → merchant sees the reason → corrects it → Ask for another look
                                                       → operator: Show it again | Keep hidden (new reason)
Name or location changed → back under "To look over"
Take off the map → everything entered is deleted; a hidden listing stays hidden when filled in again
```

### DigiPay: keeping the merchant map true (spec 048)

```
Once a day, shortly after midnight UTC (and at startup, which makes up for a missed day) → MapDailyJob
  → "Recently paid with DGB": on if the merchant turned it on and a DGB payment was completed in the 30 days before today
      not for DigiDollar, simulated or refunded payments; payments of today count from tomorrow
  → quiet for 6 months + 30 days → the listing leaves the map
      quiet = not published, edited or confirmed, and no completed payment in DGB or DigiDollar
  → deletes reports 12 months after they were closed, and suggestions 12 months after they were rejected
Quiet for 6 months → a notice on the dashboard's first page, and "Is this still right?" in Merchant map
  → Yes, it's still right → POST .../map-listing/confirm → 6 more months
Left the map → "Put it back" (the same call); a new payment alone doesn't bring it back

Visitor → card → Report → reason, optional note → POST /map/data/reports (Pay.Web → POST /v1/pay/public/map/reports)
  → same place and reason as an open report → its count goes up; first 2 and latest 3 notes are kept
  → more than 5 an hour, or 500 open ones → refused; what was typed stays
  → nothing is hidden by a report, and nothing about the visitor is stored
Operator → /operator/map → Reports → Hide the listing (reason) | Done with this report
      → reported again since the page was loaded → shown again first
```

### DigiPay: suggesting a place for the merchant map (spec 048)

```
Visitor → /map → "Suggest it" → name, category, address, town (chosen from the search), DGB / DigiDollar, proof link, website
  → POST /map/data/suggestions (Pay.Web → POST /v1/pay/public/map/suggestions)
  → no https proof link → refused with why
  → similar name on the public map within 15 km of the town → "Is it this one?" → show it | send anyway
  → more than 5 an hour, or 200 waiting → refused; what was typed stays
  → stored as waiting, not public, nothing about the visitor

Operator → /operator/map → Suggestions → proof link, similar places (also hidden, waiting and removed ones)
  → Check and approve → correct it, place the pin (Find address, by hand or coordinates) → on the map as "Community place"
        → similar name within 200 m of the pin → asked first
        → a store that shows only its area, anywhere in that area → warned: approving the same business gives its address away
  → Reject (reason) → never shown, deleted after 12 months
6 months after the last check → "Due a check" → Still right | Change the details | Remove (reason)
  → 30 more days without a check → leaves the map; a check puts it back
Removed → kept, so a new suggestion of it is flagged with the reason

Owner joins DigiPay → publishes → Merchant map → "Is your store already on the map?" → This is the same place
  → the listing is under "To look over" again
  → operator: Same place: replace it → only the owner's listing stays
            | Looks good, but another place → both stay
```

### DigiPay: finding a place on the merchant map (spec 048)

```
Menu or home page (only while the map is open) → /map
  → GET /map/data/listings (Pay.Web → GET /v1/pay/public/map/listings)
      failed → message and Try again    closed → "The merchant map isn't available."; an operator sees the map after a check
  → the globe turns slowly, once around at most → any touch, scroll, key or typing stops it (reduced motion: it never turns)
  → Surprise me → flies to a random place that fits the filters and opens its card; not the same twice in a row (reduced motion: jumps)
      nothing fits the filters → a message
  → move or zoom the map → the list shows the places in view; "New" marks what was listed or suggested in the last 30 days
  → type → store names from the list, at once; towns from POST /map/data/places
      → choose a town → map and list show what is close to it, closest first
  → Near me → the browser asks for permission → closest first (the position stays in the browser); refused → search
  → tap a group → zooms in; places at one address → a short list
  → filters (open now, category, DGB, DigiDollar, recently paid, DigiPay stores only) → map, list and count change at once
      only filters that make a difference on this map are offered; any of the chosen categories, and all of the rest
      nothing fits here → "Go to the closest" or "Clear the filters"
  → Share → a link to this view, or on a card to the place: phones share it, elsewhere it is copied
      after Near me the link leaves out where the map is, until the visitor moves it
  → open such a link → js/map/link.js takes the view out of the address before Blazor connects → same filters, position and place
      not found any more → "This place is no longer on the map."
  → tap a place → card (GET /map/data/listings/{id}) → Directions in Apple Maps, Google Maps or OpenStreetMap | Pay this store | Share | Report
```

## DigiDollar guide and in-context help (spec 040)

**Route**: `/help/digidollar` (`Pages/DigiDollarGuide.razor`), with `?ch=basics|mint|numbers|vault|redeem|questions`,
`&step=` (a demo step, or a Numbers part: `formula|tiers|health|unlock|fees`), `&emergency=1` and `&from=` (a safe,
base-relative return path; Back goes there, else to `/help`). Links are built only by `DigiDollarGuideRoutes`.

**Entry points**:
- Help → the DigiDollar topic (first answer links to the guide).
- DigiDollar hub → "How DigiDollar works", and the mascot tip.
- The More sheet in DigiDollar mode → "How DigiDollar works", returning to the screen it was opened from.
- Mint: "How is this calculated?" on Amount (→ formula), Lock (→ lock-period table) and Review (→ mint demo paused on Review);
  a one-time "New to DigiDollar?" card on the first real (non-trial) mint, remembered in localStorage `dgb-dd-guide-offer`.
- Redeem review: "How is this calculated?" (→ redeem demo paused on Review, the emergency variant when the redeem is one).

**Demo isolation**: the demos reuse the real mint components (`DdTierPicker`, `DdQuoteRing`, `DdMintPricing`) through
`IDdMintDisplay`, fed by `DemoMintDisplay`; the redeem demo shows `DdRedeemPricing` a sample `PreparedRedeem`. Guide components
never inject the mint/node/DigiDollar services, `WalletService` or `HttpClient`, and never render `SlideToConfirm` (the slide is
a look-alike); `GuideIsolationTests` enforces this. The guide reads only whether a wallet is unlocked and its kind
(`IGuideWalletPresence`) to choose between "Mint for real", a paused note and a needs-a-recovery-phrase note.

**Figures**: every figure comes from `DigiDollarGuideMath`, which calls the consensus code (`CollateralCalculator`,
`EmergencyBurnCalculator`, `DigiDollarConsensus`). The guide uses one fixed sample price (`SamplePriceMicroUsd`) and labels it
with its month (`dd.guide.sample.month`); both are updated together at release, never fetched live.

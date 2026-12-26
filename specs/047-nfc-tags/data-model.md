# Data Model: NFC Tags

Nothing is stored on a server. DigiPay stores nothing new.

## AddressLabel (changed)

| Field | Type | Notes |
|---|---|---|
| Label | text | As today |
| UpdatedAt | time | As today |
| Purpose | text, optional | `nfc-tag` or missing. Missing in all older data |

- Changing the text keeps `Purpose`. Clearing the text of an address with a purpose puts back "NFC tag", in the wallet's
  language, and keeps `Purpose`. Any other address loses its entry.
- A name the address already has is kept, and only `Purpose` is added. This matters most for single-address wallets.
- Otherwise the default text is "NFC tag", or "NFC tag: {name}" when a name was given, in the wallet's language.

## NfcTagDraft (new)

Key `nfc-tag-draft:{walletId}` in the wallet's storage. At most one per wallet.

| Field | Type | Rules |
|---|---|---|
| Address | text | Valid for the wallet's network; never a Digi-ID address |
| AddressIndex | number, optional | Missing for a single-address wallet |
| AmountDgb | decimal, optional | More than 0, below 21,000,000,000, at most 8 decimals |
| Name | text, optional | At most 60 characters as the person sees them (an emoji is one) and at most 256 UTF-16 units, the payment link reader's limit, after trimming; control characters removed |
| CreatedAt | time | |

```text
none ──new tag──▶ draft ──write checked, or link copied──▶ none (address keeps its label and purpose)
                    └──cancelled or failed──▶ draft (next try uses the same address)
```

- The amount and name can change while the draft exists; the address cannot.
- "Write another copy" uses the details still on screen and creates no draft.
- A replacement starts from an address whose label has the purpose, with an empty amount and name, and creates no draft.
  Single-address wallets have no address list, so they start a new tag instead, which uses the same address.
- A draft that cannot be read, or whose address is not valid for the current network, is dropped and a new one made.
- A single-address wallet's draft is created only after the person agrees to the warning.
- Deleting a wallet deletes its draft and its address labels.
- Labels, purposes and drafts stay on the device. Restoring from the recovery phrase does not bring them back.

## Tag session (in memory, in the script)

```text
idle ──start──▶ waiting ──blank──▶ writing ──▶ checking ──match──▶ ready
                   │                              └──differs──▶ mismatch
                   ├──other content──▶ occupied ──replace──▶ waiting
                   └──same link──▶ ready

ready ──lock──▶ waiting (to lock) ──same link──▶ locking ──▶ locked
                   └──anything else──▶ failed(different), nothing locked

waiting or checking ──read error──▶ same state (page is told `retry`); third in a row ──▶ failed(unreadable)

any waiting state ──cancel, hidden page, 60 s──▶ stopped        any state ──error──▶ failed(reason)
```

One session at a time. After a lock that fails, stops or meets a different tag, the page shows `ready` again with a "not
locked" message.

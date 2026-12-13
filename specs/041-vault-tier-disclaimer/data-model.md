# Data Model: Vault Tier Disclaimer

Nothing is stored. The "data" here is one display table, one guide address and the new text keys.

**Names**: one concept, three names, by place:

- **look**: what users read, in the spec and in every new string.
- **`DdVaultTier`**: the type in code, kept as it is.
- **metal**: the existing badge names and CSS (`MetalName`, `dd-metal`).

The user's word "tier" appears only once, quoted, in the Help question (FR-012). The lock period (`LockTier`) is a different thing.

## Vault look (display only)

`DdVaultText.Looks`: an ordered, read-only list. It is the single source for the badge and for every explanation (FR-009).

| Look (`DdVaultTier`) | Starts at (cents) | Shown as | Includes |
|---|---|---|---|
| Bronze | 0 | "from $0" is not shown; the text says "under $500" | the $100 trial |
| Silver | 50,000 | "from $500" | |
| Gold | 100,000 | "from $1,000" | |
| Obsidian | 250,000 | "from $2,500" | |

Rules:

- The entries are in ascending order of start. The first starts at 0.
- `Tier(cents)` is the last entry whose start is at or below `cents`. Negative amounts are treated as 0, giving Bronze.
- The thresholds are unchanged from today's `switch`. The tests pin $499.99 → Bronze, $500 → Silver, $999.99 → Silver, $1,000 → Gold, $2,499.99 → Gold and $2,500 → Obsidian.
- The look changes nothing about the vault: no effect on fee, ratio, unlock, protection or on-chain data (FR-013).

The **lock period** (`LockTier`, in `DigiByte.Crypto`) is unrelated and isn't touched. The explanations name it only to say it isn't the look.

## Guide address for the looks section

The Vault chapter in `DigiDollarGuideRoutes` gains a step:

| Chapter | Steps (before) | Steps (after) |
|---|---|---|
| `vault` | none | `looks` |

- `For(GuideChapter.Vault, "looks", from)` gives `/help/digidollar?ch=vault&step=looks[&from=…]`.
- `ForVaultLooks(from)` is a shorthand for the above, used by the sheet.
- An unknown step is dropped by `Parse`, as before.

## Locale keys (English and Spanish, kept in parity)

| Key | English (Spanish follows the same meaning) |
|---|---|
| `dd.look.note` | The vault's look follows the amount. Every vault has the same rules, fee and protection. |
| `dd.look.more` | More |
| `dd.look.moreLabel` | More about vault looks |
| `dd.look.sheet.title` | Bronze, Silver, Gold and Obsidian |
| `dd.look.sheet.lead` | A vault's look only shows how much it minted. |
| `dd.look.row.bronze` | Under {0} (includes the 1-hour trial) |
| `dd.look.row.from` | From {0} |
| `dd.look.fact.lock` | It isn't the lock period. You pick that separately. |
| `dd.look.fact.terms` | It doesn't change the fee, collateral ratio, unlock date or protection. |
| `dd.look.fact.chain` | It isn't recorded on the blockchain; other wallets may not show it. |
| `dd.look.fact.perks` | It gives no reward or priority. |
| `dd.look.sheet.guide` | Read more in the DigiDollar guide |
| `dd.look.sheet.close` | Close |
| `dd.guide.vault.looks.title` | Bronze, Silver, Gold and Obsidian vaults |
| `dd.guide.vault.looks.body` | The wallet draws each vault in a metal picked by the amount minted. It's only a picture of the amount. |
| `dd.guide.numbers.tiers.notLooks` | Lock periods aren't the vault's look (Bronze to Obsidian). That comes from the amount. |
| `dd.guide.numbers.tiers.notLooksLink` | See vault looks |
| `help.digidollar.7.q` | What do the Bronze, Silver, Gold and Obsidian vault "tiers" mean? |
| `help.digidollar.7.a` | They're only looks, set by the amount minted: Silver from {0}, Gold from {1}, Obsidian from {2}, Bronze below. They aren't lock periods and don't change the fee, ratio, unlock date or protection. They aren't on the blockchain and give no reward. [Read more in the guide](/help/digidollar?ch=vault&step=looks) |

Spanish uses the badges' existing metal words (Bronce, Plata, Oro, Obsidiana). The Help question uses «niveles» in quotes in place of "tiers" (research R6).

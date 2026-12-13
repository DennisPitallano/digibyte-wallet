# Quickstart: Checking the Vault Tier Disclaimer

How to prove the feature works. Details live in [data-model.md](data-model.md) and [contracts/](contracts/).

## Prerequisites

- .NET 10 SDK, repo built.
- A wallet with minting on (or the labs switch on), for the real Mint and vault screens. The guide and Help need no wallet.

## Automated

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~VaultText|FullyQualifiedName~GuideRoutes|FullyQualifiedName~Locale|FullyQualifiedName~HelpLooks"
```

Expected:

- **Looks table**: $499.99 → Bronze, $500 → Silver, $999.99 → Silver, $1,000 → Gold, $2,499.99 → Gold, $2,500 → Obsidian, and `Tier()` agrees with `Looks` (SC-005).
- **Guide address**: `?ch=vault&step=looks` round-trips, an unknown step is dropped, and an unsafe `from` is dropped.
- **Locales**: every new key is in both `en.json` and `es.json`.
- **Help search**: each of tier, bronze, silver, gold and obsidian (and nivel, bronce, plata, oro and obsidiana in Spanish) finds the new question (SC-004).

## By hand

Start the app with the `digibyte-web` launch configuration.

1. **Mint, Amount step** (`/digidollar/mint`):
   - The note "The vault's look follows the amount. Every vault has the same rules, fee and protection." shows under the badge.
   - Type 400 and then 600: the badge goes from Bronze to Silver and the note doesn't change.
   - Clear the field: the badge is Bronze and the note is still there.
2. **More**:
   - Tap More: the sheet lists Bronze (under $500, includes the trial), Silver from $500, Gold from $1,000, Obsidian from $2,500, and the four facts.
   - Close it with ✕, then with Escape, then by tapping outside. Each time the amount and quote are unchanged.
3. **Guide link (SC-003)**:
   - In the sheet, tap "Read more in the DigiDollar guide": the guide opens at the "Bronze, Silver, Gold and Obsidian vaults" section, highlighted. That's 2 taps from the badge.
   - Back returns to the Mint Amount step with the amount still entered.
4. **Trial** (`/digidollar/mint?trial=1&step=amount`): the Bronze badge, the note and More all show.
5. **Vault detail** (open any vault):
   - An info button sits next to the look's name and opens the same sheet. Back from the guide returns to the vault.
   - The vault list rows and the Redeem screen have no note or button.
6. **Guide, Lock periods** (`/help/digidollar?ch=numbers&step=tiers`): the line "Lock periods aren't the vault's look…" shows, and its link jumps to the looks section.
7. **Help**: search "gold", then "tier": the DigiDollar topic shows the new question, its amounts match step 2, and its link opens the looks section.
8. **Spanish**: switch the language and repeat steps 1, 2 and 7. The metal names match the badges, and «niveles» finds the question.
9. **Screen reader** (NVDA or VoiceOver):
   - On the Amount step the badge is read with the note.
   - More is announced as "More about vault looks".
   - The sheet is announced as a dialog with its title, and focus returns to More after closing.
10. **360 px** (Mint on a 360×740 viewport): the amount field and Next button are visible without scrolling. The note wraps to at most two lines.
11. **Wording check** (FR-012): no new text ranks a look, and the only new "tier" is the quoted one in the Help question.

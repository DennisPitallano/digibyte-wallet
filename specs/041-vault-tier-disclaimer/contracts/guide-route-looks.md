# Contract: Guide address for vault looks, and the Help question

This extends spec 040's `contracts/guide-routes.md`. Everything there is unchanged.

## Address

```text
/help/digidollar?ch=vault&step=looks[&from=<safe path>]
```

| Input | Result |
|---|---|
| `ch=vault&step=looks` | opens the guide scrolled to the section `dd-guide-vault-looks`, highlighted (`is-target`) |
| `ch=vault` | opens at the Your vault chapter (as today) |
| `ch=vault&step=other` | the step is dropped and it opens at the Your vault chapter |
| `from=/digidollar/mint?step=amount` | Back returns to the Mint Amount step with the amount still entered |
| `from=/digidollar/vaults/<txid>/<vout>` | Back returns to that vault |
| `from` unsafe or external | dropped (Back goes to Help), as `UnlockGate.SafeReturnPath` decides |

`DigiDollarGuideRoutes`:

- `StepsOf(GuideChapter.Vault)` returns `["looks"]`.
- `ForVaultLooks(string? from)` equals `For(GuideChapter.Vault, "looks", from)`.

## Guide section `DdGuideVaultLooks`

- In the Your vault chapter, after the vault timeline. It has `id="dd-guide-vault-looks"` and a heading (`dd.guide.vault.looks.title`, `tabindex="-1"`).
- Content: `dd.guide.vault.looks.body`, the same four rows and four facts as the sheet (from `DdVaultText.Looks`), with the doors drawn larger (FR-004).
- `Target` parameter: `"looks"` adds `is-target`.

## Lock periods cross-note

- In `DdGuideCalculator`'s `tiers` section, after the trial line: `dd.guide.numbers.tiers.notLooks` and a link, `dd.guide.numbers.tiers.notLooksLink`, that jumps in-page to `dd-guide-vault-looks` (FR-005).

## Help question

- The DigiDollar topic in `Help.razor` gets a seventh item: `help.digidollar.7.q` and `help.digidollar.7.a`, with `{0}`, `{1}` and `{2}` filled from `DdVaultText.Looks` (Silver, Gold and Obsidian starts).
- The answer's link is the guide address above, with no `from`.
- Search: a case-insensitive search for each of `tier`, `bronze`, `silver`, `gold` and `obsidian` (English), and `nivel`, `bronce`, `plata`, `oro` and `obsidiana` (Spanish), returns the DigiDollar topic with this question (SC-004).

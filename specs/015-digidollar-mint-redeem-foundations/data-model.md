# Data model: DigiDollar mint and redeem foundations

**Feature**: [spec.md](spec.md) | **Research**: [research.md](research.md)

Units used everywhere:
- DigiDollar amounts are integer **cents**.
- DGB amounts are integer **satoshis**.
- Heights are block heights.
- Keys are 32-byte x-only keys, written as lowercase hex at the API.

## Cryptography layer (`DigiByte.Crypto/DigiDollar`)

### LockTier
| Field | Type | Rule |
|---|---|---|
| `Index` | int 0–9 | The position in Core's `collateralRatios`. |
| `LockBlocks` | int | From the table in research R3. Any other value is refused. |
| `RatioPercent` | int | 1000, 500, 400, 350, 300, 275, 250, 225, 212, 200. |

There's one static table, the same on mainnet, testnet26 and regtest. `ByIndex` and `ByLockBlocks` lookups return `null` for unknown values.

### DigiDollarNetwork
- Fields: `Network` (NBitcoin network: mainnet, testnet26 or regtest), `MinOutputCents` (100), `MinMintCents` (10,000), `MaxMintCents` (10,000,000), `ConfirmationBufferBlocks` (100), `DdCoinType` (20 on mainnet; 1 on testnet and regtest).
- Every builder, reader and calculator call takes one. Addresses from another network are refused (FR-014).

### CollateralScript (value object)
| Field | Type |
|---|---|
| `UnlockHeight` | int |
| `PrincipalCents` | long |
| `OwnerKey` | 32-byte x-only (untweaked) |
| `NormalLeaf`, `ErrLeaf` | `TapScript`, leaf version 0xC0 |
| `SpendInfo` | `TaprootSpendInfo` (NUMS internal key, both leaves at depth 1) |
| `ScriptPubKey` | P2TR script |
| `NormalControlBlock` | bytes |

It's built only through `CollateralScript.For(unlockHeight, principalCents, ownerKey)`, so every instance is consistent.

### MintRequest
| Field | Type | Validation (refusal reason) |
|---|---|---|
| `PrincipalCents` | long | Between `MinMintCents` and `MaxMintCents` (`amount_out_of_range`), and at least `MinOutputCents` (`dd_output_below_minimum`). |
| `Tier` | int | Known tier (`unknown_tier`). |
| `BuildHeight` | int | > 0. |
| `OwnerKey` | 32-byte x-only | A valid point (`invalid_owner_key`). |
| `Quote` | `CollateralQuote` | `Quote.Tier == Tier` and `Quote.PrincipalCents == PrincipalCents` (`quote_mismatch`). `BuildHeight − Quote.Height ≤ 4` (`quote_stale`, FR-022b). |
| `CollateralSats` | long | At least `Quote.MinimumSats` (`collateral_below_requirement`). Normally `Quote.WalletSats`. At least 546. |
| `FundingCoins` | list of (outpoint, value, scriptPubKey) | Non-empty; single-key P2WPKH or P2TR only (`multisig_not_supported`, FR-007a). They must cover collateral + fee (`insufficient_funds`). |
| `ChangeAddress` | DGB address | Required and on the same network (`no_change_address`, `wrong_network`). |
| `Network` | `DigiDollarNetwork` | |

### RedeemRequest
| Field | Type | Validation (refusal reason) |
|---|---|---|
| `Vault` | `VaultFacts` | From the reader or the node API. |
| `BuildHeight` | int | `BuildHeight ≥ Vault.UnlockHeight` (`not_unlocked`). This is the tip height; the lock time is the unlock height. |
| `Health` | int (%) | From the redeem-needs read. |
| `RequiredBurnCents` | long | It must equal `EmergencyBurnCalculator.Required(Vault.PrincipalCents, Health)` (`burn_mismatch`) and be at most 125% of the principal (`burn_above_cap`). |
| `DdInputs` | list of (outpoint, amountCents, value, scriptPubKey) | Sum ≥ `RequiredBurnCents` (`dd_inputs_short`). Change = sum − burn; if it isn't 0 it must be at least `MinOutputCents` (`dd_change_below_minimum`). |
| `FeeCoins` | list of (outpoint, value, scriptPubKey) | Non-empty and covering the fee (`insufficient_fee_inputs`); single-key only. |
| `CollateralDestination` | DGB address | Same network. |
| `ChangeAddress` | DGB address | **Required** (`no_change_address`, spec acceptance 8). |
| `Network` | `DigiDollarNetwork` | |

The checks after building are listed below; failing any of them is a bug, so they throw rather than refuse:
- `nLockTime == UnlockHeight`.
- The sequences are as in research R4.
- There's at least one DGB output.
- DGB outputs ≤ collateral + fee inputs.

### BuildResult
`Built(Transaction unsigned, IReadOnlyList<TxOut> spentOutputs, long feeSats, long? dgbChangeSats, long? ddChangeCents)` or `Refused(string reason, string detail)`. A refusal never carries a partial transaction (FR-009).

### VaultFacts (what the reader returns for a mint)
| Field | Type |
|---|---|
| `MintTxid` | txid |
| `CollateralOutpoint` | (txid, vout); vout is found by script match |
| `CollateralSats` | long |
| `PrincipalCents` | long |
| `Tier` | int |
| `UnlockHeight` | int |
| `OwnerKey` | 32-byte x-only |
| `DdOutput` | (vout, tweaked key, cents) |
| `Network` | network |

These are checked when the transaction is read:
- The version is mint.
- There's exactly one DD data output.
- The tier is known.
- The collateral script rebuilt with `CollateralScript.For` appears exactly once among the outputs.
- There's one DD output whose amount equals the principal and whose key is the owner key tweaked.

The tier can't be checked against `unlock_height − mint_height − 100` from the raw transaction alone, because the build height isn't stored. The index checks `mint_height ≤ unlock − lockBlocks` once it knows the block.

### RedeemFacts (what the reader returns for a redeem)
`RedeemTxid`, `ClosedOutpoint` (input 0), `DdBurnedCents` (DD inputs minus DD change; the DD input amounts must be supplied by the caller or the index, because a raw transaction doesn't carry them), `DdChangeCents` (from `OP_RETURN "DD" 3`, or 0 when absent), `CollateralReturnSats`, `LockTime`.

### ReadResult
`Mint(VaultFacts)` | `Redeem(RedeemFacts)` | `Neither` | `Invalid(reason)`. The reasons are: `truncated`, `bad_marker`, `unknown_tier`, `script_payload_mismatch`, `duplicate_data_output`, `trailing_bytes`, `dd_output_mismatch`, `legacy_redeem_data`.

### CollateralEstimate (the node's answer, as parsed)
`PrincipalCents`, `Tier`, `PriceMicroUsd`, `Health`, `FactorBps`, `EffectiveRatio`, `MinimumSats`, `WalletSats`, `Restricted` (bool), `Reason` (string?), `Height`.

### CollateralQuote
This is the result of `CollateralCalculator.CheckQuote(estimate)`:
- `Quote(estimate fields, UsableUntilHeight = Height + 4)`, or
- `NoQuote(reason)`, where the reason is `restricted:<node reason>`, `factor_band_mismatch`, `minimum_mismatch`, `margin_mismatch`, `missing_field` or `unavailable`.

## Node API (`DigiByte.NodeApi/DigiDollar`)

### Table `dd_vault` (new; `IndexVersion` 3)
| Column | Type | Note |
|---|---|---|
| `mint_txid` | TEXT | Part of the PK. |
| `collateral_vout` | INTEGER | Part of the PK. |
| `owner_key` | BLOB(32) | Indexed (`ix_dd_vault_owner`). |
| `principal_cents` | INTEGER | |
| `collateral_sats` | INTEGER | |
| `tier` | INTEGER | |
| `unlock_height` | INTEGER | |
| `mint_height` | INTEGER | The block the mint is in. |
| `redeem_txid` | TEXT NULL | Set when the redeem connects. |
| `redeem_height` | INTEGER NULL | |
| `dd_burned_cents` | INTEGER NULL | |
| `dd_change_cents` | INTEGER NULL | |

Reorg handling:
- When a block disconnects, the vaults minted in it are deleted (`mint_height = h`), and `redeem_*` is cleared where `redeem_height = h`.
- This is the same rollback pattern as `dd_output.spent_*`.
- `ResetIfOlderVersion` adds `dd_vault` to its delete list.

### Mempool overlay additions
- `PendingMints`: the facts of mints in the mempool, keyed by owner, from `VaultReader`.
- `PendingRedeems`: the redeems in the mempool, keyed by the collateral outpoint they spend.
- `SeenMints`: mints seen in the mempool but not mined, kept in memory until they expire plus 100 blocks. They're lost on a restart, which is acceptable because spec 016 tracks its own attempts.

### Vault (API view)
These are the fields of the by-owner read; see [contracts/vaults-by-owner.md](contracts/vaults-by-owner.md). The state is computed at read time (research R14):

```text
            mempool                 mined in a block
  (none) ─────────► pending ───────────────────────────► open ──(tip ≥ unlock)──► unlockable
                      │                                    │                          │
                      │ tip ≥ unlock − lockBlocks          │   redeem mined           │ redeem mined
                      ▼   and not mined                    ▼                          ▼
                   expired                              redeemed ◄────────────────────┘
  A reorg moves open/unlockable/redeemed back to whatever the new chain shows.
```

### RedeemNeeds (API view)
For one vault at one height: `canRedeem`, `reason?`, `blocksToUnlock`, `health`, `errActive`, `errRatioBps`, `requiredBurnCents`, `requiredBurnPer10000` (the node's own figure), `height`. See [contracts/vault-redeem-needs.md](contracts/vault-redeem-needs.md).

## Test fixtures

### GoldenVector (`golden-vectors.json`)
`id`, `network`, `kind` (mint, redeem-full, redeem-change or redeem-err), `block`, `height`, `txid`, `hex`, `spentOutputs[]` (value, scriptPubKey, ddCents?), `facts` (as in VaultFacts/RedeemFacts), `feeRateIsDefault`, `feeSats`, `buildHeight?` (for a mint: the height it was built at, worked out from the unlock height and tier), `source` (`mainnet-chain`, `testnet26-chain` or `regtest-core-wallet`).

No private keys. Tests that need to sign generate their own keys.

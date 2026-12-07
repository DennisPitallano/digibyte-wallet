# Implementation Plan: DigiDollar mint and redeem foundations

**Branch**: `feature/015-digidollar-mint-redeem` (to be created from `main` after `docs/015-clarify` merges) | **Date**: 2026-12-07 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/015-digidollar-mint-redeem-foundations/spec.md`

## Summary

The wallet gets everything it needs to mint and redeem DigiDollar later, with no screen in this spec.

- **Format record** ([research.md](research.md) R1–R6 for now, and `docs/research/digidollar-mint-redeem-format.md` once the chain checks are done): each mint and redeem rule from DigiByte Core v9.26.7, marked "confirmed on chain" with a txid or "source only".
- **Cryptography layer** (`DigiByte.Crypto/DigiDollar/`, new folder):
  - A pure mint builder and redeem builder that copy Core's output order, scripts, lock time, sequences and fee calculation.
  - A collateral script builder: a NUMS internal key and the Normal and ERR leaves.
  - A vault reader.
  - A collateral calculator and quote check.
  - An emergency-burn calculator.
  - A Normal-leaf script-path signer that uses the untweaked owner key.
  - All of it uses NBitcoin 9.0.5, which is already referenced. No new dependency.
- **Node API** (`DigiByte.NodeApi/DigiDollar/`):
  - The DigiDollar index records vaults, decoded by the cryptography layer's reader so the index and the wallet can't disagree. It rebuilds once (index version 3).
  - Two new public reads: vaults by owner key, and what one vault's redeem needs now.
  - Small fixes to the operator routes.
- **Proof**:
  - Golden vectors from mainnet (and testnet26 where mainnet has none).
  - A regtest suite against a real v9.26.7 node driven by the mock oracle, run as a CI job that blocks merging.
  - One tier-0 round trip on testnet26, recorded.

## Technical Context

**Language/Version**: C# 13 / .NET 10 (`net10.0`) across `DigiByte.Crypto`, `DigiByte.NodeApi` and the tests.

**Primary Dependencies**:
- Existing: NBitcoin 9.0.5 (Taproot builder, `TaprootSpendInfo`, script-path sighash, Schnorr signing); `Microsoft.Data.Sqlite` 10.0.11 in NodeApi.
- None new (research R12).

**Storage**: NodeApi's existing SQLite DigiDollar index, with a new `dd_vault` table (see [data-model.md](data-model.md)). `IndexVersion` goes from 2 to 3, so the index rebuilds once. Nothing new is stored on the wallet side.

**Testing**:
- xUnit in `tests/DigiByte.Crypto.Tests`: golden vectors, every refusal, the reader's malformed inputs, and the calculators.
- `tests/DigiByte.NodeApi.Tests`: index store, reads and reorg, on synthetic blocks plus the golden vectors.
- Regtest suites, opt-in with `DD_REGTEST=1` (category `DdRegtest`), run against the `docker-compose.yml` regtest node through the shared `tests/Shared/RegtestNode.cs` helper; together they are the `digidollar-regtest` CI job:
  - `DigiDollarMintRedeemRegtestTests` (Crypto tests): mints in every tier, redeems, emergency redeems and the rejected cases.
  - `CollateralQuoteRegtestTests` (Crypto tests): `estimatecollateral` against the calculator for 10 tiers × 4 health bands.
  - `DdVaultRegtestReorgTests` (node API tests): the vault index follows `invalidateblock` and `reconsiderblock`.
- `DigiDollarTestnetRoundTripTests`: opt-in with `DD_TESTNET=1`, run by hand once; the result is recorded in the format record.

**Target Platform**:
- Builders and reader: in the browser (Blazor WebAssembly) through `DigiByte.Crypto`, and in tests.
- Node API: the mainnet home node container (`dgb-mainnet` compose project).
- CI: `ubuntu-latest` with Docker.

**Project Type**: A library change (`DigiByte.Crypto`), a web service change (`DigiByte.NodeApi`) and a CI workflow.

**Performance Goals**:
- Builders and reader take well under 50 ms per transaction in WebAssembly. They're pure and allocation-light; there's no target beyond not being noticeable.
- A vaults-by-owner read of 200 keys answers in under 1 s from SQLite (indexed by owner key).
- The index rebuild is about 1.5 h on the home node (FR-028).

**Constraints**:
- Builders, signers and reader are pure: no I/O, no clock, no randomness beyond caller keys and BIP340 nonces (FR-012).
- Never send to mainnet (FR-025).
- No user-reachable change (FR-024).
- Owner keys go only in request bodies, and bodies are never logged.
- Fees are byte-exact with Core's wallet (FR-007b).

**Scale/Scope**:
- About 10 new Crypto types, about 4 NodeApi changes, 2 routes, 1 table, 1 CI job, and at least 6 golden vectors.
- Mainnet has a few hundred vaults today; the index is sized for tens of thousands.

## Constitution Check

*GATE: checked before Phase 0, re-checked after Phase 1.*

| Principle / rule | Assessment | Result |
|------------------|------------|--------|
| I. Self-custody | Owner and funding keys stay on the device. Builders and signers run in `DigiByte.Crypto` in the browser. The node API receives only public owner keys (x-only), the same exposure as `/addresses/utxos`. Fixtures hold public chain data only; tests generate their keys (FR-026). | ✅ Pass |
| II. In-browser cryptography / server roles | Signing happens only in `DigiByte.Crypto`. The node API stays a public-chain relay: it reads vaults and passes the node's figures through. It never builds, signs or broadcasts for a user. The operator `/mint` and `/redeem` routes use the node's own wallet, are operator-key gated, and are never part of a wallet flow (FR-023). | ✅ Pass |
| III. Test-first for Crypto & Wallet | Every new Crypto type comes with tests written first. They cover the golden vectors (happy path) and every FR-009 refusal, plus the reader's malformed paths: truncated, wrong marker, wrong tier, script/payload mismatch, trailing bytes, wrong network (FR-015). The signer has negative tests: a wrong key, the tweaked key used where the untweaked key is needed, a wrong leaf. | ✅ Pass (planned in tasks) |
| IV. Boundary discipline | Builders, reader and calculators live in `DigiByte.Crypto`, the lowest layer that owns the concept. NodeApi already depends on Crypto through `DigiByte.Wallet`, so the index reuses the same reader instead of a second parser (research R9). No new reference direction. | ✅ Pass |
| V. Resilience | No wallet flow uses any of this yet (FR-024). The spec already defines the degraded behaviour for later: no quote and no mint/redeem when the node API is unreachable, and "behind" or "not synced" answers instead of partial lists (FR-019, FR-022). DGB core flows are untouched. | ✅ Pass |
| Content Security Policy | No wallet asset or origin change. | ✅ N/A |
| Secret hygiene | No keys in logs or fixtures. The CI regtest node uses the throwaway regtest credentials already in `docker-compose.yml`. It binds to localhost only, so no repo secrets are needed. | ✅ Pass |
| Auth boundary | The new reads are public GETs/POSTs with no state change, the same class as `/addresses/utxos`, under the same rate limit and size limit (200 keys, `413`). Operator routes keep their key gate. | ✅ Pass |
| Merge gates | The new CI job (`digidollar-regtest`) runs on every pull request, gates itself on the DigiDollar paths inside the job, and is added to `main`'s required checks (FR-013). Flag in the PR: new Taproot script-path signing is security-relevant (Principle II, signing paths). | ✅ Pass. **Flag as security-relevant in the PR** |
| Documentation | Update `docs/HOME_NODE.md` (new reads, index v3 rebuild, quiet-time deploy), `docs/ARCHITECTURE.md` (Crypto DigiDollar folder; the NodeApi index reuses the Crypto reader), and add `docs/research/digidollar-mint-redeem-format.md` (FR-001–FR-005). There are no integrator docs until spec 016 (FR-028). | Planned |
| Spec-Kit workflow | The spec is clarified (7 + 5 review answers). This plan and the tasks are the scope. | ✅ Pass |

**Post-design re-check**:
- Phase 1 added no new project, dependency or reference direction.
- The emergency burn follows FR-018 as revised after `/speckit-analyze` (research R10). The node API takes the emergency ratio (`err_ratio_bps`) and health from the node's `getprotectionstatus`, and applies Core's one-line ceiling division to the vault's principal. The band table, the part that could drift, is never copied into the node API.
- The CI job builds the project's own `docker/digibyted` image, the same one `docker-compose.yml` uses. It downloads the official v9.26.7 release and checks it against the release's SHA256SUMS (research R11). It doesn't pull any third-party image.
- Spec clarifications after `/speckit-analyze` (the "vault" wording; counting owner keys toward the unused-address limit moved to spec 016) change no design. Crypto provides the owner key for any index (contracts/crypto-api.md); choosing and counting the index is spec 016's.
- ✅ Gate passes.

## Project Structure

### Documentation (this feature)

```text
specs/015-digidollar-mint-redeem-foundations/
├── spec.md
├── plan.md              # This file
├── research.md          # Phase 0: Core facts, decisions
├── data-model.md        # Phase 1: entities, index table, states
├── quickstart.md        # Phase 1: how to prove it works
├── contracts/
│   ├── crypto-api.md            # Builder, reader, calculator, signer interfaces
│   ├── vaults-by-owner.md       # POST /api/digidollar/vaults/by-owner
│   └── vault-redeem-needs.md    # GET /api/digidollar/vaults/{txid}/{vout}/redeem-needs
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks (not created here)

docs/research/digidollar-mint-redeem-format.md   # The format record (FR-001–FR-006), written during implementation
```

### Source Code (repository root)

```text
src/DigiByte.Crypto/
├── DigiDollar/                              # NEW folder
│   ├── DigiDollarConsensus.cs               # Tiers, limits, constants, unlock-height rule, network params
│   ├── CollateralScript.cs                  # NUMS key, Normal/ERR leaves, TaprootSpendInfo, P2TR output
│   ├── CollateralCalculator.cs              # Health bands, effective ratio, required, +1% margin, quote check
│   ├── EmergencyBurnCalculator.cs           # ERR ratio bps bands, ceil(principal*10000/bps), 125% cap
│   ├── DigiDollarFeeEstimator.cs            # Core's EstimateTransactionVSize; 0.005 DGB/kB mints, 0.35 DGB/kB redeems; 0.1 DGB floor
│   ├── MintBuilder.cs                       # MintRequest → unsigned mint or refusal
│   ├── RedeemBuilder.cs                     # RedeemRequest → unsigned redeem or refusal
│   ├── DigiDollarSigner.cs                  # Key-path inputs + Normal-leaf script-path (untweaked owner key)
│   ├── VaultReader.cs                       # Raw tx → Mint | Redeem | Neither | Invalid(reason)
│   └── Models/                              # MintRequest, RedeemRequest, VaultFacts, CollateralQuote, BuildResult…
├── Transactions/DigiDollarScripts.cs        # (existing) reuse the DD output and OP_RETURN helpers; add the mint/redeem payload parsers
└── KeyGeneration/DigiDollarKeyDerivation.cs # (existing) expose the untweaked private key for script-path signing

src/DigiByte.NodeApi/
├── DigiDollar/
│   ├── DdIndexStore.cs                      # + dd_vault table, IndexVersion = 3, vault queries
│   ├── DdIndexSync.cs                       # + record vaults from VaultReader on connect, roll back on disconnect
│   ├── DdTxParser.cs                        # mint/redeem path delegates to VaultReader (transfers unchanged)
│   ├── DdMempoolOverlay.cs                  # + pending mints/redeems by owner
│   ├── DdVaultReadHandlers.cs               # NEW: by-owner and redeem-needs handlers
│   └── RpcDdChainSource.cs                  # + getprotectionstatus (health, err_ratio_bps)
└── Endpoints/DigiDollarEndpoints.cs         # + 2 public routes; operator /mint consolidation_pending, state docs

tests/DigiByte.Crypto.Tests/
├── DigiDollar/                              # NEW
│   ├── Vectors/                             # golden-vectors.json (raw hex + facts + source), no keys
│   ├── CollateralScriptTests.cs
│   ├── CollateralCalculatorTests.cs
│   ├── EmergencyBurnCalculatorTests.cs
│   ├── DigiDollarFeeEstimatorTests.cs
│   ├── MintBuilderTests.cs                  # golden + every refusal
│   ├── RedeemBuilderTests.cs                # golden + every refusal
│   ├── DigiDollarSignerTests.cs             # incl. wrong key / tweaked key / wrong leaf
│   ├── VaultReaderTests.cs                  # golden + malformed
│   ├── DigiDollarMintRedeemRegtestTests.cs  # DD_REGTEST=1, real node + mock oracle
│   ├── CollateralQuoteRegtestTests.cs       # DD_REGTEST=1, 10 tiers × 4 health bands vs estimatecollateral
│   └── DigiDollarTestnetRoundTripTests.cs   # DD_TESTNET=1, manual tier-0 round trip (no keys committed)
tests/Shared/RegtestNode.cs                  # NEW: regtest RPC helper, linked into both test projects
tests/DigiByte.NodeApi.Tests/
├── DdVaultIndexTests.cs                     # record, states, reorg, version reset
├── DdVaultReadHandlersTests.cs              # 200-key limit, 413, behind/not-synced, redeem-needs
└── DdVaultRegtestReorgTests.cs              # DD_REGTEST=1, invalidateblock/reconsiderblock

.github/workflows/digidollar-regtest.yml     # NEW CI job (FR-013)
```

**Structure Decision**: The new code goes in a `DigiByte.Crypto/DigiDollar/` folder, so mint and redeem (vaults) sit apart from the existing transfer code in `Transactions/`. Shared script helpers stay in `Transactions/DigiDollarScripts.cs`. NodeApi changes stay inside its existing `DigiDollar/` folder and `DigiDollarEndpoints.cs`. No new project.

## Complexity Tracking

No constitution violations to justify.

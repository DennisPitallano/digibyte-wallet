# Specification Quality Checklist: DigiDollar mint and redeem: wallet service and screens

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-07
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [ ] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- **Open questions resolved by `/speckit-clarify` (2026-12-07)**: FR-010 (the service only reports "merge needed"; merging stays in the Consolidate tool) and FR-026 (collateral always returns to a fresh internal-chain address of the wallet). FR-012 was also settled: a mint is refused while 20 DigiDollar addresses in a row are unused.
- **Implementation details, judged acceptable**: like spec 015, the spec names the node API reads (`collateral/estimate`, `vaults/by-owner`, `redeem-needs`), their `503` causes, Core's rejection reasons, and the owner-key derivation paths. These are the contract this service is defined against (fixed by spec 015 and Core v9.26.7), not choices of how to build it. No language, framework, class or storage design is prescribed.
- **Stakeholders**: the readers are the wallet's maintainers and spec 017's author, so DigiDollar terms (vault, owner key, health, emergency burn) are used after the Background defines them.
- **Value read in the plan**: FR-010 depends on the input count at which Core v9.26.7 answers `consolidation_pending`; the plan reads it from Core's source.
- **Numbering**: the folder uses the DigiDollar series number 016 that spec 015 refers to, although `016-multisig-management-revamp` exists; duplicate prefixes already exist (009, 032).
- **Screens merged (2026-12-07)**: the screens planned for spec 017 and the DigiDollar redesign (design canvas "DigiDollar UI/UX revamp") are now Stories 7 to 10, FR-035 to FR-050 and SC-010 to SC-013. Two new questions for `/speckit-clarify`:
  - FR-041: should mainnet users see tier 0 (1 hour, 1000%, meant for testing and onboarding)?
  - FR-050: who turns the minting switch on: a user-facing toggle, or only the project's release configuration?

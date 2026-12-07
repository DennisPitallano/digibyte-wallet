# Specification Quality Checklist: DigiDollar mint and redeem foundations

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-11-16
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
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

- This is a foundations spec for maintainers, so it names protocol concepts (collateral output, script leaves, data payload, tiers, health factor) and the DigiByte Core calls it depends on, because they are the subject, not an implementation choice. It names no language, library or class.
- Revised 2026-12-07 after the project's own full node went live: the gateway oracle-verification story and the digibyte.io health story are removed; the node's `estimatecollateral` is the quote source, checked by a wallet-side calculator; two public node API reads (positions by owner key, redeem requirement) are added; the operator routes get small corrections. The "What changed in this revision" table in the spec records each change and why.
- No [NEEDS CLARIFICATION] markers. Open facts the research must settle, not spec questions: exact collateral rounding, the minimum DigiDollar output per network, whether mainnet accepts tier 0 (the source says yes), and whether mainnet already has a full redeem, a redeem with change and an emergency redeem to use as vectors.
- Corrected 2026-12-07 after a review against Core v9.26.7 consensus code: emergency redeems use the Normal leaf, the burn is a minimum checked at the mining block's health, redeem lock-time/sequence/output rules added, fees recorded as Core wallet policy, Thaw Day recorded as passed, owner-key and restore rules added (FR-010a, FR-022a).
- Next: `/speckit-plan`.

# Specification Quality Checklist: DigiDollar mint and redeem wallet service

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

- **Two open questions for `/speckit-clarify`**:
  - FR-010: when coins are too fragmented for one mint, does the service build and send the merge itself, or only report "merge needed" and leave it to the existing Consolidate tool?
  - FR-026: may the returned collateral go to an external DGB address the user enters, or only to the wallet's own address?
- **Implementation details, judged acceptable**: like spec 015, the spec names the node API reads (`collateral/estimate`, `vaults/by-owner`, `redeem-needs`), their `503` causes, Core's rejection reasons, and the owner-key derivation paths. These are the contract this service is defined against (fixed by spec 015 and Core v9.26.7), not choices of how to build it. No language, framework, class or storage design is prescribed.
- **Stakeholders**: the readers are the wallet's maintainers and spec 017's author, so DigiDollar terms (vault, owner key, health, emergency burn) are used after the Background defines them.
- **Value read in the plan**: FR-010 depends on the input count at which Core v9.26.7 answers `consolidation_pending`; the plan reads it from Core's source.
- **Numbering**: the folder uses the DigiDollar series number 016 that spec 015 refers to, although `016-multisig-management-revamp` exists; duplicate prefixes already exist (009, 032).

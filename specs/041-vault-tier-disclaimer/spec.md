# Feature Specification: Vault Tier Disclaimer (Bronze, Silver, Gold, Obsidian)

**Feature Branch**: `feat/vault-tier-disclaimer`

**Created**: 2026-12-13

**Status**: Draft

**Input**: User description: "Regarding the vault, users might be confused about the tiers, did we include a disclaimer for it on the help/doc page and the minting page?"

## Current State (checked 2026-12-13)

**No. There is no disclaimer anywhere.**

DigiDollar vaults are shown in four looks, set only by the amount minted: **Bronze** (under $500, including the $100 trial), **Silver** ($500 to $999), **Gold** ($1,000 to $2,499) and **Obsidian** ($2,500 and up). The look shows up on the Mint screen's Amount step (a badge such as "Gold vault" and on each quick-pick amount), on the vault door while a vault is sealed, and on the vault cards, rows, vault detail, redeem and reminder screens.

What the wallet says about these looks today:

- **Mint screen**: shows the badge and the metal names on the quick picks, with no explanation.
- **DigiDollar guide** (`/help/digidollar`): never mentions Bronze, Silver, Gold or Obsidian. Its only use of "tiers" is the **Lock periods** table, which is a different thing (how long DGB is locked and the collateral ratio).
- **Help page, DigiDollar topic**: six questions (what it is, how to mint, how much DGB, how to redeem, what if the price falls, which wallets). None mentions the vault looks.

Why this can confuse people:

1. Names like Gold and Obsidian sound like membership levels. Users may expect better terms, lower fees, priority, extra safety or rewards from a "higher" vault. None exists: every vault has the same rules, fee and protection.
2. The wallet uses "tier" for two unrelated things: the vault's look (from the amount) and the lock period (from the length picked). A user can easily think picking Gold changes the lock or the ratio, or that a longer lock makes a "better" vault.
3. Users may think the look is recorded on the DigiByte blockchain or seen by other wallets. It is only how this wallet draws the vault.

## Clarifications

### Session 2026-12-13

- Q: Should the vault list, vault detail and redeem screens also explain the vault looks, or only Mint, the guide and Help? → A: Also the vault detail screen, with one info button next to the look's name that opens the same explanation as the Mint screen; the vault list and redeem screens get nothing.
- Q: Should the Mint screen's one-line note show on every mint, or stop once read? → A: Always shown whenever a badge is shown; it can't be dismissed and nothing is remembered.
- Q: What exact wording should the Mint screen's one-line note use? → A: "The vault's look follows the amount. Every vault has the same rules, fee and protection."
- Q: How should the support-questions measure (SC-006, "drop to near zero") be judged? → A: Dropped; the five-person check before release (SC-001, SC-002) measures understanding instead.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Understand the vault look while minting (Priority: P1)

A user enters an amount on the Mint screen and sees "Silver vault". Next to the badge they can see, in one short line, that the look only reflects the amount and changes nothing about the vault. They can open a slightly longer explanation without leaving the Mint screen.

**Why this priority**: The Mint screen is where the user sees the badge while making a decision that locks DGB for up to 10 years. A wrong belief here ("Gold gets better terms, so I'll mint more") directly affects how much they lock.

**Independent Test**: Show the Amount step with $1,000 entered to five people who have not used DigiDollar. Each can answer "Does a Gold vault get anything a Bronze vault doesn't?" correctly ("No") from the screen alone.

**Acceptance Scenarios**:

1. **Given** a user on the Mint screen's Amount step with an amount entered, **When** the vault badge is shown, **Then** a short note next to it says the look comes from the amount only and that every vault has the same rules, fee and protection.
2. **Given** the user changes the amount from $400 to $600, **When** the badge changes from Bronze to Silver, **Then** the note stays visible and stays true without changing its wording.
3. **Given** a user who wants more detail, **When** they open the note's "more" control, **Then** they see the four looks with the amount at which each starts, and a statement that the look is not the lock period, is not recorded on the blockchain and gives no extra benefit, and they can close it and continue where they were.
4. **Given** a user on the 1-hour trial, **When** the Bronze badge is shown, **Then** the same note is shown.
5. **Given** a user using a screen reader, **When** they reach the badge, **Then** the note is read with it.

---

### User Story 2 - Find the answer in the DigiDollar guide (Priority: P1)

A user who has seen "Obsidian vault" on one of their vaults opens the DigiDollar guide to find out what it means. The guide explains the four looks, the amount for each, and that they are only a picture of the amount. It also says plainly that the looks are not the same as lock periods.

**Why this priority**: The guide is where the wallet sends people to learn DigiDollar. A user who goes there with this question and finds nothing is left to guess.

**Independent Test**: Ask five users "What's the difference between a Gold vault and a 1-year lock?" With the guide open, each finds the answer in under 60 seconds.

**Acceptance Scenarios**:

1. **Given** a user in the guide, **When** they read the chapter about their vault, **Then** they find a section titled along the lines of "Bronze, Silver, Gold and Obsidian vaults" that shows the four looks, the amount at which each starts, and says the look changes nothing about the vault.
2. **Given** a user reading the guide's Lock periods section, **When** they read it, **Then** a one-line note says the lock period is not the vault's look, and links to the section about the looks.
3. **Given** a user who reached the guide from the Mint screen's "more" control, **When** the guide opens, **Then** it opens at the section about the looks.
4. **Given** the guide's mint demonstration shows a vault badge (today it doesn't; see research R8), **When** the badge is shown, **Then** the same short note as on the real Mint screen is shown with it. While the demonstration shows no badge, this scenario passes by having no note in the demonstration.

---

### User Story 3 - Find the answer on the Help page (Priority: P2)

A user searches or browses the Help page's DigiDollar topic for "Gold vault" or "vault tier". They find a question that answers it in two or three sentences and links to the guide's section.

**Why this priority**: Fewer users look here than in the guide, but it is where people search first. It is a small addition.

**Independent Test**: Search Help for "gold", "tier" and "obsidian": each finds the new question.

**Acceptance Scenarios**:

1. **Given** a user on the Help page, **When** they open the DigiDollar topic, **Then** one question asks what Bronze, Silver, Gold and Obsidian mean, and the answer says they reflect the amount only, are not lock periods, give no extra benefit, and links to the guide's section.
2. **Given** a user searching Help for "tier", "bronze", "silver", "gold" or "obsidian", **When** results are shown, **Then** the new question is among them.

---

### Edge Cases

- **Amount exactly on a boundary** ($500, $1,000, $2,500): the guide and Help say "from $X", matching the look the Mint screen shows for that amount.
- **Amount field empty or below the minimum**: the Amount step still shows the Bronze badge (as it does today), so the note shows too and stays true. (Corrected during planning: the badge is never hidden; see research R7.)
- **Spanish and any later language**: every new line is translated; the metal names use the same words as the badges.
- **Narrow phones**: the short note fits under or beside the badge without pushing the amount field or the Next button off the first screen on a 360-pixel-wide phone.
- **Changing the boundaries later**: the guide, Help and Mint screen show the same amounts as the rule that picks the look, so they can't drift apart.
- **Existing vaults**: vaults minted before this change keep their look; only the explanation is added.
- **DigiDollar turned off for the user**: the guide and Help still explain the looks (the guide is always reachable); the Mint screen isn't shown.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Wherever the Mint screen shows the vault-look badge, it MUST show this note, in English: "The vault's look follows the amount. Every vault has the same rules, fee and protection." (Spanish: a faithful translation using the badges' metal names where needed). The note MUST show on every mint, can't be dismissed, and the wallet stores nothing about whether it was read.
- **FR-002**: The Mint screen MUST offer a way to read more about the looks without losing anything entered; the longer explanation MUST name the four looks with the amount at which each starts, and say that the look (a) is not the lock period, (b) does not change the fee, collateral ratio, unlock date or protection, (c) is not recorded on the blockchain and other wallets may not show it, and (d) gives no reward or priority.
- **FR-003**: The longer explanation MUST link to the guide's section about the looks.
- **FR-004**: The DigiDollar guide MUST have a section about the four looks, in the chapter about the user's vault, with the same facts as FR-002 and a picture of each look as it appears in the wallet.
- **FR-005**: The guide's Lock periods section MUST say in one line that lock periods are not the vault's look, and link to the section in FR-004.
- **FR-006**: The guide's section in FR-004 MUST be reachable by a direct link that opens the guide scrolled to it.
- **FR-007**: The guide's mint demonstration MUST show the same short note as FR-001 wherever it shows the badge.
- **FR-008**: The Help page's DigiDollar topic MUST include a question about what Bronze, Silver, Gold and Obsidian mean, with a short answer covering FR-002's facts and a link to the guide's section; Help search for "tier", "bronze", "silver", "gold" or "obsidian" MUST find it.
- **FR-009**: All amounts quoted in the Mint screen explanation, the guide and Help MUST come from the same rule that picks the look, so they always match.
- **FR-010**: All new text MUST be available in every language the wallet ships (today English and Spanish), using the same metal names as the badges.
- **FR-011**: The short note MUST be read by screen readers together with the badge, and the "more" control MUST be keyboard reachable and labelled.
- **FR-012**: The wording MUST NOT imply that any look is better, safer or rarer than another, and MUST avoid the word "tier" for the looks in new text, so it isn't confused with lock periods. The one exception is the Help question (FR-008), which uses the word once, in quotes («niveles» in Spanish), as the term people search for, and its answer corrects it.
- **FR-013**: Nothing about how vaults are minted, priced, locked or redeemed changes; this feature only adds explanations.
- **FR-014**: The vault detail screen MUST show one labelled info button next to the vault's look name that opens the same longer explanation as FR-002 (with the link of FR-003); closing it returns the user to the vault unchanged. The vault list and redeem screens MUST NOT get a note or button.

### Key Entities

- **Vault look**: How the wallet draws a vault, picked from the amount minted: Bronze, Silver, Gold or Obsidian, each with a starting amount. Display only.
- **Lock period**: The length the user picks (1-hour trial, or 30 days to 10 years), which sets the collateral ratio and unlock date. Unrelated to the look.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In a check with at least five people new to DigiDollar, at least 4 in 5 answer "Does a Gold vault get anything a Bronze vault doesn't?" correctly from the Mint screen alone, without opening anything.
- **SC-002**: In the same check, at least 4 in 5 correctly say that the vault's look and the lock period are different things after reading the guide.
- **SC-003**: A user can go from the Mint screen's badge to the guide's section about the looks in 2 taps or fewer, and back to the Mint screen with their amount still entered.
- **SC-004**: Help search for each of "tier", "bronze", "silver", "gold" and "obsidian" finds the new question (5 of 5).
- **SC-005**: The amounts shown in the Mint screen explanation, the guide and Help match the badge the Mint screen shows at $499, $500, $999, $1,000, $2,499 and $2,500 (6 of 6, in both languages).

## Assumptions

- "Tiers" in the request means the four vault looks (Bronze, Silver, Gold, Obsidian). The lock periods, also called tiers in the code, are already explained in the guide's Lock periods table; this feature only adds a one-line cross-note there.
- "Help/doc page" means both the Help page's DigiDollar topic and the DigiDollar guide (`/help/digidollar`).
- The looks stay as they are (names, colours, amounts). Renaming or removing them is out of scope.
- An inline note plus an optional longer explanation is the right weight: a blocking pop-up or an extra confirmation step would slow every mint for a cosmetic detail.
- The vault list and redeem screens also show the look; they get no note, to keep rows uncluttered. The vault detail screen gets an info button (FR-014) so users who see a look after minting, including on vaults minted before this change, can find out what it means.
- The guide's existing visuals (vault door in each metal) are reused for the pictures in FR-004.

# Feature Specification: DigiDollar Menu Mode

**Feature Branch**: `feature/039-digidollar-shell-menu` (to be created from `main` when implementation starts)

**Created**: 2026-12-10

**Status**: Draft

**Input**: User description: "for DigiDollar dashboard, should we also give a dedicated shell menu like the multisig?"

## Context

The DigiDollar hub (spec 016, FR-035 to FR-039) opens from the DigiDollar card on the wallet's home. It is one screen with three in-page tabs, Overview, Vaults (only when minting is on or the wallet has a vault) and Activity, and below it sit Mint, Send, Receive, a vault's own screen and Redeem. Each of those has a back control that returns to the tab it came from.

The app's own menu does not change on any DigiDollar screen. It stays the personal wallet's menu: Wallet, Activity, Scan, Request and More, as a floating bar on phones and as a side rail on wide screens. That causes the same problems spec 026 found inside shared wallets, before shared wallets got their own menu mode:

- **Two controls with one name and two meanings.** On the hub's Activity tab, the in-page "Activity" sits above the menu's "Activity", which opens DigiByte history. The hub's Scan action scans to pay in DigiDollar; the menu's Scan, a few centimetres below, scans to pay in DGB.
- **No "you are here".** No menu tab is marked as current on any DigiDollar screen, because DigiDollar belongs to none of the five. The only sign of where the person is comes from the page title.
- **Leaving is easy, coming back is not.** Tapping Wallet leaves DigiDollar entirely. Getting back means scrolling the home screen to the DigiDollar card. From a vault's screen, reaching Activity takes two taps (Back, then the tab).
- **The page spends its top on navigation.** The in-page tab strip takes a row of the screen that a menu already provides.

The shared-wallet menu mode (spec 026) solved this by keeping the menu's five positions but pointing them at the shared wallet while one is open, with a name tab above the bar as the way out. The address of the screen decides the mode, so a reload or a link straight to a screen shows the right menu.

This feature is a navigation pass only. It does not change what DigiDollar can do, the minting switch, what is stored, or what leaves the device.

## Recommended direction *(answer to the question in the request)*

**Should DigiDollar get its own menu like multisig?** Yes, as a DigiDollar mode of the same menu, not as a different menu. The menu keeps its shape and its five positions, so nothing moves under the thumb. While a DigiDollar screen is open, the positions act on DigiDollar:

| Position | Personal wallet (today) | On a DigiDollar screen (proposed) |
|----------|-------------------------|-----------------------------------|
| 1 | Wallet | Overview (the DigiDollar hub) |
| 2 | Activity | Activity (DigiDollar history) |
| 3 | Scan | Scan (same scanner; a DigiDollar address opens DigiDollar Send with the recipient filled in) |
| 4 | Request | Vaults, with a count of vaults ready to redeem; Receive when Vaults is hidden |
| 5 | More | More (unchanged) |

A "DigiDollar" name tab above the bar, like the shared wallet's name tab, says where the person is and takes them back to their wallet in one tap.

Why this is better than leaving the menu alone:

- It removes the two "Activity" and two "Scan" controls with different meanings on one screen; the Overview's own Scan button goes too, since the menu's Scan now does the same thing.
- The menu shows where the person is, and position 1 takes them to the top of DigiDollar, not out of it.
- The in-page tab strip goes away: the hub's three tabs become menu positions, so the hub gains a row and every DigiDollar screen, including a vault's own screen, is one tap from Overview, Vaults and Activity.
- It is the pattern people already learn in shared wallets, so the app has one rule: "inside something, the menu acts on that thing, and the name tab gets you out."

Why it is a smaller step than for multisig: a shared wallet holds other funds and other signers, so its menu mode also needs a switcher between wallets. DigiDollar belongs to the active wallet and there is only one of it, so the name tab needs no list: it leads straight back.

Why not a different menu (for example a top tab bar or a menu with other positions): a menu that changes shape is disorienting, and a second navigation style would be the only one of its kind in the app.

## Clarifications

### Session 2026-12-10

- Q: Should DigiDollar get its own menu mode? → A: Yes, a DigiDollar mode of the existing menu, as recommended (FR-001).
- Q: What does menu position 4 show when Vaults is hidden? → A: Receive, mirroring Request in the personal menu (FR-005).
- Q: Should the Overview's action row stop showing actions the menu now offers? → A: Remove Scan from the row; keep Receive, Send and Mint (FR-012).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - The menu knows I am in DigiDollar (Priority: P1)

A person opens DigiDollar from their wallet's home. The menu changes to Overview, Activity, Scan, Vaults and More, a "DigiDollar" name tab appears above it, and Overview is marked as current. They tap Activity in the menu and see DigiDollar history, not DGB history. On no DigiDollar screen are there two controls with the same name and different meanings.

**Why this priority**: This is the whole point of the request. Without it, nothing else in this spec applies.

**Independent Test**: Open each DigiDollar screen (hub on each tab, a vault, Redeem, Mint, Send, Receive) on a phone-sized and a wide window, and check the menu's labels, which position is current, and that every position opens a DigiDollar destination (or More).

**Acceptance Scenarios**:

1. **Given** the person is on their wallet's home, **When** they open the DigiDollar card, **Then** the menu shows Overview, Activity, Scan, Vaults (or Receive when Vaults is hidden) and More, with Overview marked current and the "DigiDollar" name tab above it.
2. **Given** the person is on the DigiDollar hub, **When** they tap Activity in the menu, **Then** DigiDollar's activity opens and Activity is marked current.
3. **Given** the person is on a vault's own screen, **When** they look at the menu, **Then** Vaults is marked current, and tapping Overview or Activity opens that destination in one tap.
4. **Given** the person reloads any DigiDollar screen or opens one from a link, **When** it appears, **Then** the menu is already in DigiDollar mode, with the same position marked as before.
5. **Given** a DigiDollar screen, **When** the in-page content is shown, **Then** it contains no tab strip of Overview, Vaults and Activity, since the menu now carries them.

---

### User Story 2 - Leave and come back without losing my place (Priority: P1)

From any DigiDollar screen, one tap on the "DigiDollar" name tab takes the person back to their wallet's home, and the menu returns to Wallet, Activity, Scan, Request, More. Back from a DigiDollar screen still goes where it went before this feature.

**Why this priority**: A menu mode is only safe if leaving it is obvious and one tap. Spec 026 made the same requirement for shared wallets.

**Independent Test**: From each DigiDollar screen, tap the name tab and check the destination and menu; then use the browser's or device's Back from each screen and check it matches spec 016 FR-039.

**Acceptance Scenarios**:

1. **Given** any DigiDollar screen, **When** the person taps the "DigiDollar" name tab, **Then** their wallet's home opens and the personal menu returns.
2. **Given** a vault's own screen opened from the Vaults position, **When** the person uses the screen's back control or the browser's Back, **Then** they return to Vaults, as today.
3. **Given** the person switches to another wallet while on a DigiDollar screen, **When** the switch completes, **Then** they land on that wallet's home with the personal menu.
4. **Given** the person is on a DigiDollar screen, **When** they open More and pick Settings, **Then** Settings opens with the personal menu.

---

### User Story 3 - Scan pays in the right currency (Priority: P2)

In DigiDollar mode the menu's Scan pays in DigiDollar: scanning a DigiDollar address opens DigiDollar Send with the recipient filled in. A code that is not DigiDollar's still goes where it goes from the personal menu, and the person is told when that means leaving DigiDollar.

**Why this priority**: It removes the most costly confusion (paying in the wrong asset), and with the hub's own Scan action removed (FR-012), the menu's Scan is the one way to scan from the hub.

**Independent Test**: In DigiDollar mode, scan or paste a DigiDollar address, a `digidollar:` code with an amount (the amount is ignored), a DGB address and a Digi-ID code, and check each destination and message.

**Acceptance Scenarios**:

1. **Given** DigiDollar mode, **When** the person scans a DigiDollar address (bare, or inside a `digidollar:` code), **Then** DigiDollar Send opens with the recipient filled in and the amount left for the person to enter.
2. **Given** DigiDollar mode, **When** the person scans a DigiByte address, **Then** DGB Send opens as it does from the personal menu, and a short message says they are leaving DigiDollar to pay in DGB.
3. **Given** DigiDollar mode, **When** the person scans a code the wallet cannot open, **Then** the same "can't open that code" message appears as from the personal menu, and nothing opens.

---

### User Story 4 - See ready vaults from the menu (Priority: P3)

When one or more vaults are ready to redeem, the Vaults position carries a count, the same number the hub's "ready to redeem" pill shows, so the person sees it from every DigiDollar screen.

**Why this priority**: Useful, but the hub already shows ready vaults; this repeats it where the person's eye is.

**Independent Test**: With a wallet that has 0, 1 and 2 vaults ready to redeem, open each DigiDollar screen and check the count and its accessible label.

**Acceptance Scenarios**:

1. **Given** two vaults are ready to redeem, **When** any DigiDollar screen is open, **Then** the Vaults position shows "2" and its accessible name says two vaults are ready to redeem.
2. **Given** no vault is ready, **When** any DigiDollar screen is open, **Then** the Vaults position shows no count.

---

### Edge Cases

- **DigiDollar not available for this wallet** (a watch-only wallet, or DigiDollar hidden for this wallet): the DigiDollar screens already turn the person away; the menu stays personal and never shows DigiDollar mode without the DigiDollar screen behind it.
- **The hub cannot load** (first load failed, node unavailable, DigiDollar not active yet): the menu is still in DigiDollar mode, so the person can reach Activity, Receive through Overview, or leave with the name tab.
- **Minting switched off and no vaults** (today's default for most wallets, spec 016 FR-002, FR-035): Vaults is hidden; position 4 is Receive (FR-005).
- **Vaults appear while open** (a vault is found during a rescan, or minting is switched on): position 4 changes from Receive to Vaults without a reload, and the current position stays correct.
- **The person is on Vaults when Vaults becomes hidden**: they are moved to Overview, as the hub does today.
- **Screens that already hide the menu** (for example while a mint or redeem is being sealed, if they do): they keep hiding it; this feature does not make the menu appear where it was hidden.
- **The DigiDollar key export screen under Settings**: it is a Settings screen, not a DigiDollar screen, and keeps the personal menu.
- **A multisig code scanned in DigiDollar mode**: it opens the multisig destination exactly as from the personal menu (shared-wallet mode takes over there).
- **The one-time "Digi-ID and Settings moved" tip**: it is not shown in DigiDollar mode, as it is not shown in shared-wallet mode.
- **Language change while in DigiDollar mode**: the menu's labels change with the rest of the app.

## Requirements *(mandatory)*

### Functional Requirements

**Mode**

- **FR-001**: The app MUST present a DigiDollar mode of its menu on every DigiDollar screen: the hub on each of its tabs, a vault's own screen, Redeem, Mint, Send, Receive and the Core vaults screen.
- **FR-002**: Whether a screen is in DigiDollar mode MUST be decided by which screen is open alone (subject to FR-004), so a reload, a link straight to the screen, and the browser's Back and Forward always show the same menu for the same screen.
- **FR-003**: Screens that are not DigiDollar screens, including the DigiDollar key export under Settings, MUST keep the personal menu. Shared-wallet screens MUST keep the shared-wallet menu (spec 026).
- **FR-004**: DigiDollar mode MUST only show when the DigiDollar screen behind it is shown to this wallet. When DigiDollar is not available for the active wallet, the personal menu MUST stay.

**Positions**

- **FR-005**: In DigiDollar mode the menu MUST keep its five positions and present, in order: Overview (the hub), Activity (DigiDollar history), Scan, Vaults, More. When Vaults is hidden by spec 016 FR-035, position 4 MUST instead be Receive (DigiDollar Receive), mirroring Request in the personal menu, so the menu always has five positions. When Vaults becomes shown, position 4 MUST change to Vaults, and Receive stays reachable from the hub's own Receive action.
- **FR-006**: Exactly one position MUST be marked current when the screen belongs to one: Overview on the hub's overview; Activity on DigiDollar activity; Vaults on the Vaults list, a vault's own screen, Redeem and the Core vaults screen. Receive MUST mark position 4 when position 4 is Receive. A screen under a place (Mint, Send, and Receive while position 4 is Vaults) MUST mark the place it was opened from (its `from`: Activity, or Vaults while shown), and Overview otherwise, so one place is always marked. *(Revised 2026-12-10 after the UX review: marking none left those screens with no "where am I" cue.)*
- **FR-007**: The hub MUST no longer show its in-page Overview / Vaults / Activity tab strip; the menu replaces it. Each destination MUST keep its own address, so links to a tab keep working.
- **FR-008**: The back control of every screen below the hub, and the browser's Back, MUST keep returning where spec 016 FR-039 says.
- **FR-009**: More MUST behave as it does in the personal menu.

**Scan**

- **FR-010**: In DigiDollar mode, Scan MUST use the same scanner as the personal menu (including paste-first on desktop). A DigiDollar address, bare or inside a `digidollar:` code, MUST open DigiDollar Send with the recipient filled in, without putting the address in the address bar. Any amount or other parameter in the code MUST be ignored: the wallet has no DigiDollar payment request format yet, so the person always enters the amount.
- **FR-011**: Any other code scanned in DigiDollar mode MUST go where it goes from the personal menu. When that leaves DigiDollar to pay in DGB, the person MUST be told so in a short message.
- **FR-012**: The Overview's action row MUST no longer show Scan, since the menu's Scan does the same thing in DigiDollar mode. Receive, Send and Mint MUST stay in the row whatever position 4 holds, so the row never changes shape with the menu. Send's own scan button inside DigiDollar Send is unchanged.

**Leaving and identity**

- **FR-013**: In DigiDollar mode a name tab reading "DigiDollar", with the DigiDollar mark, MUST sit above the menu (above the side rail on wide screens, as the shared wallet's name tab does). Tapping it MUST open the active wallet's home and return the personal menu.
- **FR-014**: DigiDollar mode MUST be visibly distinguishable from personal mode by more than colour alone, and the menu's accessible name MUST say it is DigiDollar navigation. The name tab's accessible name MUST say it leads back to the wallet, by name.
- **FR-015**: Changing the active wallet while in DigiDollar mode MUST end it and open the newly active wallet's home.
- **FR-016**: The DigiDollar card on the wallet's home MUST remain the way in. This feature MUST NOT add a DigiDollar tab to the personal menu.

**Counts**

- **FR-017**: The Vaults position MUST show the number of vaults ready to redeem, the same number as the hub's "ready to redeem" pill, capped at "99+", with an accessible label saying what is waiting, and no count when there are none. It MUST update without reopening the app and MUST NOT make a network call of its own.

**Layouts**

- **FR-018**: Phones MUST show DigiDollar mode in the floating bottom bar, and wide screens in the side rail, with the same positions in the same order. The page MUST leave room for the name tab so it never covers content, as in shared-wallet mode.
- **FR-019**: The native mobile apps MUST show the same menu as the web app on the same screen.
- **FR-020**: Every new label MUST be translated in every language the app ships, and the menu MUST never show a raw translation key.

### Key Entities

- **Menu mode**: which menu a screen gets: personal, shared wallet (spec 026), or DigiDollar (this spec). Decided from the screen alone.
- **DigiDollar destination**: one of Overview, Activity, Vaults, or Receive in position 4 when Vaults is hidden (FR-005), each with its own address and the menu position it marks.
- **Ready-to-redeem count**: the number of the active wallet's vaults ready to redeem, already known to the hub.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On 100% of DigiDollar screens, no two visible controls share a name and lead to different places (checked on every DigiDollar screen at phone and wide widths).
- **SC-002**: From any DigiDollar screen, Overview, Activity and (when it is shown) Vaults are each reachable in one tap (today two from a vault's own screen).
- **SC-003**: From any DigiDollar screen, the wallet's home is reachable in one tap, on the name tab.
- **SC-004**: On every DigiDollar screen that belongs to a destination, exactly one menu position is marked current; today none is.
- **SC-005**: Reloading or opening by link any DigiDollar screen shows the DigiDollar menu with the same position marked, in 100% of tries.
- **SC-006**: In a moderated test, at least 9 of 10 people asked to "see your DigiDollar history, then go back to your DGB balance" do both without hesitation or a wrong turn.
- **SC-007**: Scanning a DigiDollar address from the menu in DigiDollar mode opens DigiDollar Send in 100% of tries; never DGB Send.

## Assumptions

- The DigiDollar mode follows the rules spec 026 set for shared-wallet mode (same five positions, name tab above the bar, mode decided from the screen), so people learn one pattern.
- DigiDollar addresses can be told apart from DigiByte ones when scanned (their own version bytes and checksum). The wallet does not make or define a DigiDollar payment request with an amount (DigiDollar Receive's QR code is the bare address), so prefilling an amount is out of scope until such a format exists.
- Whether a mint or redeem sealing screen hides the menu is unchanged by this feature.
- The hub's Overview content (balance, actions, vault cards, recent activity) is unchanged apart from losing the tab strip and the Scan action (FR-012); its "See all" link to Vaults stays.
- Minting stays off by default (spec 016 FR-002, FR-050), so for most wallets today Vaults is hidden and position 4 shows Receive for them (FR-005).
- Out of scope: a DigiDollar entry in the personal menu or More list, changes to the home screen's DigiDollar card, and any change to DigiDollar features themselves.

# Feature Specification: Seasonal & Holiday Themes

**Feature Branch**: `037-seasonal-holiday-themes`

**Created**: 2026-12-02

**Status**: Draft

**Input**: User description: "help me add season/holidays themes for the app, like for this month of December and future holidays. Using your GOD mode UI/UX Skills and other relevant skills. Add theme relevant to the holidays we start this December holiday. Add a animations graphics related to holidays. Backround, mascots. CTAs, Cards etc. surprise me" — follow-up: "this can be turn on and off"

## Overview

The wallet dresses up for the season. In December it becomes a **Winter Holidays** wallet: soft snowfall over a deep-night background, a string of DigiByte-blue lights along the top of the screen, a wallet card with a frosted edge, buttons with a faint glow, and Baku in a Santa hat and coat. On Christmas Eve and Christmas Day, received payments arrive as small wrapped gifts that unwrap into the amount. At midnight on New Year's Eve, a short fireworks show runs once. On 10 January, the wallet marks **DigiByte's birthday** (the genesis block, 10 January 2014).

Each season comes from a **season calendar**, so new holidays can be added later without redesigning the app. Seasonal dressing is purely visual and never gets in the way of money. Balances, amounts, addresses, warnings and confirmation steps always look and read exactly as they do now, and sensitive screens (seed phrase, send confirmation, signing) stay calm.

Seasonal themes have an **on/off switch** in Settings. When they are off, the wallet looks exactly as it does today.

## Clarifications

### Session 2026-12-02

- Q: How should Baku's seasonal outfits be made: complete costumed images per pose, or accessories laid over his existing poses? → A: Hybrid: full costumed images for the 3 most-seen poses (greeting, idea, celebrating); accessory overlays (hat, scarf and so on) on his other friendly poses
- Q: What has to be ready during this December, and what can come later? → A: Two drops: Drop 1 by about 12 Dec 2026 (Stories 1, 2, 3 and 5); Drop 2 by about 22 Dec 2026 (Story 4); the other seasons in Story 6 in January 2027
- Q: Besides turning seasonal themes on and off, should users be able to choose or preview a season themselves? → A: No. There is only an on/off switch, and the season always follows the calendar
- Q: Which seasons should the January 2027 calendar include after Winter Holidays, New Year and DigiByte's birthday? → A: Keep the current list: Lunar New Year, Valentine's and Halloween. More can be added later
- Q: The wallet collects no usage data, so how should we judge whether the seasonal themes were a success? → A: Public feedback only (GitHub issues, community channels, social posts). No in-app measuring

### Session 2026-12-03

- Q: Accessories made separately and laid over Baku look like flat stickers on his 3D render. Should his other friendly poses still wear overlays? → A: No. Baku is re-rendered in full costume with an image model, in his own 3D style. Only costumed renders are used; a pose without one shows his everyday look. This replaces the hybrid answer of 2026-12-02
- Q: Should the unlock page stay calm? → A: No. The unlock page shows the season like any other page, since it shows no secret or amount. Seasonal moments still wait until the wallet is unlocked, and the quick-unlock sheet over another page stays calm
- Q: Should the calendar grow beyond the first six seasons now? → A: Yes. Add Easter (Good Friday to Easter Monday), Diwali (Dhanteras to Bhai Dooj) and US Thanksgiving (Thursday to Sunday). Baku wears a costume in each, as in the other seasons (bunny ears at Easter, a festive jacket and turban with a diya at Diwali, a harvest hat and vest at Thanksgiving). This replaces the 2026-12-02 answer that kept the list at six
- Q: What else should a season dress? → A: The unlock page greets the user for the season, winter dusts snow on the PIN boxes, and a received payment plays a short seasonal flourish after the usual chime (only when app sounds are on)

## User Scenarios & Testing *(mandatory)*

### User Story 1 - The wallet feels festive in December (Priority: P1)

A user opens the wallet any day from 1 to 30 December. Without changing anything, the wallet shows the Winter Holidays theme:

- a winter-night background with gentle snowfall,
- a string of softly twinkling lights across the top of the main screens,
- a frosted, snow-dusted edge on the wallet balance card and the main content cards,
- primary call-to-action buttons (Send, Receive, Request) with a warm seasonal accent,
- Baku in a Santa hat and coat in his greeting, tip and celebrating poses.

A small seasonal greeting appears on Home ("Happy holidays from Baku") until the user dismisses it. Everything works exactly as before.

**Why this priority**: This is the month the user asked for, and it delivers the core value right away. On its own, it is a shippable MVP for this December.

**Independent Test**: Set the device date to 15 December, open Home, Send, Receive and Activity in light and dark appearance, and check that every themed element appears, that all balances, amounts and actions are unchanged and readable, and that sending and receiving still complete normally.

**Acceptance Scenarios**:

1. **Given** seasonal themes are on and today is between 1 and 30 December, **When** the user opens Home, **Then** the winter background, falling snow, string lights, frosted balance card, seasonal button accents and winter Baku are shown.
2. **Given** the Winter Holidays theme is active, **When** the user views their balance, **Then** the balance, fiat value and every amount are exactly as readable as without the theme (same text, same contrast or better, nothing drawn on top).
3. **Given** the Winter Holidays theme is active, **When** the user opens the seed-phrase reveal, the send-confirmation step or any other calm screen in FR-011 (signing steps and QR codes), **Then** no moving decoration is shown on that screen. At most, a static seasonal accent may appear outside the content area.
4. **Given** the seasonal greeting has been dismissed, **When** the user comes back to Home later in the same season, **Then** the greeting does not appear again.
5. **Given** the device uses light appearance, **When** the Winter Holidays theme is active, **Then** the theme uses a light variant (for example, a frosty daylight background) rather than forcing a dark background.

---

### User Story 2 - Users can turn seasonal themes on and off (Priority: P1)

In Settings, under Appearance, the user finds a **Seasonal themes** switch. It is on by default. Turning it off immediately returns the app to its normal look on every screen, and the choice is remembered on that device. Turning it back on immediately brings back the current season's theme, if there is one. Next to the switch, the user sees which season is active now ("Winter Holidays · until 30 Dec") or, outside any season, which one is next.

**Why this priority**: The user asked for it directly, and it is needed for comfort and accessibility. Some people don't want decoration on a money app.

**Independent Test**: During an active season, switch the setting off and on and check that the whole app changes immediately, with no reload. Restart the app and check that the choice is kept.

**Acceptance Scenarios**:

1. **Given** a season is active and the switch is on, **When** the user turns it off, **Then** all seasonal visuals, animations, Baku outfits and seasonal greetings disappear immediately on every screen.
2. **Given** the user turned seasonal themes off, **When** they close and reopen the app, **Then** the themes stay off.
3. **Given** the switch is off, **When** a new season begins, **Then** no seasonal visuals appear until the user turns the switch back on.
4. **Given** no season is active today, **When** the user opens the Seasonal themes setting, **Then** it says that no season is active and names the next one and its start date.

---

### User Story 3 - Baku dresses for the season (Priority: P1)

Baku changes his outfit with each season, so the mascot users already know feels part of the celebration. In December he wears a Santa hat and coat. On New Year he wears a gold party hat and vest and holds a sparkler. On DigiByte's birthday he wears a party hat and vest with a cupcake. Later seasons bring a red silk Tang jacket and cap for Lunar New Year, a heart vest and top hat for Valentine's, and a witch hat and cape for Halloween. His greeting, tip (idea) and celebrating poses, the ones users see most, appear in the season's outfit, in the same pose and at the same size as today. His other poses stay everyday until a costumed version of them is made.

When Baku is warning the user (guardian warnings and critical messages), he **takes the costume off**. He appears in his normal guard or protective pose, so a warning never looks playful.

**Why this priority**: Baku is the face of the app. Changing his outfit is the most noticeable and most personal part of a seasonal theme, and it was asked for directly.

**Independent Test**: Set the device date to 15 December and visit every screen where Baku appears. Check that each friendly pose wears the winter outfit, that a guardian warning (for example, revealing the seed phrase) shows the normal guard pose, and that turning seasonal themes off returns Baku to his everyday look immediately.

**Acceptance Scenarios**:

1. **Given** the Winter Holidays season is active and themes are on, **When** Baku appears in a greeting, tip or celebrating pose, **Then** he wears the winter outfit (Santa hat and coat) in that same pose, and any other pose shows his everyday look, with nothing laid on top of him.
2. **Given** a season is active, **When** Baku shows a guardian warning or critical message, **Then** he appears in his normal, costume-free pose.
3. **Given** the season's outfit for a particular pose is not available, **When** that pose is shown, **Then** Baku's normal pose is shown instead, never a blank space or a different pose.
4. **Given** seasonal themes are turned off, or the season ends, **When** Baku next appears, **Then** he is in his everyday look.
5. **Given** Baku is set to Off, **When** a season is active, **Then** no Baku imagery appears, costumed or not, and warnings still show as text.

---

### User Story 4 - Holiday moments that surprise (Priority: P2)

On a few special days, the wallet does one small, delightful thing:

- **Gift-wrapped receives (24–25 December)**: an incoming payment's "received" notice appears as a wrapped gift that unwraps to show "+N DGB received". It plays once per payment, and tapping it skips straight to the amount.
- **New Year's midnight (31 December → 1 January)**: if the wallet is open at local midnight, or opened for the first time on 1 January, a short fireworks show plays once with "Happy New Year from Baku". It lasts no more than about 4 seconds and can be skipped with a tap.
- **DigiByte's birthday (10 January)**: Home shows a birthday banner, "DigiByte turns 13 today 🎂" (the age is counted from the genesis block, 10 January 2014), with a little confetti once, and Baku in a party hat.
- **Snow-globe easter egg (Winter Holidays)**: tapping Baku's winter pose several times in a row makes a short flurry of snow swirl around him, like a shaken snow globe.

**Why this priority**: This is the "surprise me" part. Each moment is optional polish on top of the theme from Story 1, and each one can be built and tested on its own.

**Independent Test**: For each moment, set the device date and time to the trigger (for example, 24 December with an incoming payment, or 31 December at 23:59:50), then check that the moment plays once, can be skipped, and does not repeat on the next visit.

**Acceptance Scenarios**:

1. **Given** today is 24 or 25 December and themes are on, **When** a new payment is received, **Then** its received notice is shown as an unwrapping gift that ends on the same amount text as the normal notice.
2. **Given** the wallet is open on 31 December, **When** the device clock passes local midnight, **Then** the fireworks moment plays once and does not play again that year.
3. **Given** today is 10 January, **When** the user opens Home, **Then** the birthday banner shows DigiByte's correct age, and its confetti plays once that day.
4. **Given** any moment is playing, **When** the user taps it or presses Escape, **Then** it ends immediately and the screen behind it is fully usable.

---

### User Story 5 - Baku's Holiday Security Countdown (Priority: P2)

From 13 to 24 December, Baku shares one short **holiday safety tip a day** on Home, counting down to Christmas Eve. Examples: "Nobody from support will ever ask for your seed phrase", "Double-check addresses — gift-card scams spike in December", and "Back up your seed before you travel". The tips fit Baku's role as guardian and the season's real scam risks. Each tip can be dismissed, and tips the user missed are not stacked up.

**Why this priority**: It turns decoration into real value for users, but it isn't needed for the theme itself.

**Independent Test**: Step the device date through 13–24 December and check that one different tip appears each day, that dismissing it hides it, and that no tip appears outside the countdown or when Baku is set to Off.

**Acceptance Scenarios**:

1. **Given** today is within 13–24 December and Baku is set to Full, **When** the user opens Home, **Then** that day's tip appears, labelled with how many days remain (for example, "3 days to go").
2. **Given** the user skipped several days, **When** they open Home, **Then** only today's tip appears.
3. **Given** Baku is set to Guardian only or Off, or seasonal themes are off, **When** the user opens Home during the countdown, **Then** no countdown tip appears.

---

### User Story 6 - Future seasons from a season calendar (Priority: P3)

After December, the wallet moves on through a yearly calendar of seasons, each with its own background, accent colour, Baku outfit and one signature animation:

| Season | Dates (local) | Feel |
|--------|---------------|------|
| Winter Holidays | 1–30 Dec | Snowfall, string lights, Baku in a Santa hat and coat; gift-wrapped receives on 24–25 Dec |
| New Year | 31 Dec – 2 Jan | Midnight sky, gold sparkle, fireworks moment, Baku in a gold party hat and vest |
| DigiByte Birthday | 10 Jan | Party hat Baku with a cupcake, confetti, birthday banner |
| Lunar New Year | Lunar New Year's day and the following 14 days, to the Lantern Festival (the date changes every year); its first day always shows Lunar New Year | Red-and-gold lanterns that sway gently, Baku in a Tang jacket and cap |
| Valentine's | 12–14 Feb | Floating hearts, Baku in a heart vest and top hat |
| Easter | Good Friday to Easter Monday (the date changes every year) | Lilac and spring green, drifting petals, a painted-egg topper, Baku in bunny ears and a pastel vest |
| Halloween | 15–31 Oct | Moonlit background, small bats, Baku in a witch hat and cape |
| Diwali | Dhanteras to Bhai Dooj, five days around the main day (the date changes every year); inside Halloween it wins as the shorter season | Deep indigo and marigold, a row of flickering diyas, rising embers, Baku in a festive jacket and turban holding a diya |
| Thanksgiving | US Thanksgiving Thursday to Sunday; in a year it reaches 1 December it wins that day over Winter Holidays | Warm harvest colours, tumbling maple and oak leaves, Baku in a harvest hat and vest |

New seasons can be added to the calendar later without changing how existing screens are built.

**Why this priority**: The user asked for "future holidays". The December season (P1) shows the experience works, and the rest of the calendar extends it.

**Independent Test**: Set the device date inside each season listed above and check that the matching theme is shown, and that it is not shown the day after the season ends.

**Acceptance Scenarios**:

1. **Given** today falls inside a season in the calendar, **When** the user opens the app, **Then** that season's theme is shown.
2. **Given** a season ended yesterday and no other season is active, **When** the user opens the app, **Then** the normal look is shown.
3. **Given** two seasons' dates overlap, **When** the user opens the app, **Then** only one theme is shown, chosen by a fixed priority (shorter or more specific seasons win over longer ones).

---

### Edge Cases

- **Reduced motion**: when the device asks for reduced motion, every seasonal animation (snow, lights twinkle, fireworks, confetti, unwrap, swaying lanterns) is replaced by a still version. The look stays, the movement does not.
- **Low-power devices and battery**: animations pause when the app is in the background and must not make scrolling noticeably slower. On devices that struggle, the theme falls back to its still version.
- **Device clock wrong or changed**: the season follows the device's local date. Moving the clock forward or back changes the season the next time the app is opened or brought back to the foreground. One-off moments are tracked per year, so changing the clock cannot make them repeat endlessly within one year.
- **Time zones and midnight**: "midnight" means local midnight on the device. A user who travels across time zones does not see the fireworks twice in the same year.
- **Offline**: all seasonal art is part of the app, so themes show fully offline and never wait on the network.
- **Images fail to load**: if a seasonal image or Baku outfit fails to load, the normal image or the plain background is shown instead, never an empty box.
- **Warnings and errors during a season**: Baku warning and critical messages keep their normal colours and wording. A season may dress Baku's outfit, but never the warning colour, icon or text.
- **Multisig, DigiDollar and DigiPay screens**: these get the same background and card treatment as other main screens. Signing and confirmation steps follow the calm-screen rule.
- **Spanish**: every seasonal greeting, tip and label is available in English and Spanish, matching the app's current languages.
- **Sounds**: if the user has app sounds turned on, holiday moments may play a short seasonal sound. If sounds are off (the default), they are silent.
- **First-ever receive**: if a user's first-ever payment arrives on 24–25 December, the existing first-receive celebration takes precedence. It may wear the season's decoration, but it is not replaced by the gift unwrap.

## Requirements *(mandatory)*

### Functional Requirements

**Season calendar and selection**

- **FR-001**: The app MUST keep a season calendar listing each season's name, local start and end dates (including seasons whose dates change each year, such as Lunar New Year), visual identity, Baku outfit, signature animation, and any one-off moments.
- **FR-002**: The app MUST pick the active season from the device's local date when it starts and whenever it returns to the foreground. When seasons overlap, the more specific one wins under a fixed priority.
- **FR-003**: When no season is active, the app MUST look exactly as it does without this feature.
- **FR-004**: The calendar MUST contain exactly the nine seasons in User Story 6: Winter Holidays, New Year, DigiByte Birthday, Lunar New Year, Valentine's, Easter, Halloween, Diwali and Thanksgiving. Other holidays (for example Eid) are out of scope for this feature and can be added later. Adding a new season MUST NOT require changes to individual screens.

**On/off control**

- **FR-005**: Settings → Appearance MUST offer a "Seasonal themes" on/off switch, on by default. This switch is the only seasonal control: users MUST NOT be able to pick, pin or preview a season, and the active season always follows the calendar (FR-002).
- **FR-006**: Changing the switch MUST take effect immediately on every screen, without reloading, and the choice MUST be remembered on the device across restarts.
- **FR-007**: Next to the switch, Settings MUST show the active season and its end date, or "No season right now" with the next season and its start date.
- **FR-008**: Seasonal themes MUST work with every existing appearance choice (light, dark, follow device), with a matching variant for each. They MUST NOT change the user's appearance choice.

**Visual dressing**

- **FR-009**: An active season MUST be able to dress the following: the app background, a decoration layer behind content (for example, snow, lights, hearts or lanterns), the wallet balance card, main content cards, primary call-to-action buttons, the bottom navigation accent, and Baku's outfit (which also dresses empty states, where Baku appears in his no-funds pose).
- **FR-010**: Seasonal dressing MUST NOT cover, overlap, blur or recolour balances, amounts, addresses, QR codes, transaction details, form fields, or warning or error messages. All text MUST still meet the app's current contrast level (WCAG 2.1 AA minimum) with the theme active.
- **FR-011**: The seed phrase, PIN entry for a send or a signature (including the quick-unlock sheet), send or sign confirmation, and QR display or scan screens MUST show no moving decoration while a season is active. The unlock page is not a calm screen; it is dressed like any other page.
- **FR-012**: Decoration layers MUST NOT catch taps or clicks. Every control MUST behave exactly as it does without the theme.
- **FR-013**: When the device asks for reduced motion, every seasonal animation MUST be replaced by a still version.
- **FR-014**: Seasonal animations MUST pause while the app is hidden or in the background.

**Baku**

- **FR-015**: Every season MUST define a Baku outfit. Wherever Baku appears in a friendly (non-warning) pose during an active season, he MUST be shown in that season's outfit, in the same pose, size and position as his everyday look.
- **FR-015a**: Every season's outfit MUST include full costumed images for Baku's three most-seen poses: greeting, idea (tips) and celebrating. Each costumed image MUST be a complete render of Baku in the costume, in his own 3D style, never accessories laid over his everyday image. Baku's other friendly poses (welcome, thinking, approve, open-arms, no-funds, support) MAY get costumed renders later; until then they show his everyday look.
- **FR-015b**: If a pose has no costumed image, or the costumed image fails to load, Baku's everyday version of that same pose MUST be shown, without a half-drawn costume.
- **FR-015c**: Guardian warnings and critical messages MUST always show Baku in his everyday guard, protective, locked or error pose, with no seasonal costume.
- **FR-015d**: Baku's outfit MUST change together with the rest of the theme: immediately when the Seasonal themes switch changes, and the next time the app opens or returns to the foreground after a season starts or ends.
- **FR-016**: Baku's existing modes MUST still apply. When Baku is Off, no seasonal Baku imagery, seasonal greeting or countdown tip is shown, but the background and card dressing still follow the Seasonal themes switch.
- **FR-017**: Seasonal greetings and countdown tips MUST be dismissible, MUST NOT be warnings, and MUST never appear in place of, or ahead of, a guardian warning.

**Holiday moments**

- **FR-018**: On 24–25 December, a received-payment notice MUST be shown as an unwrapping gift that ends on the same amount text as the normal notice. It plays once per payment and can be skipped by tapping.
- **FR-019**: The New Year's fireworks moment MUST play at most once per year, MUST last no more than about 4 seconds, and MUST be skippable by a tap or Escape.
- **FR-020**: On 10 January, Home MUST show a DigiByte birthday banner with the correct number of years since 10 January 2014. Its confetti plays at most once that day.
- **FR-021**: During the Winter Holidays season, tapping Baku five times in a row MUST trigger a short snow-globe flurry around him. It does nothing under reduced motion except an optional still frost sparkle.
- **FR-022**: From 13 to 24 December, Home MUST show one holiday safety tip per day (12 different tips) with the number of days remaining, while Baku is set to Full.
- **FR-023**: One-off moments MUST be recorded on the device so that each plays no more than its stated limit, even if the app is restarted.

**Language, offline and privacy**

- **FR-024**: All seasonal text MUST be provided in every language the app supports (English and Spanish today).
- **FR-025**: All seasonal art and sounds MUST ship with the app and work fully offline. No seasonal content may be loaded from a third party.
- **FR-026**: The feature MUST NOT send any data off the device. The on/off choice and the one-off moment records stay on the device.
- **FR-027**: Seasonal sounds, if any, MUST play only when the user has app sounds turned on.

### Key Entities

- **Season**: a named period in the season calendar, with local start and end dates (fixed, or worked out for each year), a priority for overlaps, a light and a dark visual identity, a Baku outfit set, a signature animation, and optional greeting text.
- **Holiday Moment**: a one-off event inside a season (gift unwrap, fireworks, birthday confetti, snow globe, countdown tip), with a trigger (date, time or user action), a repeat limit (once per payment, day or year), and a still alternative for reduced motion.
- **Seasonal Preference**: the per-device on/off choice for seasonal themes (default on).
- **Baku Outfit**: a season's costume for Baku (for example, a Santa hat and coat), made up of full costumed renders of the greeting, idea and celebrating poses. Poses it doesn't cover fall back to the everyday pose.
- **Moment Record**: a per-device note of which one-off moments have already played and when, used to enforce repeat limits.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On any date from the day Drop 1 reaches users (SC-010) until 30 December 2026, and from 1 to 30 December in every later year, with default settings, 100% of main screens (Home, Send, Receive, Request, Activity, DigiDollar, Settings) show the Winter Holidays theme, with no action needed from the user.
- **SC-002**: Turning the Seasonal themes switch on or off changes the whole app's look within 1 second, and the choice is still in place after a restart in 100% of test runs.
- **SC-003**: With any season active, 100% of balance, amount, address and warning text meets WCAG 2.1 AA contrast, and none of it is covered by decoration.
- **SC-004**: Sending, receiving and requesting take the same number of steps and the same time (±5%) with a season active as without one.
- **SC-005**: Scrolling the main screens on a mid-range phone stays smooth (no visible stutter) with seasonal animation running. With reduced motion requested, there is no seasonal movement at all.
- **SC-006**: Each one-off moment plays no more than its stated limit in 100% of test runs, including across restarts and clock changes within the same year.
- **SC-007**: By 15 January 2027, most public reactions to the seasonal look (GitHub issues, community channels and social posts) are positive, and fewer than 5 GitHub issues ask to remove or change the theme. Success is judged from public feedback only; the app measures nothing (FR-026).
- **SC-008**: Every season in the calendar appears on its first day and is gone the day after it ends, in 100% of date-based test runs.
- **SC-009**: During the Winter Holidays season, 100% of friendly Baku appearances on the main screens show the winter outfit, and 100% of guardian warnings show the costume-free pose.
- **SC-010**: Drop 1 (winter theme, on/off switch, Baku outfits, safety tip countdown) reaches users by 12 December 2026. Drop 2 (gift unwrap, New Year fireworks, DigiByte birthday banner, snow-globe easter egg) reaches users by 22 December 2026. The remaining seasons in the calendar are available before Lunar New Year 2027 begins.

## Assumptions

- "December holidays" is framed broadly as **Winter Holidays** (snow, lights, gifts, Baku in winter clothes) so the theme feels inclusive for a global user base. Christmas-specific touches (gift-wrapped receives) are limited to 24–25 December.
- Dates follow the device's local calendar and time. There is no server-side season schedule (this keeps the feature offline-friendly and free of backend dependencies).
- The default is **on**, because the user wants the theme to show this December. Users who prefer a plain look can turn it off in one tap.
- The theme is decoration only. It never changes wording, flows, fees, limits or security behaviour.
- New seasonal art (Baku outfits, backgrounds, decorations) will be created to match the existing Baku poses and the DigiByte blue palette. Each season needs three full costumed poses (greeting, idea, celebrating), re-rendered from the matching everyday pose with an image model (prompts in `tools/seasonal-art/PROMPTS.md`) so his look, shape and size stay the same. The first 18 were made with Gemini in December 2026. If an outfit for a pose isn't ready, the normal pose is shown (FR-015b), so seasons can ship before every pose has an outfit.
- Guardian warnings deliberately keep Baku costume-free, because a playful outfit on a scam or seed-phrase warning would weaken the warning.
- DigiByte's age on its birthday is counted from the genesis block on 10 January 2014 (13 years on 10 January 2027).
- Lunar New Year dates for upcoming years come from a published table included with the app, which covers at least the next 10 years.
- Delivery is phased. Drop 1 contains User Stories 1, 2, 3 and 5. Drop 2 contains User Story 4. User Story 6 (the other seasons) follows in January 2027. Each drop must be complete and usable on its own: Drop 1 without any holiday moments, and Drop 2 without any of the later seasons.
- Seasonal themes apply to the wallet app only. The DigiPay merchant checkout is out of scope for this release.
- Users who have set the app to Spanish see Spanish seasonal text. Other languages follow when the app adds them.

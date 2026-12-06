# Feature Specification: Node API Status Page & Test Console

**Feature Branch**: `038-nodeapi-status-console`

**Created**: 2026-12-06

**Status**: Draft

**Input**: User description: "can we have a UI for nodeapi.dgbwallet.app for node status and testing call"

## Context

nodeapi.dgbwallet.app serves the wallet's own DigiByte node API. Since the home-node move, the node runs on the operator's own machine and the public name reaches it through a forwarding service. Today, the only way to see whether the node is healthy is to read the raw health response or open the hosting and machine logs. Opening the address in a browser shows nothing useful, and the interactive API reference is only switched on in local development. So checking "is the node up, synced and reachable from outside?" or "does this endpoint answer?" needs a terminal and hand-written requests.

This feature adds a page on the node API's own address that shows the node's state at a glance, plus a console for sending test requests to its endpoints.

## Clarifications

### Session 2026-12-06

- Q: Who should be able to use the test console on the public site? → A: Status page and console are open to everyone; public endpoints work for anyone, operator-only endpoints need the operator key.
- Q: Should the console be able to send requests that change the node or its wallet? → A: No. The console only reads; state-changing requests are listed for reference but cannot be sent.
- Q: Besides the node health figures, what else should the status page show? → A: Time since the last block, mempool size, and the DigiDollar oracle price with its age.
- Q: How should the public site protect the home node from heavy use? → A: One shared status reading taken at most every few seconds serves every viewer; console requests are limited per visitor (30 per minute); requests from the wallet and DigiPay are not affected.
- Q: Should the status page and console be offered in Spanish as well as English, like the wallet? → A: English only.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See node status at a glance (Priority: P1)

The operator, or anyone checking whether the wallet's node is the cause of a problem, opens nodeapi.dgbwallet.app in a browser. They see one page that says whether the node is healthy, syncing, starting or unreachable, along with the network (mainnet or testnet), the node version and whether it is the recommended one, the current block height against the best known header, how far behind it is, the number of peers, whether the transaction index is ready, how long ago the last block arrived, how many transactions are waiting in the mempool, whether DigiDollar support is on and healthy (healthy means active, its index caught up with the node, and the oracle price not stale) with the current oracle price and how old it is, the running build, and when the data was last checked. The page refreshes itself, so it can be left open during a sync or a restart.

**Why this priority**: This is the most common need: after a restart, a power cut at home or a network change, the operator wants to know straight away whether the public node is back and caught up. It also lets a user or supporter rule the node in or out when the wallet misbehaves.

**Independent Test**: Open the node API's root address in a browser while the node is (a) running and current, (b) syncing, (c) stopped. Each time, the page shows the matching state and figures without any other tool.

**Acceptance Scenarios**:

1. **Given** the node is running and within 3 blocks of the best header, **When** a visitor opens the node API's root address, **Then** the page shows a clear "Healthy" state with height, headers, lag, peers, version, network, transaction index state and build.
2. **Given** the node is catching up, **When** the page is open, **Then** it shows "Syncing" with blocks behind and a progress percentage, and the figures update on their own without a reload.
3. **Given** the page is open and the node then stops answering, **When** the next automatic refresh happens, **Then** the page switches to "Unreachable" within 30 seconds, keeps the last known figures greyed out with the time they were seen, and does not show a blank or broken page.
4. **Given** the node is running a version older than the recommended one, **When** the page loads, **Then** it shows a visible warning next to the version.
5. **Given** DigiDollar support is turned on, **When** the page loads, **Then** it shows the DigiDollar health state (for example, whether the index is caught up); **Given** it is off, **Then** the page says so rather than showing an error.
6. **Given** the node is running, **When** the page loads, **Then** it shows the time since the last block and the mempool transaction count; **Given** DigiDollar support is on, **Then** it also shows the oracle price and its age, flagged as stale when the price is older than the oracle's normal update window.

---

### User Story 2 - Try a public endpoint from the browser (Priority: P2)

A developer or the operator wants to check that a specific endpoint answers correctly through the public address, for example the balance of an address, a block by height, or a transaction's status. On the same site they pick the endpoint from a list grouped by area (blockchain, address, transaction, network, DigiDollar, system), fill in the parameters in labelled fields (or a request body for POST endpoints, prefilled with an example), send the request, and see the status code, how long it took and the formatted response. They can copy the equivalent command-line request to reproduce it elsewhere.

**Why this priority**: After status, the next question is usually "does this call work from outside?". Being able to answer it from a browser, on any device, without writing a request by hand makes diagnosing wallet problems much faster. It depends on nothing in Story 1 apart from sharing the site.

**Independent Test**: Open the console, choose "block height", send it, and confirm the response matches the height on the status page. Choose "address balance", enter a known address, and confirm the returned balance.

**Acceptance Scenarios**:

1. **Given** the console is open, **When** the user picks an endpoint, **Then** they see its method, path, a one-line description, its parameters with names and types, and whether it needs the operator key.
2. **Given** the user has filled in the required parameters, **When** they send the request, **Then** the console shows the status code, the response time and the response formatted and readable, with long responses scrollable and collapsible.
3. **Given** a required parameter is empty or a body is not valid, **When** the user tries to send, **Then** the console points out the field before sending anything.
4. **Given** a request returns an error (for example 400 for an invalid address or 503 when the node is down), **When** the response arrives, **Then** the console shows the status and the error message as returned, clearly marked as an error.
5. **Given** a request has been sent, **When** the user chooses "copy as command", **Then** a ready-to-run command-line request for the same call is copied, with no operator key included in it.

---

### User Story 3 - Test operator-only endpoints with the operator key (Priority: P3)

The operator wants to try an endpoint that is closed to the public (for example peers, mempool details, or wallet-scoped DigiDollar reads such as balance and positions). They paste the operator key into a field on the console, which is used only for requests they send from that browser tab. This one key opens both the operator-only routes and the wallet-scoped DigiDollar routes; the console labels them separately ("operator" and "wallet-scoped") but treats them the same. Endpoints that need the key are marked as such; without a key they show as locked, and sending one anyway shows the 401/503 answer the API gives.

**Why this priority**: Useful for maintenance, but used rarely and only by the operator, so it can come after the public console. It also carries the most risk, so it stays narrow.

**Independent Test**: With no key entered, send "peers" and see it refused. Enter the operator key, send it again and see the peer list. Close the tab, reopen the console and confirm the key is gone.

**Acceptance Scenarios**:

1. **Given** no key is entered, **When** the user sends an operator-only request, **Then** the console shows the refusal the API returns and explains that this endpoint needs the operator key.
2. **Given** the operator key is entered, **When** the user sends an operator-only read request, **Then** the response is shown as for public endpoints.
3. **Given** the key was entered, **When** the tab is closed or the user chooses "forget key", **Then** the key is no longer held anywhere in the browser.
4. **Given** the chosen endpoint changes node or wallet state (for example send, mint, redeem, rescan, stop, invalidate block, import key), **When** the user opens it, **Then** the console shows its description and parameters marked "read-only console: cannot be sent from here", offers no send button even with the operator key entered, and still offers "copy as command" so the operator can run it from a terminal.

---

### Edge Cases

- The Node API answers but its DigiByte node does not: the status page (open or freshly loaded) shows "Unreachable: node not answering".
- The forwarding service is up but the home machine, and so the Node API, is off: the pages cannot load fresh, so the forwarding service shows a small built-in "Node API offline" page for the page addresses only (API addresses keep answering exactly as today). A status page that is already open shows "Unreachable: Node API not reachable", which is different from the node not answering.
- The forwarding service itself is down: nothing on the site can load; this is out of the page's control and is noted in Assumptions.
- The node is starting and still loading its block index: show "Starting" rather than "Unreachable".
- The health check is slow: the page shows that a check is in progress and does not stack up overlapping checks.
- A response is very large (for example a full block): the console shows it without freezing the page and offers to collapse or download it.
- A response is not JSON (plain text or empty): the console shows it as text and says so.
- The user sends many requests quickly: after 30 console requests in a minute, further console requests are refused until the minute passes; the console shows how long to wait and does not retry on its own.
- Many people have the status page open at once: they all see the same shared reading, so the node is asked for its status no more often than with one viewer.
- Someone opens the page on a phone: status figures and the console must be usable on a narrow screen.
- The operator key is wrong: show the 401 answer without echoing the key.
- The site is opened over an address other than nodeapi.dgbwallet.app (for example node.dgbwallet.app or a local run): requests go to the same address the page was loaded from.

## Requirements *(mandatory)*

### Functional Requirements

**Status page**

- **FR-001**: The node API's root address MUST show a human-readable status page instead of an empty or error response when opened in a browser.
- **FR-002**: The status page MUST show the overall state (Healthy, Syncing, Starting, Unreachable), network, node version, whether the version meets the recommended one, block height, best header, blocks behind, sync progress, peer count, transaction index readiness, DigiDollar state (on/off and health), time since the last block, mempool transaction count, the DigiDollar oracle price with its age (when DigiDollar is on), build identifier and the time of the last check.
- **FR-002a**: If one of these figures cannot be fetched while the node itself answers, the page MUST show that figure as unavailable and keep showing the rest; one failed figure MUST NOT turn the whole page to "Unreachable".
- **FR-003**: The status page MUST refresh its data automatically every 15 seconds (fixed, not configurable) without reloading the page, and MUST let the user pause and resume auto-refresh and refresh by hand.
- **FR-004**: When a refresh fails, the page MUST show "Unreachable", keep the last known values marked as stale with their time, and recover on its own when the node answers again. It MUST say which part is down: the DigiByte node not answering (the Node API answered) or the Node API itself not reachable (a proxy error or no answer at all).
- **FR-005**: The status page MUST use only information the API already makes public (node health, DigiDollar health, mempool summary, oracle price); it MUST NOT show peer addresses, file paths, credentials, wallet contents or anything the API keeps behind the operator key.

**Test console**

- **FR-006**: The site MUST offer a test console listing the API's endpoints grouped by area, each with method, path, short description, parameters and whether it needs the operator key.
- **FR-007**: The endpoint list MUST be generated from the API's own description of its routes, so that new or changed endpoints appear without a separate manual update.
- **FR-008**: The console MUST let the user fill in path and query parameters in labelled fields and edit a request body for POST endpoints, prefilled with a valid example where one exists.
- **FR-009**: The console MUST validate required fields and body syntax before sending and point out what is missing.
- **FR-010**: After a request, the console MUST show the status code, the response time, the response headers on demand and the response body, formatted when it is JSON and shown as text otherwise.
- **FR-011**: The console MUST offer "copy as command" producing an equivalent command-line request, never including the operator key (a placeholder is shown instead).
- **FR-012**: The console MUST keep a short history (last 20 requests) of the current browser session so a request can be re-run or compared; history MUST NOT include the operator key.
- **FR-013**: All requests MUST be sent to the same address the page was loaded from.

**Operator key and safety**

- **FR-014**: The console MUST let the operator enter the operator key for the current tab only; the key MUST NOT be saved across tabs or visits, sent anywhere other than with requests the user sends, shown in plain text after entry, logged or included in history or copied commands.
- **FR-015**: The page and console MUST NOT add any new way past the API's existing protection: operator-only and wallet-scoped endpoints MUST still need the key exactly as they do today.
- **FR-016**: The console MUST be read-only: endpoints that change node or wallet state (sending or minting funds, redeeming, importing keys, generating addresses, rescanning, stopping the node, invalidating or reconsidering blocks, mining, broadcasting) MUST be listed for reference but MUST NOT be sendable from the console, with or without the operator key, on any network. "Copy as command" remains available for them.
- **FR-017**: The status page and console MUST be available on the public deployment, not only in local development.
- **FR-018**: The pages MUST NOT load scripts, fonts or other resources from third parties, and MUST NOT include analytics or tracking.

**General**

- **FR-019**: The status page and console MUST be usable on phone and desktop screen widths and readable in light and dark themes.
- **FR-019a**: The status page and console MUST be in English only; no language switch is offered.
- **FR-019b**: Every control MUST be usable by keyboard alone, and the node's state MUST be conveyed in words as well as colour.
- **FR-020**: Adding the site MUST NOT change the paths, responses, timings or protection of any existing API endpoint used by the wallet or DigiPay.
- **FR-021**: The status page MUST be served from one shared reading of the node's state, taken at most once every 5 seconds no matter how many viewers there are; every viewer sees that reading and its time.
- **FR-022**: Requests sent from the console MUST be limited to 30 per minute per visitor; past the limit the console MUST say how long to wait. This limit MUST apply only to requests sent from the console, never to the wallet's or DigiPay's own requests.

### Key Entities

- **Node status snapshot**: The state of the node at one check: overall state, network, version and recommended version, blocks, headers, lag, peers, transaction index readiness, time since last block, mempool transaction count, DigiDollar state, oracle price and its age, build and check time.
- **Endpoint description**: One API route as listed in the console: area, method, path, description, parameters (name, place, type, required), example body, whether it needs the operator key, and whether it changes state.
- **Test request**: One call made from the console: endpoint, filled-in parameters and body, time sent, status code, duration and response. Lives only in the current browser session.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: The operator can tell whether the public node is healthy and caught up within 5 seconds of opening the address, without any other tool.
- **SC-002**: When the node stops or comes back, the status page reflects the change within 30 seconds (one 15-second page refresh, plus the shared reading's 5-second age and 10-second time limit) in 100% of tries.
- **SC-003**: A first-time user can send a working "address balance" request from the console and read the result in under 1 minute.
- **SC-004**: Every endpoint the API exposes appears in the console, with 0 endpoints missing after the API adds a route.
- **SC-005**: No operator-only endpoint returns data without the operator key when called through the console, checked for every gated route.
- **SC-006**: The operator key never appears in copied commands, request history, page storage that outlives the tab, or server logs, checked by inspection after a test session.
- **SC-007**: Response times and results of existing wallet-facing endpoints are unchanged after release (no measurable slowdown).
- **SC-008**: With 100 viewers keeping the status page open, the node receives no more status checks than with one viewer.
- **SC-009**: A visitor sending console requests as fast as possible gets no more than 30 through in any minute, while the wallet's own requests in the same period are all answered.

## Assumptions

- The operator is the main user; other visitors (developers, supporters) may see the status page and try public endpoints, which are already public today. No login is added; the existing operator key is the only access control.
- The site is served by the node API itself on its own address, so it is reachable whenever the API is, and from local runs as well. Loading the pages fresh needs the home machine to be on; when it is off, the forwarding service shows only a small "Node API offline" page; it is not part of the wallet app.
- If the forwarding service in front of the home node is down, the page cannot load at all; external uptime monitoring is out of scope.
- The figures shown come from information the API already makes public (node health, DigiDollar health, mempool summary and oracle price); no new data about the node is collected and no history of status over time is kept (charts over time are out of scope for this version).
- Apart from the new console limit (FR-022), the existing rate limits and cross-site access rules keep their limits and rules. One thing changes: behind the forwarding service, the usage-counter limit and the faucet limit currently see every visitor as the same address; once the real visitor address is passed through (needed for FR-022), they count per visitor, as they were always meant to. The console sends requests from the same address, so no new cross-site access is opened.
- The development-only interactive API reference may remain for local use; this console is the public, safe way to try calls.
- Default refresh interval is 15 seconds; history keeps the last 20 requests per tab.
- Constitution check: the site is a read and test surface for a public-chain relay; it handles no user keys or seeds, is not part of any signing flow and is not a dependency of any core wallet flow (Principles I, II, V). The operator key it may carry is the server's own access key, held only in the tab.

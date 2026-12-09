// Vaults page (/vaults and /vaults/{mintTxid}/{vout}). Every DigiDollar vault on chain from GET /api/digidollar/vaults,
// what they add up to from /vaults/summary, and one vault from /vaults/{mintTxid}/{vout}, drawn the way the DigiByte
// Wallet draws its own vaults (src/DigiByte.Web: DdVaultRow, DdVaultDoor, DdVaultStatus, DdVaultText). Values today use
// the node's oracle price from /api/digidollar/stats.
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self'); explorer links are plain links.
// Stores nothing. Owner keys never reach this page: the endpoints don't give them.

const REFRESH_MS = 30000;
const BLOCK_SECONDS = 15;
const PAGE_SIZE = 20;
const EXPLORER_TX = { mainnet: "https://digiexplorer.info/tx/" };

const $ = (id) => document.getElementById(id);
const isNum = (v) => typeof v === "number" && isFinite(v);

const DETAIL = /^\/vaults\/([0-9a-fA-F]{64})\/(\d+)\/?$/.exec(location.pathname);
const view = { state: "", page: 1, sort: "newest", q: "", look: "grid" }; // look: a grid of safes (the default) or list rows
const ctx = { price: null, supplyCents: null, network: null }; // USD per DGB, from the node
let inFlight = false;
let timer = null;
let doorCount = 0;

// ---------------------------------------------------------------- words (the wallet's DdVaultText, in English)

const fmtInt = (n) => (isNum(n) ? n.toLocaleString("en-US") : "–");
const fmtUsd = (cents) => `$${(cents / 100).toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const fmtUsdWhole = (dollars) => `$${Math.round(dollars).toLocaleString("en-US")}`;
const fmtCompact = (n) => n.toLocaleString("en-US", { notation: "compact", maximumFractionDigits: 1 });

/** Whole DGB from 1,000 up, else up to two places (DdVaultText.DgbTotal). */
function fmtDgb(sats) {
  const dgb = sats / 1e8;
  return dgb >= 1000 ? Math.round(dgb).toLocaleString("en-US") : dgb.toLocaleString("en-US", { maximumFractionDigits: 2 });
}

/** Under $500 bronze, $500 silver, $1,000 gold, $2,500 and up obsidian (DdVaultText.Tier). */
function tierOf(cents) {
  if (cents >= 250000) return "obsidian";
  if (cents >= 100000) return "gold";
  if (cents >= 50000) return "silver";
  return "bronze";
}
const TIER_NAMES = { bronze: "Bronze vault", silver: "Silver vault", gold: "Gold vault", obsidian: "Obsidian vault" };
const LEVEL_NAMES = { bronze: "Bronze", silver: "Silver", gold: "Gold", obsidian: "Obsidian" };
const LEVEL_RANGES = { bronze: "under $500", silver: "$500 to $999", gold: "$1,000 to $2,499", obsidian: "$2,500 and up" };

/** A wait under a day: "40 min", else whole hours, "3 h" (DdVaultText.Soon). */
function soon(seconds) {
  const minutes = Math.ceil(seconds / 60);
  return minutes < 60 ? `${Math.max(1, minutes)} min` : `${Math.round(minutes / 60)} h`;
}

/** 172,800 blocks → "30 days"; 240 → "1 hour". */
function fmtLock(blocks) {
  if (!isNum(blocks)) return "–";
  const s = blocks * BLOCK_SECONDS;
  if (s < 86400) { const h = Math.round(s / 3600); return `${h} hour${h === 1 ? "" : "s"}`; }
  const days = s / 86400;
  if (days >= 365) { const y = Math.round(days / 365); return `${y} year${y === 1 ? "" : "s"}`; }
  return `${Math.round(days)} days`;
}

/** The pill's look and words (DdVaultText.StatusKind and State). A redeem in the mempool shows as Opening. */
function statusOf(v) {
  if (v.state === "redeemed") return { kind: "redeemed", text: "Redeemed" };
  if (v.pendingRedeemTxid) return { kind: "redeeming", text: "Opening" };
  if (v.state === "unlockable") return { kind: "ready", text: "Ready to redeem" };
  const secs = Math.max(0, v.blocksToUnlock) * BLOCK_SECONDS;
  const days = secs / 86400;
  if (days < 1) return { kind: "locked", text: `Unlocks in about ${soon(secs)}` };
  const d = Math.ceil(days);
  return { kind: "locked", text: d === 1 ? "Unlocks in 1 day" : `Unlocks in ${d.toLocaleString("en-US")} days` };
}

/** A date in local time: the date alone, or with the time when under two days away (DdVaultText.UnlockText). */
function dateText(at, now) {
  const close = Math.abs(at - now) < 2 * 86400 * 1000;
  return new Date(at).toLocaleString("en-US", close ? { dateStyle: "medium", timeStyle: "short" } : { dateStyle: "medium" });
}

/** "Unlocks …", "Ready since …" or "Redeemed …", counted from the tip at 15 s a block (DdVaultText.RowWhen). */
function whenOf(v, height) {
  const now = Date.now();
  if (v.state === "open") return `Unlocks ${dateText(now + Math.max(0, v.blocksToUnlock) * BLOCK_SECONDS * 1000, now)}`;
  if (v.state === "unlockable") return `Ready since ${dateText(now - Math.max(0, height - v.unlockHeight) * BLOCK_SECONDS * 1000, now)}`;
  if (v.state === "redeemed" && isNum(v.redeemHeight)) {
    return `Redeemed ${dateText(now - Math.max(0, height - v.redeemHeight) * BLOCK_SECONDS * 1000, now)}`;
  }
  return "";
}

/** Lock elapsed, 0–100; a full ring once it can be opened. */
function progressOf(v, height) {
  if (v.state !== "open") return 100;
  const span = v.unlockHeight - v.mintHeight;
  return span > 0 ? Math.min(100, Math.max(0, Math.round(((height - v.mintHeight) / span) * 100))) : 0;
}

/** The DGB behind a vault at today's oracle price, and that as a share of what it issued; null without a price. */
function worthOf(collateralSats, principalCents) {
  if (!isNum(ctx.price) || ctx.price <= 0) return null;
  const usd = (collateralSats / 1e8) * ctx.price;
  return { usd, percent: principalCents > 0 ? Math.round((usd * 10000) / principalCents) : null };
}

/** "$0.003215": a DGB price, to the micro-dollar. */
const fmtPrice = (usd) => `$${usd.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 6 })}`;

/** "+$212 (+14%)" or "−$85 (−6%)"; under half a percent either way reads as unchanged. */
function fmtChange(c) {
  if (Math.abs(c.percent) < 0.5) return "No change";
  const sign = c.usd >= 0 ? "+" : "−";
  const pct = Math.abs(c.percent);
  return `${sign}${fmtUsdWhole(Math.abs(c.usd))} (${sign}${pct < 10 ? pct.toFixed(1) : Math.round(pct)}%)`;
}

/** "Minted Dec 3, 2026" from the mint block's time (with the time when under two days ago); null when unknown. */
function mintedText(v) {
  if (!v.mintTime) return null;
  const at = Date.parse(v.mintTime);
  return isNaN(at) ? null : `Minted ${dateText(at, Date.now())}`;
}

/**
 * What the vault's DGB was worth at the mint block's oracle price, against what it is worth now (today's price) or, once
 * redeemed, at the redeem block's price. Only the DGB moves: the DigiDollar it issued stays the same in dollars.
 */
function changeOf(v) {
  const dgb = v.collateralSats / 1e8;
  const then = isNum(v.mintPriceMicroUsd) && v.mintPriceMicroUsd > 0 ? v.mintPriceMicroUsd / 1e6 : null;
  const redeemed = v.state === "redeemed";
  const now = redeemed
    ? (isNum(v.redeemPriceMicroUsd) && v.redeemPriceMicroUsd > 0 ? v.redeemPriceMicroUsd / 1e6 : null)
    : (isNum(ctx.price) && ctx.price > 0 ? ctx.price : null);
  if (!then) return null;
  const atMint = dgb * then;
  if (!now) return { atMint, priceThen: then, end: null };
  const end = dgb * now;
  return { atMint, priceThen: then, end, priceNow: now, usd: end - atMint, percent: ((now - then) / then) * 100, redeemed };
}

/** The change as a tooltip line: "Worth $1,520 at mint ($0.003215 a DGB), $1,732 today ($0.003663)". */
function changeTitle(c) {
  const mint = `Worth ${fmtUsdWhole(c.atMint)} at mint (${fmtPrice(c.priceThen)} a DGB)`;
  return c.end === null ? mint : `${mint}, ${fmtUsdWhole(c.end)} ${c.redeemed ? "at redeem" : "today"} (${fmtPrice(c.priceNow)})`;
}

const changeClass = (c) => (c && c.end !== null && Math.abs(c.percent) >= 0.5 ? (c.usd >= 0 ? "is-gain" : "is-loss") : "");

const vaultPath = (v) => `/vaults/${v.mintTxid}/${v.collateralVout}`;
const explorerTx = (txid) => (EXPLORER_TX[ctx.network] ? EXPLORER_TX[ctx.network] + encodeURIComponent(txid) : null);

// The wallet's DdIcon outlines for the pill.
const ICONS = {
  locked: "M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z",
  ready: "M13.5 10.5V6.75a4.5 4.5 0 1 1 9 0v3.75M3.75 21.75h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H3.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z",
  redeeming: "M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99",
  redeemed: "M9 12.75 11.25 15 15 9.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z",
};

const DOOR_STATE = { locked: "is-locked", ready: "is-ready", redeeming: "is-opening", redeemed: "is-redeemed" };

// ---------------------------------------------------------------- shared pieces

async function getJson(url) {
  try {
    const res = await fetch(url, { cache: "no-store", headers: { Accept: "application/json" } });
    const body = (res.headers.get("content-type") || "").includes("application/json") ? await res.json() : null;
    return { ok: res.ok && !!body, status: res.status, body };
  } catch {
    return { ok: false, status: 0, body: null };
  }
}

/** The oracle price, the node's DigiDollar supply and the network; each stays as it was when its read fails. */
async function loadContext() {
  const [stats, status] = await Promise.all([getJson("/api/digidollar/stats"), ctx.network ? null : getJson("/api/status")]);
  if (stats && stats.ok) {
    const micro = stats.body.oracle_price_micro_usd;
    ctx.price = isNum(micro) && micro > 0 && stats.body.oracle_available !== false ? micro / 1e6 : null;
    ctx.supplyCents = isNum(stats.body.total_dd_supply) ? stats.body.total_dd_supply : null;
  }
  if (status && status.ok && typeof status.body.network === "string") ctx.network = status.body.network;
}

function errorText(body, status) {
  const code = body && body.error;
  if (code === "digidollar_disabled") return "DigiDollar is off on this node, so there are no vaults to list.";
  if (code === "indexer_behind") return "The vault index is catching up with the node. The list shows once it has.";
  if (code === "node_not_synced") return "The node is still syncing. The list shows once it has caught up.";
  if (code === "invalid_query") return "Type at least the first 8 characters of a mint transaction ID, or txid:output.";
  if (code === "vault_not_found") return "There's no mined vault at that address. Check the transaction ID and output.";
  return status ? `The vault list isn't available right now (${status}). This page keeps trying.` : "The Node API isn't reachable. This page keeps trying.";
}

/** Copy to the clipboard and say so on the button for a moment. */
async function copy(button, text, done = "Copied") {
  const label = button.dataset.label || button.textContent;
  button.dataset.label = label;
  try {
    await navigator.clipboard.writeText(text);
    button.textContent = done;
  } catch {
    button.textContent = "Couldn't copy";
  }
  setTimeout(() => { button.textContent = label; }, 1600);
}

/** The door's gradients are per instance (several doors share the page, each in its own metal). */
function uniqueIds(root) {
  const n = ++doorCount;
  const renamed = {};
  root.querySelectorAll("[id]").forEach((el) => { renamed[el.id] = `${el.id}-${n}`; el.id = renamed[el.id]; });
  root.querySelectorAll("[fill^='url(#'], [clip-path^='url(#']").forEach((el) => {
    for (const attr of ["fill", "clip-path"]) {
      const m = /^url\(#(.+)\)$/.exec(el.getAttribute(attr) || "");
      if (m && renamed[m[1]]) el.setAttribute(attr, `url(#${renamed[m[1]]})`);
    }
  });
}

function setDoor(door, v, height, label) {
  const st = statusOf(v);
  door.classList.remove(...Object.values(DOOR_STATE), "tier-bronze", "tier-silver", "tier-gold", "tier-obsidian");
  door.classList.add(`tier-${tierOf(v.principalCents)}`, DOOR_STATE[st.kind]);
  door.style.setProperty("--arc", String(progressOf(v, height)));
  door.setAttribute("aria-label", label);
}

function setPill(pill, v) {
  const st = statusOf(v);
  pill.className = `dd-status is-${st.kind}`;
  pill.querySelector("path").setAttribute("d", ICONS[st.kind]);
  pill.querySelector(".dd-status-text").textContent = st.text;
  pill.title = v.pendingRedeemTxid ? `Redeem ${v.pendingRedeemTxid} is waiting in the mempool` : "";
}

/** A transaction: an explorer link where this network has one, and a copy button. */
function txActions(slot, txid, what) {
  const parts = [];
  const url = explorerTx(txid);
  if (url) {
    const a = document.createElement("a");
    a.href = url; a.target = "_blank"; a.rel = "noopener noreferrer"; a.className = "button small";
    a.textContent = "View on explorer";
    a.setAttribute("aria-label", `View the ${what} transaction on the DigiByte explorer`);
    parts.push(a);
  }
  const b = document.createElement("button");
  b.type = "button"; b.className = "small"; b.textContent = "Copy";
  b.setAttribute("aria-label", `Copy the ${what} transaction ID`);
  b.addEventListener("click", () => copy(b, txid));
  parts.push(b);
  slot.replaceChildren(...parts);
}

// ---------------------------------------------------------------- one row

function vaultRow(v, height) {
  const li = $("vault-template").content.firstElementChild.cloneNode(true);
  uniqueIds(li);
  const tier = tierOf(v.principalCents);
  const st = statusOf(v);
  const amount = fmtUsd(v.principalCents);

  li.classList.toggle("is-ready", st.kind === "ready");
  setDoor(li.querySelector(".dd-door"), v, height, `Vault, ${amount}, ${st.text}`);

  const open = li.querySelector(".v-open");
  open.textContent = amount;
  open.href = vaultPath(v);
  open.setAttribute("aria-label", `${amount} ${TIER_NAMES[tier].toLowerCase()}, ${st.text}: open this vault`);
  const chip = li.querySelector(".dd-tier-chip");
  chip.classList.add(`tier-${tier}`);
  chip.textContent = TIER_NAMES[tier];
  const dgb = li.querySelector(".v-dgb");
  dgb.textContent = `${fmtDgb(v.collateralSats)} DGB ${v.state === "redeemed" ? "released" : "locked"}`;
  dgb.title = `${(v.collateralSats / 1e8).toLocaleString("en-US", { maximumFractionDigits: 8 })} DGB`;
  const worth = worthOf(v.collateralSats, v.principalCents);
  li.querySelector(".v-worth").textContent = worth && v.state !== "redeemed"
    ? `Backed by ${fmtUsdWhole(worth.usd)} today${isNum(worth.percent) ? ` · ${worth.percent.toLocaleString("en-US")}%` : ""}`
    : "";
  li.querySelector(".v-when").textContent = whenOf(v, height);
  setPill(li.querySelector(".dd-status"), v);

  const minted = li.querySelector(".v-minted");
  minted.textContent = v.mintTime ? dateText(Date.parse(v.mintTime), Date.now()) : `Block ${fmtInt(v.mintHeight)}`;
  minted.title = `Minted at block ${fmtInt(v.mintHeight)}`;
  const c = changeOf(v);
  const change = li.querySelector(".v-change");
  change.textContent = !c ? "–" : c.end === null ? `${fmtUsdWhole(c.atMint)} at mint` : fmtChange(c);
  change.className = `v-change ${changeClass(c)}`.trim();
  if (c) change.title = changeTitle(c);
  li.querySelector(".v-change-label").textContent = v.state === "redeemed" ? "Mint to redeem" : "Since mint";

  const lock = li.querySelector(".v-lock");
  lock.textContent = fmtLock(v.lockBlocks);
  const unlock = li.querySelector(".v-unlock");
  unlock.textContent = fmtInt(v.unlockHeight);
  if (v.state === "open") unlock.title = `${fmtInt(v.blocksToUnlock)} blocks to go`;

  const tx = li.querySelector(".v-tx");
  tx.textContent = `${v.mintTxid}:${v.collateralVout}`;
  tx.title = `Mint ${v.mintTxid}, output ${v.collateralVout}${v.redeemTxid ? `\nRedeem ${v.redeemTxid}` : ""}`;
  const url = explorerTx(v.mintTxid);
  if (url) {
    tx.href = url;
    tx.setAttribute("aria-label", "View the mint transaction on the DigiByte explorer");
  } else {
    tx.removeAttribute("href");
  }
  const copyBtn = li.querySelector(".v-copy");
  copyBtn.addEventListener("click", () => copy(copyBtn, v.mintTxid));
  return li;
}

/** One vault as the wallet's small safe (DdVaultCard): a riveted body in its metal with hinges, the door in its bay,
 *  and an engraved nameplate with the metal, the amount, the DGB and the state in words. The whole safe opens the vault. */
function vaultSafe(v, height) {
  const tpl = $("vault-template").content;
  const tier = tierOf(v.principalCents);
  const st = statusOf(v);
  const amount = fmtUsd(v.principalCents);

  const li = document.createElement("li");
  li.className = "safe-cell";
  const safe = document.createElement("a");
  safe.className = `dd-safe dd-metal tier-${tier}${st.kind === "ready" ? " is-ready" : ""}`;
  safe.href = vaultPath(v);
  safe.setAttribute("aria-label", `${amount} ${TIER_NAMES[tier].toLowerCase()}, ${fmtDgb(v.collateralSats)} DGB, ${st.text}: open this vault`);
  const c = changeOf(v);
  safe.title = [mintedText(v), c ? changeTitle(c) : null, whenOf(v, height)].filter(Boolean).join("\n");

  const bay = document.createElement("span");
  bay.className = "dd-safe-bay";
  const door = tpl.querySelector(".dd-door").cloneNode(true);
  uniqueIds(door);
  door.classList.remove("is-small");
  door.classList.add("is-safe");
  setDoor(door, v, height, `Vault, ${amount}, ${st.text}`);
  door.setAttribute("aria-hidden", "true");
  door.removeAttribute("role");
  bay.append(door);

  const plate = document.createElement("span");
  plate.className = "dd-safe-plate";
  const metal = document.createElement("span");
  metal.className = "dd-safe-tier";
  metal.textContent = LEVEL_NAMES[tier];
  const amt = document.createElement("span");
  const len = amount.length;
  amt.className = `dd-safe-amount${len > 12 ? " is-xl" : len > 10 ? " is-lg" : ""}`;
  amt.textContent = amount;
  const dgb = document.createElement("span");
  dgb.className = "dd-safe-dgb";
  dgb.textContent = `${fmtDgb(v.collateralSats)} DGB`;
  const since = document.createElement("span");
  since.className = "dd-safe-since";
  const date = v.mintTime ? new Date(Date.parse(v.mintTime)).toLocaleDateString("en-US", { month: "short", day: "numeric" }) : null;
  const moved = c && c.end !== null ? document.createElement("span") : null;
  if (moved) {
    moved.className = changeClass(c);
    moved.textContent = Math.abs(c.percent) < 0.5 ? "±0%" : `${c.usd >= 0 ? "+" : "−"}${Math.abs(c.percent) < 10 ? Math.abs(c.percent).toFixed(1) : Math.round(Math.abs(c.percent))}%`;
  }
  if (date) since.append(`Minted ${date}`);
  if (date && moved) since.append(" · ");
  if (moved) since.append(moved);
  const pill = tpl.querySelector(".dd-status").cloneNode(true);
  setPill(pill, v);
  pill.classList.add("on-plate");
  plate.append(metal, amt, dgb, ...(since.childNodes.length ? [since] : []), pill);

  safe.append(bay, plate);
  li.append(safe);
  return li;
}

// ---------------------------------------------------------------- the whole picture

function setTotal(key, t) {
  const count = t && isNum(t.count) ? t.count : 0;
  $(`t-${key}`).textContent = fmtInt(count);
  $(`c-${key}`).textContent = fmtInt(count);
  const cents = (t && t.principalCents) || 0;
  const sats = (t && t.collateralSats) || 0;
  $(`t-${key}-note`).textContent = count === 0
    ? "none"
    : key === "redeemed"
      ? `${fmtUsd(cents)} repaid · ${fmtDgb(sats)} DGB released`
      : `${fmtUsd(cents)} against ${fmtDgb(sats)} DGB`;
  return count;
}

function renderList(body) {
  const t = body.totals || {};
  const all = ["open", "unlockable", "redeemed"].reduce((sum, k) => sum + setTotal(k, t[k]), 0);
  $("c-all").textContent = fmtInt(all);
  $("vaults-height").textContent = `at block ${fmtInt(body.height)}`;

  const vaults = Array.isArray(body.vaults) ? body.vaults : [];
  const grid = view.look === "grid";
  $("vault-list").classList.toggle("is-grid", grid);
  $("vault-list").replaceChildren(...vaults.map((v) => (grid ? vaultSafe(v, body.height) : vaultRow(v, body.height))));
  const empty = $("vaults-empty");
  empty.textContent = view.q ? "No vault matches that transaction ID." : "No vaults in this state.";
  empty.classList.toggle("hidden", vaults.length !== 0);

  const total = body.total || 0;
  const size = body.pageSize || PAGE_SIZE;
  const pages = Math.max(1, Math.ceil(total / size));
  const first = total === 0 ? 0 : (body.page - 1) * size + 1;
  $("vaults-count").textContent = total === 0 ? "" : `${fmtInt(first)}–${fmtInt(first + vaults.length - 1)} of ${fmtInt(total)}`;
  $("vault-pager").classList.toggle("hidden", pages <= 1);
  $("vaults-page").textContent = `Page ${fmtInt(body.page)} of ${fmtInt(pages)}`;
  renderPages(body.page, pages);
  $("vaults-prev").disabled = body.page <= 1;
  $("vaults-next").disabled = body.page >= pages;
}

/** Page numbers: the first, the last, and the current page with one either side, gaps shown as an ellipsis
 *  (1 … 4 5 6 … 53). Short runs are written out in full. */
function pageWindow(page, pages) {
  const want = new Set([1, pages, page - 1, page, page + 1].filter((n) => n >= 1 && n <= pages));
  if (page <= 3) [2, 3, 4].forEach((n) => n <= pages && want.add(n));
  if (page >= pages - 2) [pages - 3, pages - 2, pages - 1].forEach((n) => n >= 1 && want.add(n));
  const sorted = [...want].sort((a, b) => a - b);
  const out = [];
  sorted.forEach((n, i) => {
    if (i > 0 && n - sorted[i - 1] === 2) out.push(n - 1);       // a gap of one page: show it, not "…"
    else if (i > 0 && n - sorted[i - 1] > 2) out.push(null);
    out.push(n);
  });
  return out;
}

function renderPages(page, pages) {
  $("vaults-pages").replaceChildren(...pageWindow(page, pages).map((n) => {
    const li = document.createElement("li");
    if (n === null) {
      li.className = "pager-gap";
      li.setAttribute("aria-hidden", "true");
      li.textContent = "…";
      return li;
    }
    const b = document.createElement("button");
    b.type = "button";
    b.className = "pager-num";
    b.textContent = fmtInt(n);
    b.setAttribute("aria-label", `Page ${fmtInt(n)}`);
    b.setAttribute("aria-controls", "vault-list");
    if (n === page) b.setAttribute("aria-current", "page");
    else b.addEventListener("click", () => show({ page: n }, true));
    li.append(b);
    return li;
  }));
}

/** Every DigiDollar in circulation against the vaults that issued it. */
function renderBacking(summary) {
  const o = summary && summary.outstanding;
  if (!o || !o.count) { $("backing").classList.add("hidden"); return; }
  $("backing").classList.remove("hidden");
  $("b-supply").textContent = fmtUsd(o.principalCents);
  const worth = worthOf(o.collateralSats, o.principalCents);
  $("b-text").textContent =
    `Every dollar is issued by one of the ${fmtInt(o.count)} vaults below, which hold ${fmtCompact(o.collateralSats / 1e8)} DGB` +
    (worth ? `, worth about ${fmtUsdWhole(worth.usd)} today.` : ".");
  $("b-ratio").textContent = worth && isNum(worth.percent) ? `${worth.percent.toLocaleString("en-US")}%` : "–";
  $("b-ratio-box").classList.toggle("hidden", !worth);

  const check = $("b-check");
  if (isNum(ctx.supplyCents)) {
    const same = ctx.supplyCents === o.principalCents;
    check.textContent = same
      ? "✓ Adds up exactly to the DigiDollar supply the node reports"
      : `The node reports ${fmtUsd(ctx.supplyCents)} in supply; the two can differ for a block while a mint or redeem lands.`;
    check.classList.toggle("is-ok", same);
    check.classList.remove("hidden");
  } else {
    check.classList.add("hidden");
  }
}

function bar(label, sub, value, max, tone) {
  const li = document.createElement("li");
  li.className = "bar-row";
  const head = document.createElement("div");
  head.className = "bar-head";
  const name = document.createElement("span");
  name.className = "bar-name";
  name.textContent = label;
  const val = document.createElement("span");
  val.className = "bar-value";
  val.textContent = sub;
  head.append(name, val);
  const track = document.createElement("div");
  track.className = "bar-track";
  track.setAttribute("aria-hidden", "true");
  const fill = document.createElement("div");
  fill.className = `bar-fill ${tone || ""}`;
  fill.style.setProperty("--w", String(max > 0 ? Math.max(value > 0 ? 2 : 0, (value / max) * 100) : 0));
  track.append(fill);
  li.append(head, track);
  return li;
}

function renderInsights(summary) {
  if (!summary || !summary.outstanding) { $("insights").classList.add("hidden"); return; }
  $("insights").classList.remove("hidden");

  // Unlocking soon: ready now, then still-locked vaults opening within 7, 30 and 90 days (each window includes the shorter).
  const tile = (title, s, note) => {
    const li = document.createElement("li");
    li.className = "unlock-tile";
    const h = document.createElement("span");
    h.className = "unlock-when";
    h.textContent = title;
    const v = document.createElement("span");
    v.className = "unlock-dgb";
    v.textContent = `${fmtCompact((s.collateralSats || 0) / 1e8)} DGB`;
    const n = document.createElement("span");
    n.className = "unlock-note";
    n.textContent = s.count ? `${fmtInt(s.count)} vault${s.count === 1 ? "" : "s"} · ${fmtUsd(s.principalCents)}` : note;
    li.append(h, v, n);
    return li;
  };
  const tiles = [tile("Ready now", summary.ready || {}, "none waiting")];
  for (const w of summary.unlocking || []) tiles.push(tile(`Within ${w.days} days`, w, "none due"));
  $("unlock-tiles").replaceChildren(...tiles);

  const levels = summary.byLevel || [];
  const maxLevel = Math.max(0, ...levels.map((l) => l.count));
  $("bars-level").replaceChildren(...levels.map((l) =>
    bar(`${LEVEL_NAMES[l.level] || l.level} · ${LEVEL_RANGES[l.level] || ""}`,
      `${fmtInt(l.count)} · ${fmtUsd(l.principalCents)}`, l.count, maxLevel, `tier-${l.level}`)));

  const locks = (summary.byLock || []).filter((l) => l.count > 0);
  const maxLock = Math.max(0, ...locks.map((l) => l.count));
  $("bars-lock").replaceChildren(...(locks.length
    ? locks.map((l) => bar(fmtLock(l.lockBlocks), `${fmtInt(l.count)} · ${fmtUsd(l.principalCents)}`, l.count, maxLock, ""))
    : [Object.assign(document.createElement("li"), { className: "small muted", textContent: "No vaults hold DGB right now." })]));
}

async function loadOverview() {
  if (inFlight) return;
  inFlight = true;
  $("vaults-refresh").disabled = true;
  const err = $("vaults-error");
  try {
    const q = new URLSearchParams({ page: String(view.page), pageSize: String(PAGE_SIZE) });
    if (view.state) q.set("state", view.state);
    if (view.sort !== "newest") q.set("sort", view.sort);
    if (view.q) q.set("q", view.q);
    const [list, summary] = await Promise.all([getJson(`/api/digidollar/vaults?${q}`), getJson("/api/digidollar/vaults/summary"), loadContext()]);
    if (list.ok) {
      // A page past the end (vaults go away in a reorg): show the last one.
      const pages = Math.max(1, Math.ceil((list.body.total || 0) / (list.body.pageSize || PAGE_SIZE)));
      if (list.body.page > pages) { view.page = pages; writeUrl(false); inFlight = false; return loadOverview(); }
      err.classList.add("hidden");
      $("vault-list").classList.remove("stale");
      renderList(list.body);
    } else {
      err.textContent = errorText(list.body, list.status);
      err.classList.remove("hidden");
      $("vault-list").classList.add("stale");
      $("vault-q").setAttribute("aria-invalid", String(list.body && list.body.error === "invalid_query"));
    }
    if (summary.ok) { renderBacking(summary.body); renderInsights(summary.body); }
  } finally {
    inFlight = false;
    $("vaults-refresh").disabled = false;
  }
}

// ---------------------------------------------------------------- the address bar keeps the view

function readUrl() {
  const p = new URLSearchParams(location.search);
  const state = p.get("state") || "";
  view.state = ["open", "unlockable", "redeemed"].includes(state) ? state : "";
  const sort = p.get("sort") || "newest";
  view.sort = ["newest", "largest", "unlocking"].includes(sort) ? sort : "newest";
  view.q = (p.get("q") || "").trim().toLowerCase();
  view.look = p.get("view") === "list" ? "list" : "grid";
  document.querySelectorAll(".vault-view button").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.view === view.look)));
  const page = parseInt(p.get("page") || "1", 10);
  view.page = Number.isFinite(page) && page > 0 ? page : 1;
  document.querySelectorAll(".vault-filter button").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.state === view.state)));
  $("vault-sort").value = view.sort;
  $("vault-q").value = view.q;
  $("vault-q").removeAttribute("aria-invalid");
}

function writeUrl(push) {
  const p = new URLSearchParams();
  if (view.state) p.set("state", view.state);
  if (view.sort !== "newest") p.set("sort", view.sort);
  if (view.q) p.set("q", view.q);
  if (view.page > 1) p.set("page", String(view.page));
  if (view.look === "list") p.set("view", "list");
  const url = `/vaults${p.toString() ? `?${p}` : ""}`;
  if (url !== location.pathname + location.search) history[push ? "pushState" : "replaceState"](null, "", url);
}

function schedule(load) {
  clearTimeout(timer);
  if (!document.hidden) timer = setTimeout(async () => { await load(); schedule(load); }, REFRESH_MS);
}

async function refreshOverview() {
  await loadOverview();
  schedule(loadOverview);
}

function show(changes, focusList) {
  Object.assign(view, changes);
  writeUrl(true);
  readUrl();
  refreshOverview().then(() => { if (focusList) $("vault-list").focus({ preventScroll: false }); });
}

/** A search the endpoint accepts: empty, 8–64 leading hex digits of a mint txid, or a whole txid with :vout. */
const validQuery = (q) => q === "" || /^[0-9a-f]{8,64}$/.test(q) || /^[0-9a-f]{64}:\d{1,6}$/.test(q);

function startOverview() {
  readUrl();
  document.querySelectorAll(".vault-filter button").forEach((b) => b.addEventListener("click", () => show({ state: b.dataset.state, page: 1 }, false)));
  $("vaults-prev").addEventListener("click", () => show({ page: Math.max(1, view.page - 1) }, true));
  $("vaults-next").addEventListener("click", () => show({ page: view.page + 1 }, true));
  $("vaults-refresh").addEventListener("click", refreshOverview);
  document.querySelectorAll(".vault-view button").forEach((b) => b.addEventListener("click", () => {
    if (b.dataset.view !== view.look) show({ look: b.dataset.view }, false);
  }));
  $("vault-sort").addEventListener("change", (ev) => show({ sort: ev.target.value, page: 1 }, false));

  const input = $("vault-q");
  let typing = null;
  const search = () => {
    const q = input.value.trim().toLowerCase();
    if (!validQuery(q)) { input.setAttribute("aria-invalid", "true"); return; }
    input.removeAttribute("aria-invalid");
    if (q !== view.q) show({ q, page: 1 }, false);
  };
  input.addEventListener("input", () => {
    clearTimeout(typing);
    const q = input.value.trim().toLowerCase();
    if (q === "" || validQuery(q)) { input.removeAttribute("aria-invalid"); typing = setTimeout(search, 450); }
  });
  $("vault-search").addEventListener("submit", (ev) => { ev.preventDefault(); clearTimeout(typing); search(); });

  window.addEventListener("popstate", () => { readUrl(); refreshOverview(); });
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) clearTimeout(timer);
    else refreshOverview();
  });
  refreshOverview();
}

// ---------------------------------------------------------------- one vault

const COIN = 100000000n;
/** Core's CalculateRequiredCollateral in sats: ceil(cents × COIN × ratio × 100 / µUSD), in BigInt so nothing rounds. */
function requiredSats(cents, ratioPercent, micro) {
  const n = BigInt(cents) * COIN * BigInt(ratioPercent) * 100n;
  const d = BigInt(micro);
  return Number((n + d - 1n) / d);
}
/** Core's ApplyCollateralSafetyMargin: floor(x × 101 / 100). */
const withMargin = (sats) => Number((BigInt(sats) * 101n) / 100n);
/** The health factors Core can raise a lock's ratio by (DCA): 125%, 150%, 200%. */
const HEALTH_FACTORS = [12500, 15000, 20000];

/** Sats as DGB with two places, for the working: "205,086.13". */
const dgb2 = (sats) => (sats / 1e8).toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
/** Dollars to the cent: "$505.00". */
const usd2 = (dollars) => `$${dollars.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const fmtMicro = (micro) => `${fmtInt(micro)} µUSD`;
const signedPct = (p) => `${p >= 0 ? "+" : "−"}${Math.abs(p).toFixed(Math.abs(p) < 10 ? 1 : 0)}%`;

function mathRows(body, rows) {
  body.replaceChildren(...rows.map(([label, work, result, cls]) => {
    const tr = document.createElement("tr");
    const th = document.createElement("th");
    th.scope = "row";
    th.textContent = label;
    const w = document.createElement("td");
    w.className = "math-work";
    w.textContent = work;
    const r = document.createElement("td");
    r.className = cls ? `math-result ${cls}` : "math-result";
    r.textContent = result;
    tr.append(th, w, r);
    return tr;
  }));
}

/**
 * The page's sums, step by step: the oracle prices, the DGB the mint had to lock (Core's formula, so anyone can check the
 * collateral), and what that DGB was worth at mint and is worth now (or at redeem). Hidden when the mint block had no price.
 */
function renderMath(v, nowMicro, nowHeight) {
  const box = $("d-math");
  const thenMicro = isNum(v.mintPriceMicroUsd) && v.mintPriceMicroUsd > 0 ? v.mintPriceMicroUsd : null;
  if (!thenMicro) { box.classList.add("hidden"); return; }
  box.classList.remove("hidden");
  const redeemed = v.state === "redeemed";
  const endMicro = redeemed
    ? (isNum(v.redeemPriceMicroUsd) && v.redeemPriceMicroUsd > 0 ? v.redeemPriceMicroUsd : null)
    : (isNum(nowMicro) && nowMicro > 0 ? nowMicro : null);
  const endWord = redeemed ? "At redeem" : "Today";
  const then = thenMicro / 1e6;
  const end = endMicro ? endMicro / 1e6 : null;
  const pricePct = end ? ((end - then) / then) * 100 : null;

  const prices = [["At mint", `oracle price in block ${fmtInt(v.mintHeight)} · ${fmtMicro(thenMicro)}`, `${fmtPrice(then)} a DGB`]];
  if (end) {
    const where = redeemed ? `oracle price in block ${fmtInt(v.redeemHeight)}` : isNum(nowHeight) ? `newest oracle price, block ${fmtInt(nowHeight)}` : "newest oracle price";
    prices.push([endWord, `${where} · ${fmtMicro(endMicro)}`, `${fmtPrice(end)} a DGB`]);
    prices.push(["Price change", `(${fmtPrice(end)} − ${fmtPrice(then)}) ÷ ${fmtPrice(then)}`, signedPct(pricePct)]);
  }
  mathRows($("d-math-price"), prices);

  const principal = v.principalCents / 100;
  const ratio = v.lockRatioPercent;
  const lock = [];
  let note = "";
  if (isNum(ratio) && ratio > 0) {
    const min = requiredSats(v.principalCents, ratio, thenMicro);
    const padded = withMargin(min);
    lock.push(["Lock ratio", `for a lock of ${fmtLock(v.lockBlocks)}`, `${fmtInt(ratio)}%`]);
    lock.push(["DGB value needed", `${usd2(principal)} × ${fmtInt(ratio)}%`, usd2((principal * ratio) / 100)]);
    lock.push(["Minimum DGB", `${usd2((principal * ratio) / 100)} ÷ ${fmtPrice(then)}`, `${dgb2(min)} DGB`]);
    lock.push(["With the 1% wallet margin", `${dgb2(min)} × 1.01`, `${dgb2(padded)} DGB`]);
    const locked = v.collateralSats;
    let check;
    if (locked === padded) check = "matches";
    else {
      const raised = HEALTH_FACTORS.find((f) => withMargin(requiredSats(v.principalCents, Math.ceil((ratio * f) / 10000), thenMicro)) === locked);
      if (raised) {
        const r = Math.ceil((ratio * raised) / 10000);
        check = `matches a ${fmtInt(r)}% ratio`;
        note = `The network's health was low when this vault was minted, so Core raised the lock ratio from ${fmtInt(ratio)}% to ${fmtInt(r)}% (×${raised / 10000}).`;
      } else if (locked >= min) check = `${((locked / min) * 100).toFixed(1)}% of the minimum`;
      else check = "below the minimum";
    }
    lock.push(["Locked in the vault", `the mint's collateral output · ${check}`, `${dgb2(locked)} DGB`]);
  }
  mathRows($("d-math-lock"), lock);

  const coins = v.collateralSats / 1e8;
  const atMint = coins * then;
  const share = (usd) => (v.principalCents > 0 ? ` · ${fmtInt(Math.round((usd * 10000) / v.principalCents))}% of ${usd2(principal)}` : "");
  const worth = [["At mint", `${dgb2(v.collateralSats)} DGB × ${fmtPrice(then)}${share(atMint)}`, usd2(atMint)]];
  if (end) {
    const atEnd = coins * end;
    worth.push([endWord, `${dgb2(v.collateralSats)} DGB × ${fmtPrice(end)}${share(atEnd)}`, usd2(atEnd)]);
    const diff = atEnd - atMint;
    worth.push(["Change", `${usd2(atEnd)} − ${usd2(atMint)}`, `${diff >= 0 ? "+" : "−"}${usd2(Math.abs(diff))} (${signedPct(pricePct)})`,
      Math.abs(pricePct) >= 0.5 ? (diff >= 0 ? "is-gain" : "is-loss") : ""]);
  }
  mathRows($("d-math-worth"), worth);

  const always = redeemed
    ? `The DGB in a vault never changes, so its worth moved only with the DGB price. Redeeming burned the ${usd2(principal)} DigiDollar it issued and released all ${dgb2(v.collateralSats)} DGB.`
    : `The DGB in a vault never changes, so its worth moves only with the DGB price: the change above is the price change. The DigiDollar it issued stays ${usd2(principal)}, and redeeming it releases all ${dgb2(v.collateralSats)} DGB whatever they are worth then.`;
  $("d-math-note").textContent = note ? `${note} ${always}` : always;
}

async function loadDetail() {
  const [txid, vout] = [DETAIL[1].toLowerCase(), DETAIL[2]];
  const [res] = await Promise.all([getJson(`/api/digidollar/vaults/${txid}/${vout}`), loadContext()]);
  const err = $("d-error");
  if (!res.ok) {
    err.textContent = errorText(res.body, res.status);
    err.classList.remove("hidden");
    return;
  }
  err.classList.add("hidden");
  const { height, vault: v, priceMicroUsd, priceHeight } = res.body;
  if (isNum(priceMicroUsd) && priceMicroUsd > 0) ctx.price = priceMicroUsd / 1e6; // the same price the sums below use
  const tier = tierOf(v.principalCents);
  const st = statusOf(v);
  const amount = fmtUsd(v.principalCents);
  document.title = `${amount} ${TIER_NAMES[tier].toLowerCase()} · DigiDollar vaults`;

  const slot = $("d-door-slot");
  let door = slot.querySelector(".dd-door");
  if (!door) {
    door = $("vault-template").content.querySelector(".dd-door").cloneNode(true);
    uniqueIds(door);
    door.classList.remove("is-small");
    door.classList.add("is-large");
    slot.append(door);
  }
  setDoor(door, v, height, `Vault, ${amount}, ${st.text}`);
  const chip = $("d-chip");
  chip.className = `dd-tier-chip dd-metal tier-${tier}`;
  chip.textContent = TIER_NAMES[tier];
  $("d-title").textContent = amount;
  setPill($("d-status"), v);
  $("d-when").textContent = whenOf(v, height);

  const progress = $("d-progress");
  if (v.state === "open" || v.state === "unlockable") {
    const pct = progressOf(v, height);
    progress.classList.remove("hidden");
    $("d-progress-fill").style.setProperty("--w", String(pct));
    $("d-progress-text").textContent = v.state === "open" ? `${pct}% · ${fmtInt(v.blocksToUnlock)} blocks to go` : "100% · unlocked";
  } else {
    progress.classList.add("hidden");
  }

  $("d-dgb").textContent = `${fmtDgb(v.collateralSats)} DGB`;
  const worth = worthOf(v.collateralSats, v.principalCents);
  $("d-worth").textContent = worth
    ? `${fmtUsdWhole(worth.usd)}${isNum(worth.percent) ? ` (${worth.percent.toLocaleString("en-US")}% of what it issued)` : ""}`
    : "no oracle price right now";
  $("d-lock").textContent = fmtLock(v.lockBlocks);
  $("d-mint-height").textContent = fmtInt(v.mintHeight);
  $("d-minted").textContent = v.mintTime
    ? new Date(Date.parse(v.mintTime)).toLocaleString("en-US", { dateStyle: "medium", timeStyle: "short" })
    : "–";
  const c = changeOf(v);
  $("d-at-mint").textContent = c ? `${fmtUsdWhole(c.atMint)} at ${fmtPrice(c.priceThen)} a DGB` : "no oracle price in the mint block";
  const changeRow = $("d-change-row");
  changeRow.classList.toggle("hidden", !c || c.end === null);
  if (c && c.end !== null) {
    $("d-change-label").textContent = c.redeemed ? "Mint to redeem" : "Since mint";
    const ch = $("d-change");
    ch.textContent = c.redeemed ? `${fmtChange(c)} · ${fmtUsdWhole(c.end)} at redeem, ${fmtPrice(c.priceNow)} a DGB` : fmtChange(c);
    ch.className = changeClass(c);
  }
  $("d-unlock").textContent = fmtInt(v.unlockHeight);
  renderMath(v, priceMicroUsd, priceHeight);
  const redeemed = v.state === "redeemed" && v.redeemTxid;
  $("d-redeem-height-row").classList.toggle("hidden", !redeemed);
  if (redeemed) $("d-redeem-height").textContent = fmtInt(v.redeemHeight);

  $("d-mint-tx").textContent = `${v.mintTxid}:${v.collateralVout}`;
  txActions($("d-mint-actions"), v.mintTxid, "mint");
  const redeemTx = v.redeemTxid || v.pendingRedeemTxid;
  $("d-redeem-row").classList.toggle("hidden", !redeemTx);
  if (redeemTx) {
    $("d-redeem-tx").textContent = redeemTx;
    txActions($("d-redeem-actions"), redeemTx, "redeem");
  }
}

function startDetail() {
  $("overview").classList.add("hidden");
  $("detail").classList.remove("hidden");
  const share = $("d-share");
  share.addEventListener("click", () => copy(share, location.origin + location.pathname, "Link copied"));
  const run = async () => { await loadDetail(); schedule(run); };
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) clearTimeout(timer);
    else run();
  });
  run();
}

// ---------------------------------------------------------------- keys

document.addEventListener("keydown", (ev) => {
  if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.target.closest("input, textarea, select")) return;
  if (ev.key === "r" || ev.key === "R") { ev.preventDefault(); DETAIL ? loadDetail() : refreshOverview(); }
  if (ev.key === "/" && !DETAIL) { ev.preventDefault(); $("vault-q").focus(); }
});

if (DETAIL) startDetail();
else startOverview();

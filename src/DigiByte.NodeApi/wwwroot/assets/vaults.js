// Vaults page (/vaults and /vaults/{mintTxid}/{vout}). Every DigiDollar vault on chain from GET /api/digidollar/vaults,
// what they add up to from /vaults/summary, and one vault from /vaults/{mintTxid}/{vout}, drawn the way the DigiByte
// Wallet draws its own vaults (src/DigiByte.Web: DdVaultRow, DdVaultDoor, DdVaultStatus, DdVaultText). Values today use
// the node's oracle price from /api/digidollar/stats.
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self'); links are plain links.
// Stores nothing. Owner keys never reach this page: the endpoints don't give them.

import { drawLcd, fmtClock } from "./lcd.js";
import { play, switchSound } from "./sounds.js";
import "./panels.js";
import { pickable } from "./trend.js";
import { startUnlockAlert, checkUnlockAlert } from "./unlock-alert.js";

const REFRESH_MS = 30000;
const BLOCK_SECONDS = 15;
const PAGE_SIZE = 20;

const $ = (id) => document.getElementById(id);
const isNum = (v) => typeof v === "number" && isFinite(v);

const DETAIL = /^\/vaults\/([0-9a-fA-F]{64})\/(\d+)\/?$/.exec(location.pathname);
// A phone starts with the short list; elsewhere it's the grid of safes. The address says so only when it's the other one.
const firstLook = matchMedia("(max-width: 600px)").matches ? "list" : "grid";
const view = { state: "", page: 1, sort: "newest", q: "", level: "", lock: null, look: firstLook };
const ctx = { price: null, supplyCents: null, network: null }; // USD per DGB, from the node
let inFlight = false;
let timer = null;
let doorCount = 0;
let updatedAt = null; // when the list on screen was read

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

/** A vault's page. It carries the list's filters, so its Previous and Next keys walk the same list. */
const vaultPath = (v) => {
  const p = filterParams().toString();
  return `/vaults/${v.mintTxid}/${v.collateralVout}${p ? `?${p}` : ""}`;
};
/** A transaction on this node's status page, which links to the explorer. */
const txPath = (txid) => `/#tx/${encodeURIComponent(txid)}`;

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

/** A transaction: a link to its details on the status page, and a copy button. */
function txActions(slot, txid, what) {
  const a = document.createElement("a");
  a.href = txPath(txid); a.className = "button small";
  a.textContent = "View details";
  a.setAttribute("aria-label", `View details of the ${what} transaction`);
  const b = document.createElement("button");
  b.type = "button"; b.className = "small"; b.textContent = "Copy";
  b.setAttribute("aria-label", `Copy the ${what} transaction ID`);
  b.addEventListener("click", () => copy(b, txid));
  slot.replaceChildren(a, b);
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
  tx.href = txPath(v.mintTxid);
  tx.setAttribute("aria-label", `${v.mintTxid}:${v.collateralVout}, the mint: view this transaction`);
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
  const burned = t && isNum(t.burnedCents) && t.burnedCents > 0 ? t.burnedCents : cents;
  $(`t-${key}-note`).textContent = count === 0
    ? "none"
    : key === "redeemed"
      ? `${fmtUsd(burned)} DigiDollar burned · ${fmtDgb(sats)} DGB released`
      : `${fmtUsd(cents)} against ${fmtDgb(sats)} DGB`;
  return count;
}

function renderList(body) {
  const t = body.totals || {};
  const all = ["open", "unlockable", "redeemed"].reduce((sum, k) => sum + setTotal(k, t[k]), 0);
  $("c-all").textContent = fmtInt(all);
  $("vaults-height").textContent = `at block ${fmtInt(body.height)}`;
  updatedAt = Date.now();
  tickAge();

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

function tickAge() {
  if (updatedAt !== null) drawLcd("vaults-age", fmtClock((Date.now() - updatedAt) / 1000));
}

let backed = true;
const METER_TOP = 300; // percent at the end of the backing meter

/** The room's light: green while the vaults cover what they issued, amber or red when they don't or the list can't be read. */
function lightRoom(state) {
  $("room").dataset.state = state;
  $("backing").classList.remove("ok", "warn", "bad");
  if (state !== "neutral") $("backing").classList.add(state);
}

let heard = null; // the room's state and counts last seen (on one vault's page, that vault's state), so only a change makes a sound

/** Sounds a change of the room's state, or else what happened to the vaults since the last look. */
function soundRoom(state, totals) {
  const count = (k) => (totals && totals[k] && totals[k].count) || 0;
  const now = totals
    ? { state, minted: count("open") + count("unlockable") + count("redeemed"), ready: count("unlockable"), redeemed: count("redeemed") }
    : { ...heard, state };
  if (heard && state !== heard.state) play(state);
  else if (heard && totals && isNum(heard.minted)) {
    const events = ["redeemed", "minted", "ready"].filter((k) => now[k] > heard[k]);
    if (events.length) play("vaults", events);
  }
  heard = now;
}

/** Every DigiDollar in circulation against the vaults that issued it. */
function renderBacking(summary) {
  const o = summary && summary.outstanding;
  if (!o || !o.count) { $("backing").classList.add("hidden"); return; }
  $("backing").classList.remove("hidden");
  $("b-supply").textContent = fmtUsd(o.principalCents);
  drawLcd("b-supply-lcd", fmtUsd(o.principalCents));
  const worth = worthOf(o.collateralSats, o.principalCents);
  $("b-text").textContent =
    `Every dollar is issued by one of the ${fmtInt(o.count)} vaults below, which hold ${fmtCompact(o.collateralSats / 1e8)} DGB` +
    (worth ? `, worth about ${fmtUsdWhole(worth.usd)} today.` : ".");
  $("b-ratio").textContent = worth && isNum(worth.percent) ? `${worth.percent.toLocaleString("en-US")}%` : "–";
  $("b-ratio-box").classList.toggle("hidden", !worth);
  if (worth && isNum(worth.percent)) {
    drawLcd("b-ratio-lcd", `${worth.percent.toLocaleString("en-US")}%`);
    const meter = $("b-meter");
    meter.style.setProperty("--fill", String(Math.min(1, worth.percent / METER_TOP)));
    meter.style.setProperty("--need", String(100 / METER_TOP));
    meter.classList.toggle("short", worth.percent < 100);
  }
  backed = !worth || worth.percent >= 100;
  renderCushion(o);
  lastSummary = summary;
  renderTrend(summary);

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

async function loadOverview() {
  if (inFlight) return;
  inFlight = true;
  $("vaults-refresh").disabled = true;
  const err = $("vaults-error");
  try {
    const q = filterParams();
    q.set("page", String(view.page));
    q.set("pageSize", String(PAGE_SIZE));
    const [list, summary] = await Promise.all([getJson(`/api/digidollar/vaults?${q}`), getJson("/api/digidollar/vaults/summary"), loadContext()]);
    if (list.ok) {
      // A page past the end (vaults go away in a reorg): show the last one.
      const pages = Math.max(1, Math.ceil((list.body.total || 0) / (list.body.pageSize || PAGE_SIZE)));
      if (list.body.page > pages) { view.page = pages; writeUrl(false); inFlight = false; return loadOverview(); }
      err.classList.add("hidden");
      $("vault-list").classList.remove("stale");
      renderList(list.body);
    } else {
      // A refused search is said next to the search box; anything else at the top, where the greyed figures are.
      const search = list.body && list.body.error === "invalid_query";
      err.classList.toggle("hidden", !search);
      if (search) err.textContent = errorText(list.body, list.status);
      $("vault-list").classList.add("stale");
      $("vault-q").setAttribute("aria-invalid", String(list.body && list.body.error === "invalid_query"));
    }
    if (summary.ok) { renderBacking(summary.body); renderInsights(summary.body); }
    // A search the endpoint refuses says nothing about the room.
    const refused = !list.ok && list.body && list.body.error === "invalid_query";
    const waiting = !list.ok && list.body && ["indexer_behind", "node_not_synced"].includes(list.body.error);
    const state = list.ok || refused ? (backed ? "ok" : "bad") : waiting ? "warn" : "bad";
    lightRoom(state);
    soundRoom(state, list.ok ? list.body.totals : null);
    const down = !list.ok && !refused;
    $("room").classList.toggle("stale", down);
    const notice = $("room-error");
    notice.textContent = down ? errorText(list.body, list.status) : "";
    notice.className = `notice ${waiting ? "locked" : "error"}${down ? "" : " hidden"}`;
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
  view.look = ["list", "grid"].includes(p.get("view")) ? p.get("view") : firstLook;
  view.level = Object.hasOwn(LEVEL_NAMES, p.get("level") || "") ? p.get("level") : "";
  view.lock = /^\d$/.test(p.get("lock") || "") ? Number(p.get("lock")) : null;
  document.querySelectorAll(".vault-view button").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.view === view.look)));
  const page = parseInt(p.get("page") || "1", 10);
  view.page = Number.isFinite(page) && page > 0 ? page : 1;
  document.querySelectorAll(".vault-filter button").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.state === view.state)));
  document.querySelectorAll(".totals a").forEach((a) => { if (a.dataset.state === view.state) a.setAttribute("aria-current", "true"); else a.removeAttribute("aria-current"); });
  $("vault-sort").value = view.sort;
  $("vault-q").value = view.q;
  renderPicks();
  $("vault-q").removeAttribute("aria-invalid");
}

/** The list's filters and order as the endpoints and the address bar take them. */
function filterParams() {
  const p = new URLSearchParams();
  if (view.state) p.set("state", view.state);
  if (view.sort !== "newest") p.set("sort", view.sort);
  if (view.level) p.set("level", view.level);
  if (view.lock !== null) p.set("lock", String(view.lock));
  if (view.q) p.set("q", view.q);
  return p;
}

function writeUrl(push) {
  const p = filterParams();
  if (view.page > 1) p.set("page", String(view.page));
  if (view.look !== firstLook) p.set("view", view.look);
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
  startCharts();
  drawLcd("vaults-age", "--:--");
  setInterval(tickAge, 1000);
  document.querySelectorAll(".totals a").forEach((a) => a.addEventListener("click", (ev) => {
    if (ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.altKey) return; // a new tab, as asked
    ev.preventDefault();
    show({ state: a.dataset.state, page: 1 }, false);
    $("vault-panel").scrollIntoView({ block: "start" });
  }));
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
const signedPct = (p) => `${p >= 0 ? "+" : "−"}${Math.abs(p).toFixed(Math.abs(p) < 10 ? 1 : 0)}%`;
const toneOf = (pct) => (Math.abs(pct) < 0.5 ? "" : pct > 0 ? "is-gain" : "is-loss");

/** An element with a class and text (textContent only). */
function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
}

/** "block 24,696,135 · 2,438 µUSD", the unit explained on hover. */
function priceSource(where, micro) {
  const frag = document.createDocumentFragment();
  const abbr = el("abbr", "", "µUSD");
  abbr.title = "micro-dollars: millionths of a US dollar";
  frag.append(`${where} · ${fmtInt(micro)} `, abbr);
  return frag;
}

/** One term of the collateral sum: the figure, what it is, and a key that lights up the same figure elsewhere. */
function term(key, value, caption, extra = "") {
  const li = el("li", `eq-term${extra ? ` ${extra}` : ""}`);
  li.dataset.k = key;
  li.append(el("span", "eq-value", value), el("span", "eq-caption", caption));
  return li;
}
function op(symbol, words) {
  const li = el("li", "eq-op", symbol);
  li.setAttribute("aria-label", words);
  return li;
}

/** One line of the printout: a sum of two figures and what it comes to, which the next line starts with. */
function sum(a, symbol, words, b, result, last = false) {
  const li = el("li", last ? "tape-line is-last" : "tape-line");
  const figure = ([key, value, caption], cls) => {
    const box = el("span", `tape-term ${cls}`);
    box.dataset.k = key;
    box.append(el("span", "eq-value", value), " ", el("span", "eq-caption", caption));
    return box;
  };
  const sign = (text, spoken) => {
    const s = el("span", "tape-op");
    const shown = el("span", "", text);
    shown.setAttribute("aria-hidden", "true");
    s.append(shown, el("span", "sr-only", ` ${spoken} `));
    return s;
  };
  li.append(figure(a, ""), sign(symbol, words), figure(b, ""), sign("=", "equals"), figure(result, "is-result"));
  return li;
}

/** A bar of the worth chart, as wide as its share of the largest. */
function worthBar(key, label, usd, working, max, tone) {
  const li = el("li", `wbar ${tone}`);
  li.dataset.k = key;
  const head = el("div", "wbar-head");
  head.append(el("span", "wbar-label", label), el("span", "wbar-value", usd2(usd)));
  const track = el("div", "wbar-track");
  const fill = el("div", "wbar-fill");
  fill.style.setProperty("--w", String(max > 0 ? Math.max(0.5, (usd / max) * 100) : 0));
  track.append(fill);
  li.append(head, track, el("span", "wbar-work", working));
  return li;
}

// The what-if slider: a log scale between half the lowest and twice the highest price worth showing.
const WI_STEPS = 1000;
const whatIf = { micro: null, lo: 1, hi: 2, v: null, nowMicro: null };
const wiPrice = (pos) => whatIf.lo * Math.pow(whatIf.hi / whatIf.lo, pos / WI_STEPS);
const wiPos = (micro) => Math.round((Math.log(micro / whatIf.lo) / Math.log(whatIf.hi / whatIf.lo)) * WI_STEPS);

function renderWhatIf() {
  const v = whatIf.v;
  const micro = whatIf.micro;
  const coins = v.collateralSats / 1e8;
  const price = micro / 1e6;
  const worth = coins * price;
  const principal = v.principalCents / 100;
  const vsMint = ((micro - v.mintPriceMicroUsd) / v.mintPriceMicroUsd) * 100;
  $("m-wi-price").textContent = `${fmtPrice(price)} a DGB`;
  drawLcd("m-wi-lcd", `$${price.toFixed(6)}`);
  $("m-wi-worth").textContent = usd2(worth);
  const backing = $("m-wi-backing");
  backing.textContent = `${fmtInt(Math.round((worth / principal) * 100))}%`;
  backing.className = worth < principal ? "is-loss" : "";
  const vs = $("m-wi-vs-mint");
  vs.textContent = `${worth - coins * (v.mintPriceMicroUsd / 1e6) >= 0 ? "+" : "−"}${usd2(Math.abs(worth - coins * (v.mintPriceMicroUsd / 1e6)))} (${signedPct(vsMint)})`;
  vs.className = toneOf(vsMint);
  const slider = $("m-slider");
  slider.setAttribute("aria-valuetext", `${fmtPrice(price)} a DGB, worth ${usd2(worth)}`);
  $("m-slider-fill").style.setProperty("--w", String((slider.value / WI_STEPS) * 100));
  for (const b of $("m-marks").querySelectorAll("button")) b.setAttribute("aria-pressed", String(Number(b.dataset.micro) === micro));
}

function startWhatIf() {
  const slider = $("m-slider");
  slider.max = String(WI_STEPS);
  slider.addEventListener("input", () => {
    whatIf.micro = Math.max(1, Math.round(wiPrice(Number(slider.value))));
    renderWhatIf();
  });
  $("m-marks").addEventListener("click", (ev) => {
    const b = ev.target.closest("button[data-micro]");
    if (!b) return;
    whatIf.micro = Number(b.dataset.micro);
    slider.value = String(wiPos(whatIf.micro));
    renderWhatIf();
  });
  // Hovering a figure lights up the same figure wherever else it is used.
  const box = $("detail");
  const light = (key) => box.querySelectorAll("[data-k]").forEach((e) => e.classList.toggle("is-linked", key !== null && e.dataset.k === key));
  box.addEventListener("pointerover", (ev) => light(ev.target.closest("[data-k]")?.dataset.k ?? null));
  box.addEventListener("pointerleave", () => light(null));
}

/**
 * The page's sums, step by step: the oracle prices, the DGB the mint had to lock (Core's formula, so anyone can check the
 * collateral), what that DGB was worth at mint and is worth now (or at redeem), and, for a vault still holding DGB, a
 * slider to try other prices. Hidden when the mint block had no price.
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
  const principal = v.principalCents / 100;
  const coins = v.collateralSats / 1e8;

  // 1 · the price
  $("m-p-then").textContent = fmtPrice(then);
  drawLcd("m-p-then-lcd", fmtPrice(then));
  $("m-p-then-sub").replaceChildren(priceSource(`block ${fmtInt(v.mintHeight)}`, thenMicro));
  $("m-p-end-label").textContent = endWord;
  $("m-p-end").textContent = end ? fmtPrice(end) : "–";
  drawLcd("m-p-end-lcd", end ? fmtPrice(end) : "$-.------");
  $("m-p-end-sub").replaceChildren(end
    ? priceSource(redeemed ? `block ${fmtInt(v.redeemHeight)}` : isNum(nowHeight) ? `newest, block ${fmtInt(nowHeight)}` : "newest", endMicro)
    : document.createTextNode(redeemed ? "no oracle price in the redeem block" : "no oracle price right now"));
  const pc = $("m-p-change");
  pc.textContent = end ? signedPct(pricePct) : "";
  pc.className = `change-pill ${end ? toneOf(pricePct) : "hidden"}`;
  pc.title = end ? `(${fmtPrice(end)} − ${fmtPrice(then)}) ÷ ${fmtPrice(then)}` : "";

  // 2 · the DGB the mint had to lock
  const ratio = v.lockRatioPercent;
  const lockPanel = $("m-lock-panel");
  let note = "";
  lockPanel.classList.toggle("hidden", !(isNum(ratio) && ratio > 0));
  if (isNum(ratio) && ratio > 0) {
    const needed = (principal * ratio) / 100;
    const min = requiredSats(v.principalCents, ratio, thenMicro);
    const padded = withMargin(min);
    const eq = $("m-eq");
    eq.replaceChildren(
      sum(["principal", usd2(principal), "DigiDollar issued"], "×", "times",
        ["ratio", `${fmtInt(ratio)}%`, `for a ${lockAdj(v.lockBlocks)} lock`], ["needed", usd2(needed), "of DGB needed"]),
      sum(["needed", usd2(needed), "of DGB needed"], "÷", "divided by",
        ["p-then", fmtPrice(then), "price at mint"], ["min", `${dgb2(min)} DGB`, "the minimum"]),
      sum(["min", `${dgb2(min)} DGB`, "the minimum"], "×", "times",
        ["margin", "1.01", "1% wallet margin"], ["locked", `${dgb2(padded)} DGB`, "to lock"], true));
    const locked = v.collateralSats;
    const check = $("m-check");
    let ok = locked === padded;
    let words = ok ? `Matches the ${dgb2(locked)} DGB locked in the mint's collateral output, to the satoshi.` : "";
    if (!ok) {
      const raised = HEALTH_FACTORS.find((f) => withMargin(requiredSats(v.principalCents, Math.ceil((ratio * f) / 10000), thenMicro)) === locked);
      if (raised) {
        const r = Math.ceil((ratio * raised) / 10000);
        ok = true;
        words = `The ${dgb2(locked)} DGB locked matches a ${fmtInt(r)}% ratio: the network's health was low at mint, so Core raised ${fmtInt(ratio)}% by ×${raised / 10000}.`;
      } else if (locked >= min) words = `The mint locked ${dgb2(locked)} DGB, ${((locked / min) * 100).toFixed(1)}% of the minimum.`;
      else words = `The mint locked ${dgb2(locked)} DGB, below this minimum.`;
    }
    check.className = `eq-check ${ok ? "is-ok" : ""}`;
    check.dataset.k = "locked";
    check.textContent = words;
  }

  // 3 · what the DGB is worth
  const atMint = coins * then;
  const atEnd = end ? coins * end : null;
  const max = Math.max(principal, atMint, atEnd ?? 0);
  const share = (usd) => `${fmtInt(Math.round((usd / principal) * 100))}% of what it issued`;
  const bars = [
    worthBar("principal", "DigiDollar issued", principal, "stays the same in dollars", max, "is-issued"),
    worthBar("p-then", "DGB at mint", atMint, `${dgb2(v.collateralSats)} DGB × ${fmtPrice(then)} · ${share(atMint)}`, max, "is-mint"),
  ];
  if (atEnd !== null) {
    const diff = atEnd - atMint;
    const b = worthBar("p-end", `DGB ${endWord.toLowerCase()}`, atEnd, `${dgb2(v.collateralSats)} DGB × ${fmtPrice(end)} · ${share(atEnd)}`, max, `is-end ${toneOf(pricePct)}`);
    const pill = el("span", `change-pill ${toneOf(pricePct)}`, `${diff >= 0 ? "+" : "−"}${usd2(Math.abs(diff))} (${signedPct(pricePct)})`);
    pill.title = `${usd2(atEnd)} − ${usd2(atMint)}`;
    b.querySelector(".wbar-head").insertBefore(pill, b.querySelector(".wbar-value"));
    bars.push(b);
  }
  $("m-bars").replaceChildren(...bars);

  // 4 · what if (a vault still holding DGB)
  const wi = $("m-whatif");
  wi.classList.toggle("hidden", redeemed);
  if (!redeemed) {
    const evenMicro = Math.max(1, Math.ceil((principal / coins) * 1e6));
    const known = [thenMicro, endMicro, evenMicro].filter((m) => isNum(m) && m > 0);
    whatIf.lo = Math.max(1, Math.min(...known) / 2);
    whatIf.hi = Math.max(...known) * 2;
    whatIf.v = v;
    if (whatIf.micro === null || whatIf.micro === whatIf.nowMicro) whatIf.micro = endMicro ?? thenMicro; // follows today until moved
    whatIf.nowMicro = endMicro ?? thenMicro;
    whatIf.micro = Math.min(Math.max(whatIf.micro, Math.ceil(whatIf.lo)), Math.floor(whatIf.hi));
    $("m-slider").value = String(wiPos(whatIf.micro));
    const marks = [["Mint price", thenMicro], ["Today", endMicro], ["Worth what it issued", evenMicro]].filter(([, m]) => isNum(m) && m > 0);
    $("m-marks").replaceChildren(...marks.map(([label, m]) => {
      const b = el("button", "wi-mark");
      b.type = "button";
      b.dataset.micro = String(m);
      b.append(el("span", "wi-mark-label", label), el("span", "wi-mark-price", fmtPrice(m / 1e6)));
      return b;
    }));
    $("m-ticks").replaceChildren(...marks.map(([label, m]) => {
      const t = el("span", `wi-tick${label === "Worth what it issued" ? " is-even" : ""}`);
      t.style.setProperty("--x", String((wiPos(m) / WI_STEPS) * 100));
      return t;
    }));
    $("m-wi-even").textContent = `Below ${fmtPrice(evenMicro / 1e6)} a DGB, the ${dgb2(v.collateralSats)} DGB locked would be worth less than the ${usd2(principal)} it issued.`;
    renderWhatIf();
  }

  $("d-math-note").textContent = redeemed
    ? `The DGB in a vault never changes, so its worth moved only with the DGB price. Redeeming burned the ${usd2(principal)} DigiDollar it issued and released all ${dgb2(v.collateralSats)} DGB.`
    : `The DGB in a vault never changes, so its worth moves only with the DGB price: the change is the price change. The DigiDollar it issued stays ${usd2(principal)}, and redeeming it releases all ${dgb2(v.collateralSats)} DGB whatever they are worth then.`;
}

/** "30-day", "1-hour": the lock as a word before a noun. */
const lockAdj = (blocks) => fmtLock(blocks).replace(/^([\d,]+) (hour|day|year)s?$/, "$1-$2");
const longDate = (iso) => new Date(Date.parse(iso)).toLocaleDateString("en-US", { dateStyle: "medium" });
const shortTime = (iso) => new Date(Date.parse(iso)).toLocaleTimeString("en-US", { timeStyle: "short" });

/** A fact tile: its big figure, the line under it, and an optional tone (is-gain, is-loss). */
function fact(id, value, sub, tone = "") {
  const v = $(id);
  v.textContent = value;
  v.className = `fact-value${tone ? ` ${tone}` : ""}`;
  $(`${id}-sub`).textContent = sub;
}

/** The vault's facts: what it holds, its worth and change, when it was minted and when it opens (or opened). */
function fillFacts(v, height) {
  const worth = worthOf(v.collateralSats, v.principalCents);
  const c = changeOf(v);
  const redeemed = v.state === "redeemed";
  fact("d-dgb", `${fmtDgb(v.collateralSats)} DGB`, redeemed ? "released when it was redeemed" : `backs ${fmtUsd(v.principalCents)} DigiDollar`);

  drawLcd("d-dgb-lcd", fmtDgb(v.collateralSats));
  $("d-worth-tile").classList.toggle("hidden", redeemed);
  if (!redeemed) {
    fact("d-worth", worth ? usd2(worth.usd) : "–",
      worth && isNum(worth.percent) ? `${worth.percent.toLocaleString("en-US")}% of the ${fmtUsd(v.principalCents)} it issued` : "no oracle price right now",
      "");
    $("d-worth").className = "sr-only";
    drawLcd("d-worth-lcd", worth ? usd2(worth.usd) : "$--.--");
    const issued = v.principalCents / 100;
    const short = !!worth && worth.usd < issued;
    $("d-worth-tile").classList.toggle("is-short", short);
    const bar = $("d-worth-bar");
    bar.classList.toggle("hidden", !worth || !issued);
    if (worth && issued) {
      const most = Math.max(worth.usd, c ? c.atMint : 0, issued) * 1.1;
      bar.style.setProperty("--fill", String(worth.usd / most));
      bar.style.setProperty("--need", String(issued / most));
      bar.classList.toggle("short", short);
    }
  }

  // The change says the worth at mint too; without one, or once redeemed, it has a tile of its own.
  $("d-at-mint-tile").classList.toggle("hidden", !redeemed && !!c && c.end !== null);
  drawLcd("d-at-mint-lcd", c ? usd2(c.atMint) : "$--.--");
  fact("d-at-mint", c ? usd2(c.atMint) : "–", c ? `at ${fmtPrice(c.priceThen)} a DGB` : "no oracle price in the mint block");
  $("d-at-mint").className = "sr-only";
  $("d-dgb").className = "sr-only";

  const changeRow = $("d-change-row");
  changeRow.classList.toggle("hidden", !c || c.end === null);
  if (c && c.end !== null) {
    $("d-change-label").textContent = c.redeemed ? "Mint to redeem" : "Since mint";
    const flat = Math.abs(c.percent) < 0.5;
    const sign = c.usd >= 0 ? "+" : "−";
    fact("d-change", flat ? "No change" : `${sign}${usd2(Math.abs(c.usd))}`,
      `${flat ? "" : `${signedPct(c.percent)} · `}${usd2(c.atMint)} → ${usd2(c.end)}${c.redeemed ? " at redeem" : ""}`, changeClass(c));
  }

  fact("d-minted", v.mintTime ? longDate(v.mintTime) : `Block ${fmtInt(v.mintHeight)}`,
    v.mintTime ? `${shortTime(v.mintTime)} · block ${fmtInt(v.mintHeight)}` : "");

  const now = Date.now();
  if (v.state === "open") {
    $("d-unlock-label").textContent = "Unlocks";
    fact("d-unlock", new Date(now + Math.max(0, v.blocksToUnlock) * BLOCK_SECONDS * 1000).toLocaleDateString("en-US", { dateStyle: "medium" }),
      `estimated · block ${fmtInt(v.unlockHeight)} · ${lockAdj(v.lockBlocks)} lock`);
  } else {
    $("d-unlock-label").textContent = "Unlocked";
    fact("d-unlock", `Block ${fmtInt(v.unlockHeight)}`, `${lockAdj(v.lockBlocks)} lock${v.state === "unlockable" ? " · ready to redeem" : ""}`);
  }

  const done = redeemed && v.redeemTxid;
  $("d-redeem-height-row").classList.toggle("hidden", !done);
  if (done) {
    fact("d-redeem-height", v.redeemTime ? longDate(v.redeemTime) : `Block ${fmtInt(v.redeemHeight)}`,
      v.redeemTime ? `${shortTime(v.redeemTime)} · block ${fmtInt(v.redeemHeight)}` : "");
  }
}

// ---------------------------------------------------------------- charts (SVG and textContent only; no library)

const SVG_NS = "http://www.w3.org/2000/svg";
let chartCount = 0;
function svgEl(tag, attrs = {}) {
  const e = document.createElementNS(SVG_NS, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, String(v));
  return e;
}
function div(cls, text) {
  const e = document.createElement("div");
  e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
}
/** The date of a block, at 15 s a block back from the tip: exact enough for a chart. */
const blockDate = (h, tip) => new Date(Date.now() - Math.max(0, tip - h) * BLOCK_SECONDS * 1000);
const dayText = (d) => d.toLocaleDateString("en-US", { month: "short", day: "numeric" });

/**
 * A line chart: pts [{ x, y, when, text }] oldest first, the line and a soft area under it, an optional dashed reference
 * line ({ y, label }), and a readout above that names the point under the cursor (the newest by default).
 */
function lineChart(host, pts, { tone = "", ref = null, label = "", empty = "Not enough history yet." } = {}) {
  host.replaceChildren();
  host.className = `lc ${tone}`;
  if (pts.length < 2) { host.append(div("lc-empty small muted", empty)); return; }
  const W = 600, H = 160;
  const ys = pts.map((p) => p.y).concat(ref ? [ref.y] : []);
  let lo = Math.min(...ys), hi = Math.max(...ys);
  if (hi === lo) { const d = Math.abs(hi) * 0.05 || 1; hi += d; lo -= d; }
  const pad = (hi - lo) * 0.14;
  lo -= pad; hi += pad;
  const x0 = pts[0].x, x1 = pts[pts.length - 1].x;
  const X = (x) => (x1 === x0 ? W / 2 : ((x - x0) / (x1 - x0)) * W);
  const Y = (y) => H - ((y - lo) / (hi - lo)) * H;
  const line = pts.map((p, i) => `${i ? "L" : "M"}${X(p.x).toFixed(1)},${Y(p.y).toFixed(1)}`).join("");
  const gid = `lc-g-${++chartCount}`;
  const svg = svgEl("svg", { viewBox: `0 0 ${W} ${H}`, preserveAspectRatio: "none", class: "lc-svg", "aria-hidden": "true" });
  const grad = svgEl("linearGradient", { id: gid, x1: 0, y1: 0, x2: 0, y2: 1 });
  grad.append(svgEl("stop", { offset: "0%", "stop-color": "currentColor", "stop-opacity": 0.3 }),
    svgEl("stop", { offset: "100%", "stop-color": "currentColor", "stop-opacity": 0 }));
  const defs = svgEl("defs");
  defs.append(grad);
  svg.append(defs, svgEl("path", { d: `${line}L${W},${H}L0,${H}Z`, fill: `url(#${gid})` }),
    svgEl("path", { d: line, class: "lc-line", "vector-effect": "non-scaling-stroke" }));

  const plot = div("lc-plot");
  plot.append(svg);
  if (ref) {
    svg.append(svgEl("line", { x1: 0, x2: W, y1: Y(ref.y), y2: Y(ref.y), class: "lc-ref", "vector-effect": "non-scaling-stroke" }));
    const tag = div("lc-ref-label", ref.label);
    tag.style.setProperty("--y", String((Y(ref.y) / H) * 100));
    plot.append(tag);
  }
  const cursor = div("lc-cursor");
  const dot = div("lc-dot");
  plot.append(cursor, dot);
  const when = div("lc-when");
  const text = div("lc-text");
  const readout = div("lc-readout");
  readout.append(when, text);
  const axis = div("lc-axis");
  axis.append(div("", pts[0].when), div("", pts[pts.length - 1].when));
  host.append(readout, plot, axis);
  host.setAttribute("role", "group");
  host.setAttribute("aria-label", `${label}. Use the arrow keys to move through it.`);
  readout.setAttribute("aria-live", "polite");

  const xsPct = pts.map((p) => (X(p.x) / W) * 100);
  pickable(host, plot, pts.length, (f) => {
    let best = 0;
    for (let k = 1; k < xsPct.length; k++) if (Math.abs(xsPct[k] - f * 100) < Math.abs(xsPct[best] - f * 100)) best = k;
    return best;
  }, (k) => {
    const p = pts[k];
    cursor.style.setProperty("--x", String(xsPct[k]));
    dot.style.setProperty("--x", String(xsPct[k]));
    dot.style.setProperty("--y", String((Y(p.y) / H) * 100));
    when.textContent = p.when;
    text.textContent = p.text;
  });
}

/**
 * A column chart: cols [{ up, down, when, text, tone }] each a column above the axis (and an optional one below it, for
 * redeems), scaled to the tallest; a readout names the column under the cursor.
 */
function columnChart(host, cols, { label = "", empty = "Nothing to show yet.", rest = cols.length - 1 } = {}) {
  host.replaceChildren();
  host.className = "cc";
  const max = Math.max(0, ...cols.map((c) => Math.max(c.up || 0, c.down || 0)));
  if (!cols.length || max <= 0) { host.append(div("lc-empty small muted", empty)); return; }
  const hasDown = cols.some((c) => (c.down || 0) > 0);
  const when = div("lc-when");
  const text = div("lc-text");
  const readout = div("lc-readout");
  readout.append(when, text);
  const plot = div(`cc-plot${hasDown ? " has-down" : ""}`);
  const bars = cols.map((c) => {
    const col = div(`cc-col ${c.tone || ""}`);
    const up = div("cc-up");
    up.style.setProperty("--h", String(c.up > 0 ? Math.max(3, (c.up / max) * 100) : 0));
    if (!hasDown) col.append(up);
    else {
      // Two halves around the axis: issued grows up from it, repaid down.
      const top = div("cc-half is-top");
      const bottom = div("cc-half is-bottom");
      const down = div("cc-down");
      down.style.setProperty("--h", String(c.down > 0 ? Math.max(3, (c.down / max) * 100) : 0));
      top.append(up);
      bottom.append(down);
      col.append(top, bottom);
    }
    plot.append(col);
    return col;
  });
  const axis = div("lc-axis");
  axis.append(div("", cols[0].when), div("", cols[cols.length - 1].when));
  host.append(readout, plot, axis);
  host.setAttribute("role", "group");
  host.setAttribute("aria-label", `${label}. Use the arrow keys to move through it.`);
  readout.setAttribute("aria-live", "polite");
  pickable(host, plot, cols.length, (f) => Math.floor(Math.min(0.9999, Math.max(0, f)) * cols.length), (k) => {
    bars.forEach((b, j) => b.classList.toggle("is-picked", j === k));
    when.textContent = cols[k].when;
    text.textContent = cols[k].text;
  }, rest);
}

const chartPick = { series: "backing", metric: "count" };
let lastSummary = null;

/** How far the DGB price can fall before the DGB in vaults is worth less than the DigiDollar they issued. */
function renderCushion(o) {
  const el2 = $("b-cushion");
  if (!isNum(ctx.price) || ctx.price <= 0 || !o.collateralSats) { el2.classList.add("hidden"); return; }
  const even = (o.principalCents / 100) / (o.collateralSats / 1e8);
  const drop = (1 - even / ctx.price) * 100;
  el2.classList.remove("hidden");
  el2.textContent = drop > 0
    ? `The DGB price could fall ${drop.toFixed(0)}%, to ${fmtPrice(even)}, before the DGB in vaults is worth less than the DigiDollar they issued.`
    : `At ${fmtPrice(ctx.price)} a DGB, the DGB in vaults is worth less than the DigiDollar they issued; it would need ${fmtPrice(even)} to cover it.`;
  el2.classList.toggle("is-short", drop <= 0);
}

/** The last 30 days of the circulation card: backing, DigiDollar outstanding or DGB locked, one point a day. */
function renderTrend(summary) {
  const box = $("b-trend");
  const tip = summary.height;
  const pts = (summary.history || []).filter((p) => p.count > 0);
  box.classList.toggle("hidden", pts.length < 2);
  if (pts.length < 2) return;
  const s = chartPick.series;
  const series = pts.map((p) => {
    const when = dayText(blockDate(p.height, tip));
    if (s === "supply") return { x: p.height, y: p.principalCents / 100, when, text: `${fmtUsd(p.principalCents)} DigiDollar out · ${fmtInt(p.count)} vaults` };
    if (s === "dgb") return { x: p.height, y: p.collateralSats / 1e8, when, text: `${fmtCompact(p.collateralSats / 1e8)} DGB locked · ${fmtInt(p.count)} vaults` };
    if (!isNum(p.priceMicroUsd) || p.priceMicroUsd <= 0 || p.principalCents <= 0) return null;
    const pct = ((p.collateralSats / 1e8) * (p.priceMicroUsd / 1e6)) / (p.principalCents / 100) * 100;
    return { x: p.height, y: pct, when, text: `${fmtInt(Math.round(pct))}% backed · DGB at ${fmtPrice(p.priceMicroUsd / 1e6)}` };
  }).filter(Boolean);
  // Coloured by how well it's backed now, as the dial on the status page is: under 150% is getting close, under 100% is short.
  const last = series[series.length - 1];
  const tone = !last ? "" : last.y >= 150 ? "is-gain" : last.y >= 100 ? "is-near" : "is-loss";
  const names = { backing: "Backing by DGB", supply: "DigiDollar outstanding", dgb: "DGB locked in vaults" };
  lineChart($("b-trend-chart"), series, {
    tone: s === "backing" ? tone : "",
    ref: s === "backing" ? { y: 100, label: "100%" } : null,
    label: `${names[s]}, one point a day over the last 30 days`,
  });
  for (const b of $("trend-pick").querySelectorAll("button")) b.setAttribute("aria-pressed", String(b.dataset.series === s));
}

function metricText(m, g) {
  if (m === "principalCents") return fmtUsd(g.principalCents);
  if (m === "collateralSats") return `${fmtCompact(g.collateralSats / 1e8)} DGB`;
  return `${fmtInt(g.count)} vault${g.count === 1 ? "" : "s"}`;
}
const allText = (g) => `${fmtInt(g.count)} vaults · ${fmtUsd(g.principalCents)} DigiDollar · ${fmtDgb(g.collateralSats)} DGB`;

function renderInsights(summary) {
  if (!summary || !summary.outstanding) { $("insights").classList.add("hidden"); return; }
  lastSummary = summary;
  $("insights").classList.remove("hidden");
  const tip = summary.height;

  // Unlocking soon: the totals (each window includes the shorter ones), then each week on its own.
  const tile = (title, s, note) => {
    const li = document.createElement("li");
    li.className = "unlock-tile";
    li.append(el("span", "unlock-when", title), el("span", "unlock-dgb", `${fmtCompact((s.collateralSats || 0) / 1e8)} DGB`),
      el("span", "unlock-note", s.count ? `${fmtInt(s.count)} vault${s.count === 1 ? "" : "s"} · ${fmtUsd(s.principalCents)}` : note));
    return li;
  };
  const tiles = [tile("Ready now", summary.ready || {}, "none waiting")];
  for (const w of summary.unlocking || []) tiles.push(tile(`Within ${w.days} days`, w, "none due"));
  $("unlock-tiles").replaceChildren(...tiles);

  const ready = summary.ready || { count: 0, principalCents: 0, collateralSats: 0 };
  const now = Date.now();
  const cols = [{ up: ready.collateralSats / 1e8, when: "Now", tone: "is-ready",
    text: ready.count ? `Ready now: ${fmtCompact(ready.collateralSats / 1e8)} DGB · ${fmtInt(ready.count)} vaults · ${fmtUsd(ready.principalCents)}` : "Nothing ready now" }];
  for (const w of summary.schedule || []) {
    const from = new Date(now + w.fromBlocks * BLOCK_SECONDS * 1000), to = new Date(now + w.toBlocks * BLOCK_SECONDS * 1000);
    const range = `${dayText(from)} – ${dayText(to)}`;
    cols.push({ up: w.collateralSats / 1e8, when: w.week === 0 ? "This week" : dayText(from),
      text: w.count ? `${range}: ${fmtCompact(w.collateralSats / 1e8)} DGB · ${fmtInt(w.count)} vaults · ${fmtUsd(w.principalCents)}` : `${range}: nothing unlocks` });
  }
  columnChart($("unlock-chart"), cols, { label: "DGB ready now and unlocking in each of the next 13 weeks", empty: "Nothing unlocks in the next 13 weeks.", rest: 0 });

  // Mints and redeems a day: issued above the line, repaid below it.
  const days = (summary.history || []).slice(1);
  const sum = days.reduce((a, d) => ({ mc: a.mc + d.minted.count, m: a.m + d.minted.principalCents, rc: a.rc + d.redeemed.count, r: a.r + d.redeemed.principalCents }), { mc: 0, m: 0, rc: 0, r: 0 });
  const dl = $("activity-sum");
  const pair = (label, value, note, cls) => {
    const d = el("div", cls);
    const dd = el("dd", "", value);
    dd.append(el("span", "activity-note", note));
    d.append(el("dt", "", label), dd);
    return d;
  };
  const many = (n, word) => `${fmtInt(n)} ${word}${n === 1 ? "" : "s"}`;
  dl.replaceChildren(pair("Issued", fmtUsd(sum.m), many(sum.mc, "mint"), "is-gain"), pair("Repaid", fmtUsd(sum.r), many(sum.rc, "redeem"), "is-loss"),
    pair("Net", `${sum.m - sum.r >= 0 ? "+" : "−"}${fmtUsd(Math.abs(sum.m - sum.r))}`, sum.m >= sum.r ? "more DigiDollar out" : "less DigiDollar out", ""));
  columnChart($("activity-chart"), days.map((d) => ({
    up: d.minted.principalCents, down: d.redeemed.principalCents, when: dayText(blockDate(d.height, tip)),
    text: `${fmtInt(d.minted.count)} minted (${fmtUsd(d.minted.principalCents)}) · ${fmtInt(d.redeemed.count)} redeemed (${fmtUsd(d.redeemed.principalCents)})`,
  })), { label: "DigiDollar issued and repaid each day over the last 30 days", empty: "No mints or redeems in the last 30 days." });

  renderBreakdowns();
}

/** By level and by lock period, measured by vaults, DigiDollar or DGB, with each one's share. */
function renderBreakdowns() {
  const summary = lastSummary;
  if (!summary) return;
  const m = chartPick.metric;
  const levels = summary.byLevel || [];
  const levelTotal = levels.reduce((a, l) => a + l[m], 0);
  const maxLevel = Math.max(0, ...levels.map((l) => l[m]));
  $("bars-level").replaceChildren(...levels.map((l) => {
    const li = bar(`${LEVEL_NAMES[l.level] || l.level} · ${LEVEL_RANGES[l.level] || ""}`,
      `${metricText(m, l)} · ${levelTotal > 0 ? Math.round((l[m] / levelTotal) * 100) : 0}%`, l[m], maxLevel, `tier-${l.level}`);
    li.title = allText(l);
    return pickBar(li, { level: l.level }, `${LEVEL_NAMES[l.level]} vaults`);
  }));

  const locks = (summary.byLock || []).filter((l) => l.count > 0);
  const lockTotal = locks.reduce((a, l) => a + l[m], 0);
  const maxLock = Math.max(0, ...locks.map((l) => l[m]));
  $("bars-lock").replaceChildren(...(locks.length
    ? locks.map((l) => {
      const ratio = RATIO_BY_TIER[l.tier];
      const li = bar(`${fmtLock(l.lockBlocks)}${ratio ? ` · ${ratio}%` : ""}`,
        `${metricText(m, l)} · ${lockTotal > 0 ? Math.round((l[m] / lockTotal) * 100) : 0}%`, l[m], maxLock, "");
      li.title = allText(l);
      return pickBar(li, { lock: l.tier }, `vaults locked for ${fmtLock(l.lockBlocks)}`);
    })
    : [Object.assign(document.createElement("li"), { className: "small muted", textContent: "No vaults hold DGB right now." })]));
  for (const b of document.querySelectorAll(".metric-pick button")) b.setAttribute("aria-pressed", String(b.dataset.metric === m));
}

/** Makes a bar a key that shows only its vaults in the list; pressing it again shows them all. */
function pickBar(li, pick, words) {
  const [field, value] = Object.entries(pick)[0];
  const on = view[field] === value;
  const key = el("button", "bar-key");
  key.type = "button";
  key.dataset.pick = `${field}:${value}`;
  key.setAttribute("aria-pressed", String(on));
  key.append(...li.childNodes, el("span", "sr-only", `. Show only ${words}.`));
  key.title = `${li.title}. ${on ? "Show every vault again" : `Show only ${words}`}`;
  li.removeAttribute("title");
  key.addEventListener("click", () => {
    show({ [field]: on ? (field === "lock" ? null : "") : value, page: 1 }, false);
    if (!on) $("vault-panel").scrollIntoView({ block: "start" });
  });
  li.replaceChildren(key);
  return li;
}

/** Above the list: the level and lock period it's narrowed to, each with a key to drop it. */
function renderPicks() {
  const chips = [];
  const chip = (text, off) => {
    const b = el("button", "pick-chip", text);
    b.type = "button";
    b.setAttribute("aria-label", `${text}: remove this filter`);
    b.append(Object.assign(el("span", "", "×"), { ariaHidden: "true" }));
    b.addEventListener("click", () => { show({ ...off, page: 1 }, true); });
    return b;
  };
  if (view.level) chips.push(chip(`${LEVEL_NAMES[view.level]} · ${LEVEL_RANGES[view.level]}`, { level: "" }));
  if (view.lock !== null) chips.push(chip(`${fmtLock(LOCK_BY_TIER[view.lock])} lock`, { lock: null }));
  $("vault-picks").classList.toggle("hidden", !chips.length);
  $("vault-picks").replaceChildren(...(chips.length ? [el("span", "small muted", "Only"), ...chips,
    ...(view.state ? [] : [el("span", "small muted", "redeemed vaults included")])] : []));
  // The counts on the state keys are for every vault, so they'd be wrong beside a narrower list.
  document.querySelector(".vault-filter").classList.toggle("no-counts", !!chips.length || !!view.q);
}

/** Blocks each lock tier lasts, at 5,760 a day (DigiDollarConsensus). */
const LOCK_BY_TIER = [240, ...[30, 90, 180, 365, 730, 1095, 1825, 2555, 3650].map((d) => d * 5760)];

/** Core's collateral ratio for each lock tier (DigiDollarConsensus), shown beside the lock period. */
const RATIO_BY_TIER = [1000, 500, 400, 350, 300, 275, 250, 225, 212, 200];

function startCharts() {
  $("trend-pick").addEventListener("click", (ev) => {
    const b = ev.target.closest("button[data-series]");
    if (!b || !lastSummary) return;
    chartPick.series = b.dataset.series;
    renderTrend(lastSummary);
  });
  for (const g of document.querySelectorAll(".metric-pick")) {
    g.addEventListener("click", (ev) => {
      const b = ev.target.closest("button[data-metric]");
      if (!b) return;
      chartPick.metric = b.dataset.metric;
      renderBreakdowns();
    });
  }
}

/** "e9239ec29a…bc3ddff1c8d:0": an outpoint short enough for a row. */
const shortOut = (txid, vout) => `${txid.slice(0, 10)}…${txid.slice(-6)}:${vout}`;

/** One DigiDollar output in the repaid lists: its outpoint (linked to its transaction), amount and block, and a tag. */
function flowItem(o, tag) {
  const li = el("li", "flow-item");
  const id = el("a", "mono flow-out", shortOut(o.txid, o.vout));
  id.href = txPath(o.txid);
  id.title = `${o.txid}:${o.vout}`;
  const meta = el("span", "flow-meta", `block ${fmtInt(o.height)}`);
  if (tag) meta.append(el("span", "flow-tag", tag));
  const left = el("span", "flow-left");
  left.append(id, meta);
  li.append(left, el("span", "flow-amount", fmtUsd(o.amountCents)));
  return li;
}

/**
 * For a redeemed vault: the DigiDollar its redeem spent, the change it got back and so what it burned, checked against
 * what the vault issued, with every output it spent and made.
 */
function renderRepaid(v, repaid) {
  const box = $("d-repaid");
  const show = v.state === "redeemed" && repaid && (repaid.spent || []).length > 0;
  box.classList.toggle("hidden", !show);
  if (!show) return;
  const burned = isNum(v.ddBurnedCents) ? v.ddBurnedCents : repaid.spentCents - repaid.changeCents;
  const n = repaid.spent.length;
  const eq = $("m-burn-eq");
  const parts = [term("dd-in", fmtUsd(repaid.spentCents), `spent · ${n} output${n === 1 ? "" : "s"}`)];
  if (repaid.changeCents > 0) parts.push(op("−", "minus"), term("dd-change", fmtUsd(repaid.changeCents), "back as change"));
  parts.push(op("=", "equals"), term("dd-burned", fmtUsd(burned), "burned", "is-result"));
  eq.replaceChildren(...parts);
  eq.setAttribute("aria-label", `${fmtUsd(repaid.spentCents)} spent${repaid.changeCents > 0 ? `, minus ${fmtUsd(repaid.changeCents)} change` : ""}, is ${fmtUsd(burned)} burned`);

  const check = $("m-burn-check");
  const issued = v.principalCents;
  check.className = `eq-check ${burned === issued ? "is-ok" : ""}`;
  check.textContent = burned === issued
    ? `Burned exactly the ${fmtUsd(issued)} this vault issued.`
    : burned > issued
      ? `Burned ${fmtUsd(burned)}, ${Math.round((burned / issued) * 100)}% of the ${fmtUsd(issued)} it issued: redeeming while the network's health is under 100% costs more.`
      : `Burned ${fmtUsd(burned)}, less than the ${fmtUsd(issued)} it issued.`;

  $("m-burn-in").replaceChildren(...repaid.spent.map((o) => flowItem(o, o.txid === v.mintTxid ? "minted by this vault" : "")));
  const out = $("m-burn-out");
  out.replaceChildren(...(repaid.change.length ? repaid.change.map((o) => flowItem(o, "")) : [el("li", "flow-none small muted", "None: it spent exactly what it burned.")]));
}

/** The vault's DGB worth from its mint to today (or its redeem), at the oracle price along the way. */
function renderHeroChart(v, prices, height) {
  const box = $("d-chart");
  const coins = v.collateralSats / 1e8;
  const pts = (prices || []).filter((p) => isNum(p.microUsd) && p.microUsd > 0).map((p) => {
    const at = p.height === v.mintHeight && v.mintTime ? new Date(Date.parse(v.mintTime)) : blockDate(p.height, height);
    const worth = coins * (p.microUsd / 1e6);
    return { x: p.height, y: worth, when: dayText(at), text: `${usd2(worth)} · DGB at ${fmtPrice(p.microUsd / 1e6)}` };
  });
  box.classList.toggle("hidden", pts.length < 2);
  if (pts.length < 2) return;
  const first = pts[0], last = pts[pts.length - 1];
  const pct = ((last.y - first.y) / first.y) * 100;
  $("d-chart-title").textContent = v.state === "redeemed" ? "DGB worth from mint to redeem" : "DGB worth since mint";
  const pill = $("d-chart-change");
  pill.textContent = signedPct(pct);
  pill.className = `change-pill ${toneOf(pct)}`;
  lineChart($("d-chart-plot"), pts, {
    tone: toneOf(pct),
    ref: { y: first.y, label: `at mint ${usd2(first.y)}` },
    label: `The vault's DGB worth at the oracle price, from its mint${v.state === "redeemed" ? " to its redeem" : " to today"}`,
  });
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
  const { height, vault: v, priceMicroUsd, priceHeight, prices, repaid } = res.body;
  if (isNum(priceMicroUsd) && priceMicroUsd > 0) ctx.price = priceMicroUsd / 1e6; // the same price the sums below use
  if (heard && v.state !== heard && ["unlockable", "redeemed"].includes(v.state)) play("vaults", [v.state === "redeemed" ? "redeemed" : "ready"]);
  heard = v.state;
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
  $("d-title").textContent = `${amount} vault`;
  drawLcd("d-title-lcd", amount);
  $("d-room").dataset.state = st.kind;
  setPill($("d-status"), v);
  $("d-when").textContent = whenOf(v, height);

  checkUnlockAlert(v, amount);

  const locked = v.state === "open";
  const pct = locked ? progressOf(v, height) : 100;
  $("d-progress").classList.remove("hidden");
  $("d-progress").classList.toggle("is-open", !locked);
  $("d-progress-fill").style.setProperty("--w", String(pct));
  $("d-progress-text").textContent = locked ? `${pct}% of ${fmtLock(v.lockBlocks)} passed` : v.state === "redeemed" ? "Redeemed" : "Unlocked";
  $("d-lock-count").classList.toggle("hidden", !locked);
  if (locked) {
    $("d-lock-blocks").textContent = fmtInt(v.blocksToUnlock);
    drawLcd("d-lock-lcd", fmtInt(Math.max(0, v.blocksToUnlock)));
  }

  fillFacts(v, height);
  renderHeroChart(v, prices, height);
  renderRepaid(v, repaid);
  renderMath(v, priceMicroUsd, priceHeight);

  $("d-mint-tx").textContent = `${v.mintTxid}:${v.collateralVout}`;
  txActions($("d-mint-actions"), v.mintTxid, "mint");
  const redeemTx = v.redeemTxid || v.pendingRedeemTxid;
  $("d-redeem-row").classList.toggle("hidden", !redeemTx);
  if (redeemTx) {
    $("d-redeem-tx").textContent = redeemTx;
    txActions($("d-redeem-actions"), redeemTx, "redeem");
  }
}

/** Previous and Next: the vaults beside this one in the list it was opened from (or in every vault, newest first). */
async function loadNeighbours() {
  const q = filterParams().toString();
  const res = await getJson(`/api/digidollar/vaults/${DETAIL[1].toLowerCase()}/${DETAIL[2]}/neighbours${q ? `?${q}` : ""}`);
  const found = res.ok && isNum(res.body.place);
  $("d-steps").classList.toggle("hidden", !found);
  if (!found) return;
  const { place, total, before, after } = res.body;
  for (const [id, v] of [["d-before", before], ["d-after", after]]) {
    if (v) { $(id).href = vaultPath(v); $(id).removeAttribute("aria-disabled"); }
    else { $(id).removeAttribute("href"); $(id).setAttribute("aria-disabled", "true"); }
  }
  const what = [view.level && LEVEL_NAMES[view.level].toLowerCase(), { open: "locked", unlockable: "ready", redeemed: "redeemed" }[view.state],
    view.lock !== null && `${fmtLock(LOCK_BY_TIER[view.lock])} lock`].filter(Boolean).join(", ");
  $("d-place").textContent = `${fmtInt(place)} of ${fmtInt(total)}${what ? ` · ${what}` : ""}`;
}

/** The list's filters from this page's address; the way back to the list keeps them. */
function readDetailUrl() {
  const p = new URLSearchParams(location.search);
  if (["open", "unlockable", "redeemed"].includes(p.get("state"))) view.state = p.get("state");
  if (["largest", "unlocking"].includes(p.get("sort"))) view.sort = p.get("sort");
  if (Object.hasOwn(LEVEL_NAMES, p.get("level") || "")) view.level = p.get("level");
  if (/^\d$/.test(p.get("lock") || "")) view.lock = Number(p.get("lock"));
  const q = (p.get("q") || "").trim().toLowerCase();
  if (validQuery(q)) view.q = q;
  const back = filterParams().toString();
  if (back) $("d-back").href = `/vaults?${back}`;
}

function startDetail() {
  $("k-search").classList.add("hidden"); // the footer names the keys that work here
  $("k-step").classList.remove("hidden");
  readDetailUrl();
  loadNeighbours();
  startUnlockAlert($("d-alert"), $("d-alert-note"));
  $("overview").classList.add("hidden");
  $("detail").classList.remove("hidden");
  startWhatIf();
  drawLcd("d-title-lcd", "$--.--");
  const share = $("d-share");
  share.addEventListener("click", () => copy(share, location.origin + location.pathname, "Link copied"));
  const run = async () => {
    await loadDetail();
    clearTimeout(timer);
    // With the alert on, the page keeps looking while it's in the background.
    if (!document.hidden || $("d-alert").getAttribute("aria-pressed") === "true") timer = setTimeout(run, REFRESH_MS);
  };
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) run();
    else if ($("d-alert").getAttribute("aria-pressed") !== "true") clearTimeout(timer);
  });
  run();
}

// ---------------------------------------------------------------- sound and keys

const soundKey = $(DETAIL ? "d-sound" : "vaults-sound");
soundKey.addEventListener("click", () => switchSound(soundKey));
document.querySelector("main").addEventListener("click", (ev) => {
  const key = ev.target.closest("button, .totals a");
  if (key && key !== soundKey) play("key");
});

document.addEventListener("keydown", (ev) => {
  if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.target.closest("input, textarea, select")) return;
  if (ev.key === "r" || ev.key === "R") { ev.preventDefault(); DETAIL ? loadDetail() : refreshOverview(); }
  if (ev.key === "s" || ev.key === "S") { ev.preventDefault(); switchSound(soundKey); }
  if (DETAIL && (ev.key === "ArrowLeft" || ev.key === "ArrowRight") && !ev.target.closest("[role=group], a, button")) {
    const to = $(ev.key === "ArrowLeft" ? "d-before" : "d-after");
    if (to.href && !$("d-steps").classList.contains("hidden")) location.href = to.href;
  }
  if (ev.key === "/" && !DETAIL) { ev.preventDefault(); $("vault-q").focus(); }
});

if (DETAIL) startDetail();
else startOverview();

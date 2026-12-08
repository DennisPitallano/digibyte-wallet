// Vaults page (/vaults). Every DigiDollar vault on chain, a page at a time, from GET /api/digidollar/vaults, drawn the way
// the DigiByte Wallet draws its own vaults (src/DigiByte.Web: DdVaultRow, DdVaultDoor, DdVaultStatus, DdVaultText).
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self'). Stores nothing. Owner keys never
// reach this page: the endpoint doesn't give them.

const REFRESH_MS = 30000;
const BLOCK_SECONDS = 15;
const PAGE_SIZE = 20;

const $ = (id) => document.getElementById(id);
const isNum = (v) => typeof v === "number" && isFinite(v);

const view = { state: "", page: 1 };
let inFlight = false;
let timer = null;
let doorCount = 0;

// ---------------------------------------------------------------- words (the wallet's DdVaultText, in English)

const fmtInt = (n) => (isNum(n) ? n.toLocaleString("en-US") : "–");
const fmtUsd = (cents) => `$${(cents / 100).toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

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

// The wallet's DdIcon outlines for the pill.
const ICONS = {
  locked: "M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z",
  ready: "M13.5 10.5V6.75a4.5 4.5 0 1 1 9 0v3.75M3.75 21.75h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H3.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z",
  redeeming: "M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99",
  redeemed: "M9 12.75 11.25 15 15 9.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z",
};

const DOOR_STATE = { locked: "is-locked", ready: "is-ready", redeeming: "is-opening", redeemed: "is-redeemed" };

// ---------------------------------------------------------------- one row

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

function vaultRow(v, height) {
  const li = $("vault-template").content.firstElementChild.cloneNode(true);
  uniqueIds(li);
  const tier = tierOf(v.principalCents);
  const st = statusOf(v);
  const amount = fmtUsd(v.principalCents);

  li.classList.toggle("is-ready", st.kind === "ready");

  const door = li.querySelector(".dd-door");
  door.classList.add(`tier-${tier}`, DOOR_STATE[st.kind]);
  door.style.setProperty("--arc", String(progressOf(v, height)));
  door.setAttribute("aria-label", `Vault, ${amount}, ${st.text}`);

  li.querySelector(".v-amount").textContent = amount;
  const chip = li.querySelector(".dd-tier-chip");
  chip.classList.add(`tier-${tier}`);
  chip.textContent = TIER_NAMES[tier];
  const dgb = li.querySelector(".v-dgb");
  dgb.textContent = `${fmtDgb(v.collateralSats)} DGB locked`;
  dgb.title = `${(v.collateralSats / 1e8).toLocaleString("en-US", { maximumFractionDigits: 8 })} DGB`;
  li.querySelector(".v-when").textContent = whenOf(v, height);

  const pill = li.querySelector(".dd-status");
  pill.classList.add(`is-${st.kind}`);
  pill.querySelector("path").setAttribute("d", ICONS[st.kind]);
  pill.querySelector(".dd-status-text").textContent = st.text;
  if (v.pendingRedeemTxid) pill.title = `Redeem ${v.pendingRedeemTxid} is waiting in the mempool`;

  const lock = li.querySelector(".v-lock");
  lock.textContent = fmtLock(v.lockBlocks);
  if (isNum(v.mintHeight)) lock.title = `Minted at block ${fmtInt(v.mintHeight)}`;
  const unlock = li.querySelector(".v-unlock");
  unlock.textContent = fmtInt(v.unlockHeight);
  if (v.state === "open") unlock.title = `${fmtInt(v.blocksToUnlock)} blocks to go`;

  const tx = li.querySelector(".v-tx");
  tx.textContent = `${v.mintTxid}:${v.collateralVout}`;
  tx.title = `Mint ${v.mintTxid}, output ${v.collateralVout}${v.redeemTxid ? `\nRedeem ${v.redeemTxid}` : ""}`;
  return li;
}

// ---------------------------------------------------------------- the page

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

function render(body) {
  const t = body.totals || {};
  const all = ["open", "unlockable", "redeemed"].reduce((sum, k) => sum + setTotal(k, t[k]), 0);
  $("c-all").textContent = fmtInt(all);
  $("vaults-height").textContent = `at block ${fmtInt(body.height)}`;

  const vaults = Array.isArray(body.vaults) ? body.vaults : [];
  $("vault-list").replaceChildren(...vaults.map((v) => vaultRow(v, body.height)));
  $("vaults-empty").classList.toggle("hidden", vaults.length !== 0);

  const total = body.total || 0;
  const size = body.pageSize || PAGE_SIZE;
  const pages = Math.max(1, Math.ceil(total / size));
  const first = total === 0 ? 0 : (body.page - 1) * size + 1;
  $("vaults-count").textContent = total === 0 ? "" : `${fmtInt(first)}–${fmtInt(first + vaults.length - 1)} of ${fmtInt(total)}`;
  $("vault-pager").classList.toggle("hidden", pages <= 1);
  $("vaults-page").textContent = `Page ${fmtInt(body.page)} of ${fmtInt(pages)}`;
  $("vaults-prev").disabled = body.page <= 1;
  $("vaults-next").disabled = body.page >= pages;
}

function errorText(body, status) {
  const code = body && body.error;
  if (code === "digidollar_disabled") return "DigiDollar is off on this node, so there are no vaults to list.";
  if (code === "indexer_behind") return "The vault index is catching up with the node. The list shows once it has.";
  if (code === "node_not_synced") return "The node is still syncing. The list shows once it has caught up.";
  return status ? `The vault list isn't available right now (${status}). This page keeps trying.` : "The Node API isn't reachable. This page keeps trying.";
}

async function load() {
  if (inFlight) return;
  inFlight = true;
  $("vaults-refresh").disabled = true;
  const err = $("vaults-error");
  try {
    const q = new URLSearchParams({ page: String(view.page), pageSize: String(PAGE_SIZE) });
    if (view.state) q.set("state", view.state);
    let res = null;
    let body = null;
    try {
      res = await fetch(`/api/digidollar/vaults?${q}`, { cache: "no-store", headers: { Accept: "application/json" } });
      if ((res.headers.get("content-type") || "").includes("application/json")) body = await res.json();
    } catch {
      res = null;
    }
    if (res && res.ok && body) {
      // A page past the end (vaults go away in a reorg): show the last one.
      const pages = Math.max(1, Math.ceil((body.total || 0) / (body.pageSize || PAGE_SIZE)));
      if (body.page > pages) { view.page = pages; inFlight = false; return load(); }
      err.classList.add("hidden");
      $("vault-list").classList.remove("stale");
      render(body);
    } else {
      err.textContent = errorText(body, res && res.status);
      err.classList.remove("hidden");
      $("vault-list").classList.add("stale");
    }
  } finally {
    inFlight = false;
    $("vaults-refresh").disabled = false;
  }
}

function schedule() {
  clearTimeout(timer);
  if (!document.hidden) timer = setTimeout(async () => { await load(); schedule(); }, REFRESH_MS);
}

async function refreshNow() {
  await load();
  schedule();
}

function show(state, page, focusList) {
  view.state = state;
  view.page = page;
  document.querySelectorAll(".vault-filter button").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.state === state)));
  refreshNow().then(() => { if (focusList) $("vault-list").focus({ preventScroll: false }); });
}

document.querySelectorAll(".vault-filter button").forEach((b) => b.addEventListener("click", () => show(b.dataset.state, 1, false)));
$("vaults-prev").addEventListener("click", () => show(view.state, Math.max(1, view.page - 1), true));
$("vaults-next").addEventListener("click", () => show(view.state, view.page + 1, true));
$("vaults-refresh").addEventListener("click", refreshNow);

document.addEventListener("visibilitychange", () => {
  if (document.hidden) clearTimeout(timer);
  else refreshNow();
});
document.addEventListener("keydown", (ev) => {
  if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.target.closest("input, textarea")) return;
  if (ev.key === "r" || ev.key === "R") { ev.preventDefault(); refreshNow(); }
});

refreshNow();

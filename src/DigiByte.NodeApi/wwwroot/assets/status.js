// Status page (specs/038, User Story 1). Polls the shared reading at /api/status every 15 s.
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self'). Stores nothing.

import { createBlockBox } from "./block.js";
import { createTxBox } from "./tx.js";
import { drawTrend } from "./trend.js";
import { drawLcd, fmtClock } from "./lcd.js";
import { openFold } from "./panels.js";
import { play, switchSound } from "./sounds.js";

const POLL_MS = 15000;
const BASE_TITLE = "DigiByte Node API status";

const $ = (id) => document.getElementById(id);

const STATES = {
  ok: { text: "Healthy", title: "The node is healthy", cls: "ok" },
  syncing: { text: "Syncing", title: "The node is catching up", cls: "warn" },
  starting: { text: "Starting", title: "The node is starting up", cls: "warn" },
  unreachable: { text: "Unreachable", title: "The node isn't answering", cls: "bad" },
};

let inFlight = false;
let paused = false;
let timer = null;
let last = null; // last good snapshot
let lastTakenAt = null; // time of the reading on screen
const samples = []; // { t, v } from this tab's readings (blocks, or index height), to estimate speed (memory only)
let sampleMode = null; // "blocks" or "index": what the samples measure
const SAMPLE_WINDOW_MS = 10 * 60 * 1000;

// ---------------------------------------------------------------- formatting

function fmtInt(n) {
  return typeof n === "number" ? n.toLocaleString("en-US") : "–";
}

function fmtDuration(seconds) {
  if (seconds < 60) return `${Math.max(0, Math.round(seconds))} s`;
  if (seconds < 3600) return `${Math.floor(seconds / 60)} min`;
  if (seconds >= 365 * 86400) {
    const years = seconds / (365.25 * 86400);
    return `${years.toFixed(years < 10 ? 1 : 0)} years`;
  }
  if (seconds >= 86400) {
    const d = Math.floor(seconds / 86400);
    const hours = Math.floor((seconds % 86400) / 3600);
    return hours ? `${d} d ${hours} h` : `${d} d`;
  }
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  return m ? `${h} h ${m} min` : `${h} h`;
}

function fmtAge(seconds) {
  return typeof seconds === "number" ? `${fmtDuration(seconds)} ago` : "–";
}

function fmtTime(iso) {
  const d = new Date(iso);
  return isNaN(d) ? "–" : d.toLocaleTimeString("en-US");
}

// ---------------------------------------------------------------- small helpers

function setBadge(el, text, cls) {
  el.textContent = text;
  el.className = `badge ${cls}`;
}

/** Colours a card's edge: ok, warn, bad, or none. */
function tone(id, cls) {
  const card = $(id);
  card.classList.remove("tone-ok", "tone-warn", "tone-bad");
  if (cls) card.classList.add(`tone-${cls}`);
}

// ---------------------------------------------------------------- motion

const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
const shown = new WeakMap(); // element → number on screen

/** Briefly highlights a value that just changed. */
function bump(el) {
  if (reduceMotion.matches) return;
  el.classList.remove("bump");
  void el.offsetWidth; // restart the animation
  el.classList.add("bump");
}

/**
 * Shows a number, counting from the previous one when it changes (about 0.7 s, eased).
 * The first value and any value under reduced motion is shown at once.
 */
function countTo(el, value, format) {
  const from = shown.get(el);
  shown.set(el, value);
  if (typeof value !== "number" || !isFinite(value)) { el.textContent = format(value); return; }
  if (typeof from !== "number" || from === value || reduceMotion.matches || document.hidden) {
    el.textContent = format(value);
    return;
  }
  bump(el);
  const start = performance.now();
  const ms = 700;
  const step = (now) => {
    if (shown.get(el) !== value) return; // a newer value took over
    const t = Math.min(1, (now - start) / ms);
    const eased = 1 - Math.pow(1 - t, 3);
    const v = from + (value - from) * eased;
    el.textContent = format(t < 1 && Number.isInteger(value) && Number.isInteger(from) ? Math.round(v) : t < 1 ? v : value);
    if (t < 1) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

/** Sets text, and highlights it if it changed since the last reading. */
function setText(el, text) {
  if (el.textContent !== text && el.textContent !== "–" && el.textContent !== "") bump(el);
  el.textContent = text;
}

/** The bays switch on one after another the first time real figures arrive. */
let entered = false;
function enterOnce() {
  if (entered) return;
  entered = true;
  document.querySelectorAll("#figures .bay").forEach((bay, i) => bay.style.setProperty("--i", String(i)));
  document.body.classList.add("entered");
}

function setFigure(id, figure, format, animate) {
  const el = $(id);
  if (figure && figure.available) {
    el.classList.remove("unavailable");
    if (animate) countTo(el, figure.value, format);
    else el.textContent = format(figure.value);
    return true;
  }
  shown.delete(el);
  el.textContent = "unavailable";
  el.classList.add("unavailable");
  return false;
}

function setHero(cls, title, summary) {
  $("hero").className = `hero screen ${cls}`;
  $("node").dataset.state = cls;
  $("state-title").textContent = title;
  $("summary").textContent = summary;
}

function tickUpdated() {
  const t = $("checked");
  if (!lastTakenAt) return;
  drawLcd("checked-lcd", fmtClock((Date.now() - lastTakenAt.getTime()) / 1000));
  const seconds = (Date.now() - lastTakenAt.getTime()) / 1000;
  t.textContent = seconds < 5 ? "just now" : `${fmtDuration(seconds)} ago`;
  t.dateTime = lastTakenAt.toISOString();
  t.title = lastTakenAt.toLocaleString("en-US");
}

function restartCountdown() {
  const bar = $("countdown");
  bar.classList.remove("run");
  if (paused || document.hidden) return;
  void bar.offsetWidth; // restart the CSS animation
  bar.classList.add("run");
}

// ---------------------------------------------------------------- render

/**
 * Caught up with the network but the transaction index is still building: the chain is done, the index is the wait.
 * Needs the index height, which older servers don't send.
 */
function indexing(s) {
  return s.state === "syncing" && s.txindex === false && typeof s.txindexHeight === "number" &&
    typeof s.blocks === "number" && s.blocks > 0 && typeof s.lag === "number" && s.lag <= 3;
}

function summaryOf(s) {
  if (indexing(s))
    return "It has the whole chain and is building its transaction index. Wallet history from this node may be incomplete until it's done.";
  switch (s.state) {
    case "ok":
      return `In sync with the network through ${fmtInt(s.peers)} peer${s.peers === 1 ? "" : "s"}.`;
    case "syncing":
      return "It's working through the chain to reach the network. Wallet data from this node may be out of date until it's done.";
    case "starting":
      // The node's own words for the step it's on (e.g. "Reconstructing oracle prices: 37305 of 172800 blocks").
      return s.startup && s.startup.step
        ? `${s.startup.step.replace(/\d{4,}/g, (n) => fmtInt(Number(n)))}.`
        : "Loading the block index. This can take a few minutes after a restart.";
    default:
      return "No answer from the node.";
  }
}

function fmtBytes(bytes) {
  const gb = bytes / 1e9;
  if (gb >= 1000) return `${(gb / 1000).toFixed(2)} TB`;
  if (gb >= 1) return `${gb.toFixed(gb < 10 ? 2 : 1)} GB`;
  return `${(bytes / 1e6).toFixed(0)} MB`;
}

function renderDisk(s) {
  const note = $("disk-note");
  if (!setFigure("disk", s.sizeOnDiskBytes, fmtBytes)) {
    tone("f-disk", null);
    note.textContent = "blockchain on disk";
    return;
  }
  const kind = s.pruned === true ? "pruned node" : s.pruned === false ? "full node" : "blockchain on disk";
  // While catching up, a straight-line guess at the final size. Later blocks are bigger, so it's a floor, not a forecast.
  const progress = typeof s.syncProgress === "number" ? s.syncProgress : null;
  note.textContent = s.state === "syncing" && s.pruned !== true && progress && progress > 0.05 && progress < 0.999
    ? `${kind} · at least ${fmtBytes(s.sizeOnDiskBytes.value / progress)} when synced`
    : kind;
  tone("f-disk", "ok");
}

function fmtPct(p) {
  const pct = p * 100;
  // Enough digits to see it move between checks, without false precision.
  return pct >= 99.995 ? "100" : pct.toFixed(pct < 10 ? 3 : 2);
}

/** Blocks a minute over the last few minutes of readings of `value`, or null until there's enough to say. */
function syncRate(s, mode, value) {
  const t = new Date(s.takenAt).getTime();
  if (typeof value !== "number" || isNaN(t)) return null;
  if (sampleMode !== mode) { samples.length = 0; sampleMode = mode; }
  if (!samples.length || samples[samples.length - 1].t !== t) samples.push({ t, v: value });
  while (samples.length > 2 && t - samples[0].t > SAMPLE_WINDOW_MS) samples.shift();
  const first = samples[0];
  const minutes = (t - first.t) / 60000;
  if (minutes < 0.4 || value <= first.v) return null;
  return (value - first.v) / minutes;
}

function renderSync(s) {
  const panel = $("sync-panel");
  const syncing = s.state === "syncing" && typeof s.blocks === "number" && typeof s.headers === "number" && s.headers > 0;
  panel.classList.toggle("hidden", !syncing);
  if (!syncing) { samples.length = 0; sampleMode = null; return; }

  // Two phases: blocks catching up to the network, then the transaction index catching up to the blocks.
  const index = indexing(s);
  const done = index ? Math.min(s.txindexHeight, s.blocks) : s.blocks;
  const target = index ? s.blocks : s.headers;
  const progress = index ? done / target : typeof s.syncProgress === "number" ? s.syncProgress : s.blocks / s.headers;
  const left = Math.max(0, target - done);
  const word = index ? "indexed" : "synced";
  $("sync-pct").textContent = fmtPct(progress);
  $("sync-label").textContent = index ? "transaction index built" : "synced";
  $("hero-bar").value = progress;
  $("hero-bar").setAttribute("aria-label", index ? "Transaction index progress" : "Sync progress");
  $("hero-bar").setAttribute("aria-valuetext", `${fmtPct(progress)}% ${word}`);
  $("sync-blocks").textContent = index
    ? `indexed to block ${fmtInt(done)} of ${fmtInt(target)} · ${fmtInt(left)} to go · chain is up to date`
    : `block ${fmtInt(s.blocks)} of ${fmtInt(s.headers)} · ${fmtInt(left)} to go`;
  $("sync-target").textContent = `Block ${fmtInt(target)}`;

  const rate = syncRate(s, index ? "index" : "blocks", done);
  if (rate === null) {
    $("sync-eta").textContent = "Measuring speed…";
    $("sync-rate").textContent = "keep this page open for a minute";
  } else {
    $("sync-eta").textContent = `about ${fmtDuration((left / rate) * 60)} left`;
    $("sync-rate").textContent = `${fmtInt(Math.round(rate))} blocks a minute, estimated`;
  }
  document.title = `${fmtPct(progress).replace(/\.\d+$/, "")}% ${index ? "indexing" : "syncing"} · ${BASE_TITLE}`;
}

function render(s) {
  document.body.classList.remove("loading");
  const state = STATES[s.state] || { text: s.state, title: s.state, cls: "neutral" };
  setBadge($("state"), state.text, state.cls);
  setHero(state.cls, indexing(s) ? "The node is building its transaction index" : state.title, summaryOf(s));
  // The height first, so a tab in the background still tells it.
  document.title = `${state.cls === "ok" && isNum(s.blocks) ? `${fmtInt(s.blocks)} · ` : ""}${state.text} · ${BASE_TITLE}`;

  const net = $("network");
  net.textContent = s.network === "testnet" ? "Testnet" : "Mainnet";
  net.classList.remove("hidden");

  lastTakenAt = new Date(s.takenAt);
  tickUpdated();

  renderStartup(s);
  const down = s.state === "unreachable";
  // While the node starts, the cards show the last reading from before the restart (marked as such) instead of dashes.
  const f = s.state === "starting" && s.lastGood ? s.lastGood : s;

  // Chain
  countTo($("blocks"), f.blocks, (v) => {
    drawLcd("blocks-lcd", isNum(v) ? fmtInt(v) : "--,---,---");
    return fmtInt(v);
  });
  $("headers").textContent = typeof f.headers === "number" ? `best known header ${fmtInt(f.headers)}` : "";
  tone("f-blocks", down ? null : "ok");

  const lag = $("lag");
  const bar = $("sync-bar");
  if (typeof f.lag === "number") {
    lag.textContent = f.lag === 0 ? "Up to date" : `${fmtInt(f.lag)} behind`;
    tone("f-lag", f.lag === 0 ? "ok" : f.lag > 10 ? "warn" : "ok");
  } else {
    lag.textContent = "–";
    tone("f-lag", null);
  }
  if (typeof f.syncProgress === "number") {
    $("progress").textContent = `${(f.syncProgress * 100).toFixed(2)}% synced`;
    bar.value = f.syncProgress;
    bar.classList.remove("hidden");
  } else {
    $("progress").textContent = "";
    bar.classList.add("hidden");
  }

  if (setFigure("lastblock", f.lastBlockAgeSeconds, fmtDuration)) {
    const age = f.lastBlockAgeSeconds.value;
    // While catching up, the newest block it has is old by design: that's progress, not a fault.
    tone("f-lastblock", f.state === "syncing" ? "warn" : age > 1800 ? "bad" : age > 600 ? "warn" : "ok");
    tipSince = s.state === "ok" ? Date.now() - age * 1000 : null; // the clock only runs on a live reading
    drawTipAge(f.state === "ok" ? age : null); // while catching up its newest block is old by design
  } else {
    tone("f-lastblock", null);
    tipSince = null;
    drawTipAge(null);
  }

  // Network
  countTo($("peers"), f.peers, fmtInt);
  if (typeof f.peers === "number") {
    tone("f-peers", f.peers === 0 ? "bad" : f.peers < 4 ? "warn" : "ok");
    $("peers-note").textContent = f.peers === 0 ? "no connections" : f.peers < 4 ? "few connections" : "connected nodes";
  } else {
    tone("f-peers", null);
    $("peers-note").textContent = "connected nodes";
  }
  tone("f-mempool", setFigure("mempool", f.mempoolTxCount, fmtInt, true) ? "ok" : null);

  // Node
  $("txindex").textContent = down ? "–" : f.txindex ? "Ready" : "Building";
  $("txindex-note").textContent = !down && !f.txindex && typeof f.txindexHeight === "number"
    ? `at block ${fmtInt(f.txindexHeight)}`
    : "needed for wallet history";
  tone("f-txindex", down ? null : f.txindex ? "ok" : "warn");
  $("version").textContent = f.nodeVersion || "–";
  const vnote = $("version-note");
  if (f.versionOk === false && f.recommendedVersion) {
    vnote.textContent = `Older than the recommended ${f.recommendedVersion}`;
    vnote.className = "note warn";
    tone("f-version", "warn");
  } else {
    vnote.textContent = f.recommendedVersion ? `recommended ${f.recommendedVersion}` : "";
    vnote.className = "note";
    tone("f-version", f.nodeVersion ? "ok" : null);
  }

  drawPeers(f);
  drawMempool(f);
  renderDisk(f);
  renderDetails(f.details, f);
  renderDigiDollar(f.digiDollar || { enabled: false }, f.blocks);
  renderSync(s);
  drawKeys(f);
  $("build").textContent = s.build || "–";
  lightBays(down || s.state === "starting"); // before a restart's figures say nothing about now
  if (!down) enterOnce();
}

// ---------------------------------------------------------------- the machine

const LIGHTS = { ok: "all good", warn: "needs attention", bad: "problem", off: "no reading" };

/** Each bay's light shows the worst of what's in it; the row under the screen repeats them. */
function lightBays(off) {
  document.querySelectorAll("#figures .bay").forEach((bay) => {
    const has = (selector) => [...bay.querySelectorAll(selector)].some((el) => !el.closest(".hidden"));
    const light = off ? "off"
      : has(".tone-bad, .badge.bad") ? "bad"
      : has(".tone-warn, .badge.warn, .notice") ? "warn"
      : has(".tone-ok") ? "ok" : "off";
    bay.dataset.light = light;
    const link = document.querySelector(`.lights [data-bay="${bay.id}"]`);
    link.dataset.light = light;
    link.title = LIGHTS[light];
    link.querySelector(".sr-only").textContent = `: ${LIGHTS[light]}`;
    if (light === "warn" || light === "bad") openFold(bay.id); // folded on a phone: show what's wrong
  });
}

/** The one figure on each key in the row under the screen. */
function drawKeys(f) {
  const chain = (f.details && f.details.chain) || {};
  const dd = f.digiDollar || {};
  const value = (figure, format) => (figure && figure.available ? format(figure.value) : "–");
  const readings = {
    "bay-chain": isNum(f.syncProgress) ? `${fmtPct(f.syncProgress)}%` : "–",
    "bay-mining": chain.tipAlgo ? algoName(chain.tipAlgo) : "–",
    "bay-mempool": value(f.mempoolTxCount, (n) => `${fmtInt(n)} tx`),
    "bay-network": isNum(f.peers) ? `${fmtInt(f.peers)} ${f.peers === 1 ? "peer" : "peers"}` : "–",
    "bay-storage": value(f.sizeOnDiskBytes, fmtBytes),
    "bay-digidollar": dd.enabled ? value(dd.oraclePriceUsd, fmtPrice) : "Off",
  };
  document.querySelectorAll(".lights [data-bay]").forEach((key) => {
    key.querySelector(".reading").textContent = readings[key.dataset.bay];
  });
}

const MAX_CELLS = 48;

/**
 * Draws a bank of slots, one lit per thing counted: peers in the network ports, waiting transactions in the memory.
 * `groups` is [{ count, cls }]. Past the last slot it says how many more there are.
 */
function drawCells(id, groups, least) {
  const lit = groups.flatMap((g) => Array(Math.min(MAX_CELLS, g.count)).fill(g.cls)).slice(0, MAX_CELLS);
  const total = groups.reduce((sum, g) => sum + g.count, 0);
  const slots = Math.min(MAX_CELLS, Math.max(least, Math.ceil(total / 12) * 12));
  const cells = Array.from({ length: slots }, (_, i) => {
    const cell = document.createElement("i");
    if (lit[i]) cell.className = lit[i];
    return cell;
  });
  if (total > slots) {
    const more = document.createElement("span");
    more.textContent = `+${fmtInt(total - slots)}`;
    cells.push(more);
  }
  $(id).replaceChildren(...cells);
}

function drawPeers(s) {
  const n = (s.details && s.details.network) || {};
  drawCells("peer-ports", isNum(n.peersIn) && isNum(n.peersOut)
    ? [{ count: n.peersOut, cls: "out" }, { count: n.peersIn, cls: "in" }]
    : [{ count: isNum(s.peers) ? s.peers : 0, cls: "out" }], 24);
}

function drawMempool(s) {
  const waiting = s.mempoolTxCount && s.mempoolTxCount.available ? s.mempoolTxCount.value : 0;
  drawCells("mempool-cells", [{ count: waiting, cls: "tx" }], 24);
}

// ---------------------------------------------------------------- starting up

function renderStartup(s) {
  const starting = s.state === "starting";
  const st = starting ? s.startup : null;
  const panel = $("startup-panel");
  panel.classList.toggle("hidden", !starting);
  document.body.classList.toggle("from-before", starting && !!s.lastGood);
  const before = $("before-note");
  if (starting && s.lastGood) {
    const ago = (new Date(s.takenAt) - new Date(s.lastGood.takenAt)) / 1000;
    const at = typeof s.lastGood.blocks === "number" ? ` at block ${fmtInt(s.lastGood.blocks)}` : "";
    before.textContent = `The figures below are from before the restart: the last reading${at}, ${fmtDuration(Math.max(0, ago))} ago. They update once the node is up.`;
    before.classList.remove("hidden");
  } else {
    before.classList.add("hidden");
  }
  if (!starting) return;

  const bar = $("startup-bar");
  const hasProgress = st && typeof st.done === "number" && typeof st.total === "number" && st.total > 0;
  bar.classList.toggle("hidden", !hasProgress);
  if (hasProgress) bar.value = st.done / st.total;
  const parts = [];
  if (st && st.since) parts.push(`Starting for ${fmtDuration(Math.max(0, (new Date(s.takenAt) - new Date(st.since)) / 1000))}`);
  if (hasProgress) parts.push(`${Math.floor((st.done / st.total) * 100)}% of this step`);
  $("startup-meta").textContent = parts.join(" · ");
}

// ---------------------------------------------------------------- node details

function fmtSize(bytes) {
  if (!isNum(bytes)) return "–";
  if (bytes >= 1e9) return fmtBytes(bytes);
  if (bytes >= 1e6) return `${(bytes / 1e6).toFixed(bytes < 1e7 ? 1 : 0)} MB`;
  if (bytes >= 1e3) return `${(bytes / 1e3).toFixed(bytes < 1e4 ? 1 : 0)} kB`;
  return `${bytes} B`;
}

function fmtHashrate(h) {
  const units = ["H/s", "kH/s", "MH/s", "GH/s", "TH/s", "PH/s", "EH/s"];
  let i = 0;
  while (h >= 1000 && i < units.length - 1) { h /= 1000; i++; }
  return `${h.toFixed(h < 10 ? 2 : h < 100 ? 1 : 0)} ${units[i]}`;
}

function fmtDgb(n) {
  return `${n.toLocaleString("en-US", { maximumFractionDigits: n < 1 ? 6 : 4 })} DGB`;
}

const ALGO_NAMES = { sha256d: "SHA-256", scrypt: "Scrypt", skein: "Skein", qubit: "Qubit", odo: "Odocrypt" };
const algoName = (a) => ALGO_NAMES[a] || a || "unknown";
const algoClass = (a) => `algo-${ALGO_NAMES[a] ? a : "other"}`;

const NET_NAMES = { ipv4: "IPv4", ipv6: "IPv6", onion: "Tor", i2p: "I2P", cjdns: "CJDNS" };

function renderDetails(d, s) {
  d = d || {};
  renderMempool(d.mempool);
  renderNetwork(d.network);
  renderChain(d.chain);
  renderRecentBlocks(d.recentBlocks || [], s);
  renderAlgorithms(d.algorithms, d.recentBlocks || [], d.chain);
}

function renderMempool(m) {
  const bar = $("mempool-bar");
  if (!m) {
    ["mempool-size", "mempool-fees", "mempool-minfee"].forEach((id) => setValue(id, null));
    $("mempool-usage").textContent = "memory used";
    bar.classList.add("hidden");
    ["f-mempool-size", "f-mempool-fees", "f-mempool-minfee"].forEach((id) => tone(id, null));
    return;
  }
  countTo($("mempool-size"), m.bytes, fmtSize);
  const fill = isNum(m.usageBytes) && isNum(m.maxBytes) && m.maxBytes > 0 ? Math.min(1, m.usageBytes / m.maxBytes) : null;
  $("mempool-usage").textContent = isNum(m.usageBytes)
    ? `${fmtSize(m.usageBytes)} of ${isNum(m.maxBytes) ? fmtSize(m.maxBytes) : "–"} memory`
    : "memory used";
  bar.classList.toggle("hidden", fill === null);
  bar.classList.toggle("high", fill !== null && fill > 0.8);
  if (fill !== null) bar.style.setProperty("--fill", String(fill));
  tone("f-mempool-size", fill === null ? null : fill > 0.8 ? "warn" : "ok");

  countTo($("mempool-fees"), m.totalFeeDgb, (v) => (isNum(v) ? fmtDgb(v) : "–"));
  tone("f-mempool-fees", isNum(m.totalFeeDgb) ? "ok" : null);
  setText($("mempool-minfee"), isNum(m.minFeeDgbPerKb) ? `${m.minFeeDgbPerKb}` : "–");
  tone("f-mempool-minfee", isNum(m.minFeeDgbPerKb) ? "ok" : null);
}

function renderNetwork(n) {
  if (!n) n = {};
  if (isNum(n.peersIn) && isNum(n.peersOut)) $("peers-note").textContent = `${fmtInt(n.peersOut)} out · ${fmtInt(n.peersIn)} in`;

  countTo($("traffic-in"), n.bytesReceived, (v) => `↓ ${fmtSize(v)}`);
  countTo($("traffic-out"), n.bytesSent, (v) => `↑ ${fmtSize(v)}`);
  tone("f-traffic", isNum(n.bytesReceived) ? "ok" : null);

  setText($("uptime"), isNum(n.uptimeSeconds) ? fmtDuration(n.uptimeSeconds) : "–");
  $("uptime-note").textContent = isNum(n.uptimeSeconds)
    ? `started ${new Date(Date.now() - n.uptimeSeconds * 1000).toLocaleString("en-US", { dateStyle: "medium", timeStyle: "short" })}`
    : "since the node last started";
  tone("f-uptime", isNum(n.uptimeSeconds) ? (n.uptimeSeconds < 600 ? "warn" : "ok") : null);

  const reach = Array.isArray(n.reachable) ? n.reachable.map((x) => NET_NAMES[x] || x) : [];
  setText($("reach"), reach.length ? reach.join(" · ") : "–");
  $("protocol").textContent = isNum(n.protocolVersion) ? `protocol ${n.protocolVersion}` : "";
  tone("f-reach", reach.length ? "ok" : null);

  const warn = $("node-warning");
  warn.textContent = n.warnings ? `The node warns: ${n.warnings}` : "";
  warn.classList.toggle("hidden", !n.warnings);
}

let tipSince = null; // when the newest block was found, by this device's clock

const AGE_TOP = 60; // seconds at the end of the bar; the 15 s mark in the CSS sits at a quarter of it

function drawTipAge(age) {
  const bar = $("tip-age");
  bar.classList.toggle("hidden", age === null);
  if (age !== null) bar.style.setProperty("--age", String(Math.min(1, age / AGE_TOP)));
}

/** Lets the newest block's age run on between readings. */
function tickTip() {
  if (tipSince === null || paused || $("node").classList.contains("stale")) return;
  const age = Math.max(0, (Date.now() - tipSince) / 1000);
  $("lastblock").textContent = fmtDuration(age);
  drawTipAge(age);
}

/** A counter with a wheel per digit, each rolling to its number. The plain number stays for screen readers. */
function drawOdometer(n) {
  const box = $("tx-odometer");
  const has = isNum(n);
  box.classList.toggle("hidden", !has);
  $("txcount").classList.toggle("sr-only", has);
  if (!has) return;
  const text = fmtInt(Math.round(n));
  if (box.children.length !== text.length) {
    box.replaceChildren(...[...text].map((ch) => {
      const slot = document.createElement("span");
      if (ch === ",") { slot.className = "comma"; slot.textContent = ","; return slot; }
      slot.className = "wheel";
      const strip = document.createElement("i");
      for (let d = 0; d < 10; d++) {
        const digit = document.createElement("b");
        digit.textContent = String(d);
        strip.append(digit);
      }
      slot.append(strip);
      return slot;
    }));
    void box.offsetWidth; // so the first number rolls in too
  }
  [...text].forEach((ch, i) => { if (ch !== ",") box.children[i].style.setProperty("--n", ch); });
}

function renderChain(c) {
  c = c || {};
  drawOdometer(c.txCount);
  $("tip-cube").className = `cube ${algoClass(c.tipAlgo)}`;
  $("tip-cube").classList.toggle("hidden", !c.tipAlgo);
  countTo($("txcount"), c.txCount, (v) => (isNum(v) ? fmtInt(Math.round(v)) : "–"));
  $("txrate").textContent = isNum(c.txPerSecond)
    ? `about ${fmtInt(Math.round(c.txPerSecond * 86400))} a day lately`
    : "on the chain so far";
  tone("f-txcount", isNum(c.txCount) ? "ok" : null);
  $("lastblock-note").textContent = c.tipAlgo
    ? `mined with ${algoName(c.tipAlgo)}${isNum(c.tipTxs) ? ` · ${fmtInt(c.tipTxs)} tx` : ""}`
    : "age of the newest block";
}

const seenBlocks = new Set(); // heights already drawn, so only new ones slide in

// ---------------------------------------------------------------- recent blocks carousel

function blockGap(strip) {
  return parseFloat(getComputedStyle(strip).columnGap) || 0;
}

/** Enables the arrows and "Latest" for where the strip is, and fades the edges that have more. */
function updateCarousel() {
  const strip = $("block-strip");
  const max = strip.scrollWidth - strip.clientWidth;
  const atStart = strip.scrollLeft <= 4;
  const atEnd = strip.scrollLeft >= max - 4;
  $("blocks-prev").disabled = atStart;
  $("blocks-latest").disabled = atStart;
  $("blocks-next").disabled = atEnd || max <= 0;
  const c = $("blocks-carousel");
  c.classList.toggle("more-before", !atStart);
  c.classList.toggle("more-after", !atEnd && max > 0);
}

let glide = 0; // id of the running glide, so a newer one takes over

/**
 * Scrolls the strip to a position with an eased glide. Done by hand rather than with smooth scrolling, which some
 * browsers don't run on a snapping strip; snapping is paused while it glides and settles on a block after.
 */
function glideTo(left) {
  const strip = $("block-strip");
  const target = Math.max(0, Math.min(left, strip.scrollWidth - strip.clientWidth));
  const from = strip.scrollLeft;
  const id = ++glide;
  if (reduceMotion.matches || Math.abs(target - from) < 2) { strip.scrollLeft = target; return; }
  strip.classList.add("gliding");
  const start = performance.now();
  const ms = 520;
  const step = (now) => {
    if (id !== glide) return;
    const t = Math.min(1, (now - start) / ms);
    strip.scrollLeft = from + (target - from) * (1 - Math.pow(1 - t, 3));
    if (t < 1) requestAnimationFrame(step);
    else strip.classList.remove("gliding");
  };
  requestAnimationFrame(step);
}

/** Moves by about a screenful of whole blocks. */
function pageBlocks(direction) {
  const strip = $("block-strip");
  const first = strip.firstElementChild;
  const step = first ? first.getBoundingClientRect().width + blockGap(strip) : 120;
  const perPage = Math.max(1, Math.floor(strip.clientWidth / step) - 1);
  const index = Math.round(strip.scrollLeft / step) + direction * perPage;
  glideTo(index * step);
}

(function wireCarousel() {
  const strip = $("block-strip");
  $("blocks-prev").addEventListener("click", () => pageBlocks(-1));
  $("blocks-next").addEventListener("click", () => pageBlocks(1));
  $("blocks-latest").addEventListener("click", () => glideTo(0));
  strip.addEventListener("scroll", updateCarousel, { passive: true });
  window.addEventListener("resize", updateCarousel);

  // Mouse drag to scroll (touch and trackpads already scroll natively).
  let drag = null;
  let dragged = false;
  strip.addEventListener("pointerdown", (e) => {
    dragged = false;
    if (e.pointerType !== "mouse" || e.button !== 0) return;
    drag = { x: e.clientX, left: strip.scrollLeft, moved: false };
  });
  window.addEventListener("pointermove", (e) => {
    if (!drag) return;
    const dx = e.clientX - drag.x;
    if (!drag.moved && Math.abs(dx) < 4) return;
    if (!drag.moved) { drag.moved = true; strip.classList.add("dragging"); }
    strip.scrollLeft = drag.left - dx;
  });
  strip.addEventListener("dragstart", (e) => e.preventDefault());
  window.addEventListener("pointerup", () => {
    if (!drag) return;
    dragged = drag.moved; // the click that ends a drag doesn't open the block under it
    if (drag.moved) strip.classList.remove("dragging"); // snapping resumes and settles on a block
    drag = null;
  });

  strip.addEventListener("click", (e) => {
    const button = e.target.closest(".b-open");
    if (!button || dragged) { dragged = false; return; }
    const brief = drawnBlocks.find((b) => b.hash === button.dataset.hash);
    if (brief) blockBox.toggle(brief);
  });
  strip.addEventListener("keydown", (e) => {
    const buttons = [...strip.querySelectorAll(".b-open")];
    const at = buttons.indexOf(e.target);
    if (at < 0) return;
    const to = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: buttons.length - 1 }[e.key];
    if (to === undefined) return;
    e.preventDefault();
    if (!buttons[to]) return;
    buttons.forEach((b, i) => { b.tabIndex = i === to ? 0 : -1; });
    buttons[to].focus({ preventScroll: true });
    const li = buttons[to].parentElement;
    const left = li.offsetLeft - strip.offsetLeft;
    if (left < strip.scrollLeft || left + li.offsetWidth > strip.scrollLeft + strip.clientWidth) glideTo(to < at ? left - 6 : left + li.offsetWidth - strip.clientWidth + 6);
  });
  $("recent").addEventListener("keydown", (e) => {
    if (e.key !== "Escape" || !blockBox.openHash()) return;
    blockBox.close();
  });
})();

let drawnBlocks = []; // the blocks on the chain now

/** Runs a block's links on the page's own clock, so the pulse goes on down the chain however often it's redrawn. */
function keepPulse(li) {
  if ($("node").classList.contains("paused") || li.classList.contains("new")) return;
  for (const a of li.getAnimations({ subtree: true })) {
    if (a.animationName === "link-glow" || a.animationName === "chain-sway") a.startTime = 0;
  }
}

// Only what's on screen moves: the sections, and the blocks within the chain's window.
const sectionWatch = new IntersectionObserver((entries) => {
  for (const e of entries) e.target.classList.toggle("offscreen", !e.isIntersecting);
});
document.querySelectorAll("#hero, #figures > .bay").forEach((section) => sectionWatch.observe(section));

const blockWatch = new IntersectionObserver((entries) => {
  for (const e of entries) {
    const back = e.isIntersecting && e.target.classList.contains("away");
    e.target.classList.toggle("away", !e.isIntersecting);
    if (back) keepPulse(e.target);
  }
});

function watchBlocks(items) {
  blockWatch.disconnect();
  for (const li of items) { keepPulse(li); blockWatch.observe(li); }
}

/** Marks the open block on the chain. Closing gives the keyboard back to it. */
const blockBox = createBlockBox({
  algoName, algoClass, fmtAge, fmtSize,
  onChange(hash) {
    const inBox = $("block-box").contains(document.activeElement);
    if (hash) txBox.close();
    markOpenBlock(hash);
    keepLink(hash);
    if (!hash && inBox) $("block-strip").querySelector('.b-open[tabindex="0"]')?.focus();
  },
});

const txBox = createTxBox({
  fmtAge, fmtSize,
  tipHeight: () => (last && isNum(last.blocks) ? last.blocks : null),
  openBlock: (hash) => blockBox.show(hash),
  onChange(txid) {
    if (txid) history.replaceState(null, "", `#tx/${txid}`);
    else if (location.hash.startsWith("#tx/")) history.replaceState(null, "", location.pathname + location.search);
  },
});

/** A 64-character hash can be a block's or a transaction's, and nothing in it says which: asks for the transaction first. */
async function findHash(hash, focus = false) {
  const note = $("block-q-note");
  note.textContent = "Looking it up…";
  try {
    if (await txBox.show(hash)) {
      note.textContent = "";
      blockBox.close();
      if (focus) $("tx-title").focus({ preventScroll: true });
      return;
    }
  } catch { /* the block answer will say if the node is out of reach */ }
  if (note.textContent !== "Looking it up…") return; // typing went on
  note.textContent = "";
  txBox.close();
  blockBox.show(hash);
}

/** The address names the open block, so it can be shared: /#block/{hash}. */
function keepLink(hash) {
  if (hash && /^[0-9a-f]{64}$/.test(hash)) history.replaceState(null, "", `#block/${hash}`);
  else if (!hash && location.hash.startsWith("#block/")) history.replaceState(null, "", location.pathname + location.search);
}

/** Opens the block the address names, if it names one. */
function openLinkedBlock(ev) {
  const t = /^#tx\/([0-9a-f]{64})$/i.exec(location.hash);
  if (t && t[1].toLowerCase() !== txBox.openId()) { $("recent").scrollIntoView(); findHash(t[1].toLowerCase(), !!ev); return; }
  const m = /^#block\/([0-9a-f]{64}|\d{1,9})$/i.exec(location.hash);
  if (!m || m[1].toLowerCase() === blockBox.openHash()) return;
  blockBox.show(m[1].toLowerCase());
  $("recent").scrollIntoView();
}
window.addEventListener("hashchange", openLinkedBlock);

$("block-find").addEventListener("submit", (ev) => {
  ev.preventDefault();
  const q = $("block-q").value.trim().toLowerCase();
  const height = q.replace(/[,.\s]/g, ""); // 24,819,853 as the page writes it
  const ref = /^\d{1,9}$/.test(height) ? String(Number(height)) : /^[0-9a-f]{64}$/.test(q) ? q : null;
  $("block-q").setAttribute("aria-invalid", String(!ref));
  $("block-q-note").textContent = ref ? "" : "Type a block height, such as 24819853, or the whole 64 characters of a block hash or transaction ID.";
  if (!ref) return;
  if (ref.length === 64) findHash(ref);
  else { txBox.close(); blockBox.show(ref); }
});
$("block-q").addEventListener("input", () => {
  $("block-q").removeAttribute("aria-invalid");
  $("block-q-note").textContent = "";
});

function markOpenBlock(hash) {
  const buttons = [...$("block-strip").querySelectorAll(".b-open")];
  const known = buttons.some((b) => b.dataset.hash === hash);
  buttons.forEach((b) => {
    const isOpen = b.dataset.hash === hash;
    b.setAttribute("aria-expanded", String(isOpen));
    b.parentElement.classList.toggle("open", isOpen);
    if (known) b.tabIndex = isOpen ? 0 : -1;
  });
}

function renderRecentBlocks(blocks, s) {
  const panel = $("recent");
  panel.classList.toggle("hidden", blocks.length === 0);
  if (!blocks.length) return;

  const now = new Date(s.takenAt).getTime() / 1000;
  const firstDraw = seenBlocks.size === 0;
  const added = blocks.filter((b) => !seenBlocks.has(b.height)).length;
  const template = $("block-template");
  const items = blocks.map((b, i) => {
    const li = template.content.firstElementChild.cloneNode(true);
    li.classList.add(algoClass(b.algo));
    li.style.setProperty("--n", String(i)); // its place in the chain: the pulse runs newest to oldest
    if (!firstDraw && !seenBlocks.has(b.height) && !reduceMotion.matches) li.classList.add("new");
    const age = isNum(b.time) ? Math.max(0, now - b.time) : null;
    const open = li.querySelector(".b-open");
    open.dataset.hash = b.hash;
    open.title = `Block ${fmtInt(b.height)} · ${algoName(b.algo)} · ${fmtInt(b.txs)} tx${age !== null ? ` · ${fmtAge(age)}` : ""}`;
    open.setAttribute("aria-label", open.title);
    li.querySelector(".b-height").textContent = fmtInt(b.height);
    li.querySelector(".b-algo").textContent = algoName(b.algo);
    li.querySelector(".b-meta").textContent =
      `${isNum(b.txs) ? `${fmtInt(b.txs)} tx` : "– tx"}${age !== null ? ` · ${fmtDuration(age)}` : ""}`;
    return li;
  });

  // Someone looking at older blocks keeps their place when a new one arrives at the front;
  // at the start, the new block slides in where they're looking.
  const strip = $("block-strip");
  const atStart = strip.scrollLeft < 8;
  const before = strip.scrollLeft;
  const hadFocus = strip.contains(document.activeElement);
  const at = strip.querySelector('.b-open[tabindex="0"]')?.dataset.hash; // where the keyboard is on the chain
  strip.replaceChildren(...items);
  watchBlocks(items);
  drawnBlocks = blocks;
  const buttons = [...strip.querySelectorAll(".b-open")];
  const resume = buttons.find((b) => b.dataset.hash === at) || buttons[0];
  resume.tabIndex = 0;
  if (hadFocus) resume.focus({ preventScroll: true });
  markOpenBlock(blockBox.openHash());
  blockBox.update(blocks, now);
  if (firstDraw) openLinkedBlock();
  if (!firstDraw && !atStart && added > 0 && items[0]) {
    strip.scrollLeft = before + added * (items[0].getBoundingClientRect().width + blockGap(strip));
  }
  seenBlocks.clear();
  blocks.forEach((b) => seenBlocks.add(b.height));
  updateCarousel();

  const times = blocks.map((b) => b.time).filter(isNum);
  $("recent-note").textContent = times.length > 1
    ? `newest first · one every ${fmtDuration((Math.max(...times) - Math.min(...times)) / (times.length - 1))} on average`
    : "newest first";
}

function renderAlgorithms(algos, blocks, chain) {
  const grid = $("algos");
  const group = grid.closest(".bay");
  group.classList.toggle("hidden", !algos || algos.length === 0);
  document.querySelector('.lights [data-bay="bay-mining"]').parentElement.classList.toggle("hidden", !algos || algos.length === 0);
  if (!algos || !algos.length) return;

  const counts = {};
  blocks.forEach((b) => { counts[b.algo] = (counts[b.algo] || 0) + 1; });
  const tipAlgo = chain && chain.tipAlgo;

  algos.forEach((a) => {
    let card = grid.querySelector(`[data-algo="${CSS.escape(a.name)}"]`);
    if (!card) {
      card = document.createElement("div");
      card.className = `figure algo ${algoClass(a.name)}`;
      card.dataset.algo = a.name;
      // A fan per algorithm; the ring around it is its share of the recent blocks.
      const fan = document.createElement("div");
      fan.className = "fan";
      fan.setAttribute("aria-hidden", "true");
      fan.append(document.createElement("i"));
      const label = document.createElement("div");
      label.className = "label";
      label.textContent = algoName(a.name);
      const value = document.createElement("div");
      value.className = "value";
      const note = document.createElement("div");
      note.className = "note";
      const share = document.createElement("div");
      share.className = "share";
      card.append(fan, label, value, note, share);
      grid.append(card);
    }
    const [, , value, note, share] = card.children;
    countTo(value, a.hashesPerSecond, (v) => (isNum(v) ? fmtHashrate(v) : "–"));
    note.textContent = isNum(a.difficulty)
      ? `difficulty ${a.difficulty.toLocaleString("en-US", { notation: "compact", maximumFractionDigits: 2 })}`
      : "";
    const n = counts[a.name] || 0;
    share.textContent = blocks.length ? `${n} of the last ${blocks.length} blocks` : "";
    card.style.setProperty("--share", String(blocks.length ? n / blocks.length : 0));
    card.classList.toggle("tone-ok", isNum(a.hashesPerSecond));

    const wasTip = card.classList.contains("tip");
    card.classList.toggle("tip", a.name === tipAlgo);
    if (a.name === tipAlgo && !wasTip) bump(value);
  });
}

const INDEX_CELLS = 10;

function renderDigiDollar(dd, blocks) {
  const figures = $("dd-figures");
  const more = $("dd-more");
  if (!dd.enabled) {
    setBadge($("dd-state"), "Off on this node", "neutral");
    figures.classList.add("hidden");
    more.classList.add("hidden");
    return;
  }
  figures.classList.remove("hidden");
  more.classList.toggle("hidden", !dd.system && !dd.protection && !dd.oracles);
  renderDdSystem(dd.system, dd.oraclePriceUsd && dd.oraclePriceUsd.available ? dd.oraclePriceUsd.value : null);
  renderDdProtection(dd.protection);
  renderDdOracles(dd.oracles, dd.oraclePriceUsd && dd.oraclePriceUsd.available ? dd.oraclePriceUsd.value : null, blocks);

  // Healthy = active, index caught up, oracle price not stale (data-model.md).
  const healthy = dd.deploymentActive === true && dd.indexBehind === 0 && dd.oracleStale === false;
  setBadge($("dd-state"), healthy ? "Healthy" : "Needs attention", healthy ? "ok" : "warn");

  const hasPrice = setFigure("dd-price", dd.oraclePriceUsd, (v) => `$${Number(v).toLocaleString("en-US", { maximumFractionDigits: 6 })}`);
  const perDollar = hasPrice && dd.oraclePriceUsd.value > 0 ? 1 / dd.oraclePriceUsd.value : null;
  $("dd-per-dollar").classList.toggle("hidden", perDollar === null);
  if (perDollar !== null) {
    $("dd-dgb-per-dollar").textContent = `${perDollar.toLocaleString("en-US", { maximumFractionDigits: perDollar < 100 ? 2 : 0 })} DGB`;
  }
  const age = $("dd-age");
  if (typeof dd.oracleAgeSeconds === "number") {
    age.textContent = `updated ${fmtAge(dd.oracleAgeSeconds)}${dd.oracleStale ? " · stale" : ""}`;
    age.className = dd.oracleStale ? "note warn" : "note";
  } else {
    age.textContent = "";
  }
  tone("f-dd-price", !hasPrice ? null : dd.oracleStale ? "warn" : "ok");

  $("dd-index").textContent =
    typeof dd.indexBehind === "number" ? (dd.indexBehind === 0 ? "Caught up" : `${fmtInt(dd.indexBehind)} behind`) : "–";
  tone("f-dd-index", typeof dd.indexBehind !== "number" ? null : dd.indexBehind === 0 ? "ok" : "warn");

  // The newest blocks, oldest first: lit once the index has read them.
  const behind = dd.indexBehind;
  $("dd-index-note").textContent = isNum(behind) && isNum(blocks)
    ? `outputs read up to block ${fmtInt(Math.max(0, blocks - behind))}`
    : "DigiDollar outputs";
  $("dd-index-cells").replaceChildren(...Array.from({ length: INDEX_CELLS }, (_, i) => {
    const c = document.createElement("i");
    if (isNum(behind)) c.className = i < INDEX_CELLS - behind ? "read" : "waiting";
    return c;
  }));

  $("dd-switch").dataset.on = String(dd.deploymentActive === true);
  $("dd-deployment").textContent =
    dd.deploymentActive === true ? "Active" : dd.deploymentActive === false ? "Not active" : "–";
  tone("f-dd-deployment", dd.deploymentActive === true ? "ok" : dd.deploymentActive === false ? "warn" : null);
}

const isNum = (v) => typeof v === "number" && isFinite(v);

function fmtCompact(n) {
  return n.toLocaleString("en-US", { notation: "compact", maximumFractionDigits: 1 });
}

function fmtUsd(n, digits) {
  return `$${n.toLocaleString("en-US", { minimumFractionDigits: digits, maximumFractionDigits: digits })}`;
}

/** "no_data" → "No data". Node words shown as they are, made readable. */
function words(s) {
  if (typeof s !== "string" || !s) return "–";
  const t = s.replace(/_/g, " ");
  return t.charAt(0).toUpperCase() + t.slice(1);
}

/** A figure whose value may be missing: shows "–" and no colour then. */
function setValue(id, text) {
  const el = $(id);
  el.textContent = text ?? "–";
  el.classList.remove("unavailable");
  return text != null;
}

function renderDdSystem(sys, price) {
  $("dd-system").classList.toggle("hidden", !sys);
  if (!sys) return;

  const h = sys.healthPercent;
  setValue("dd-health", isNum(h) ? `${fmtInt(h)}%` : null);
  $("dd-health-note").textContent = sys.healthStatus ? `${words(sys.healthStatus)} · 100% means fully backed` : "100% means fully backed";
  // 150% is where the node starts asking for extra collateral, below 100% DigiDollar isn't fully backed.
  tone("f-dd-health", !isNum(h) ? null : h >= 150 ? "ok" : h >= 100 ? "warn" : "bad");

  drawLcd("dd-health-lcd", isNum(h) ? `${fmtInt(h)}%` : "---%");

  // The gauge runs to 300%, or further when the backing does.
  const gauge = $("dd-gauge");
  gauge.classList.toggle("hidden", !isNum(h));
  if (isNum(h)) {
    const top = Math.max(300, Math.ceil(h / 100) * 100);
    gauge.style.setProperty("--at", String(Math.max(0, h) / top));
    gauge.style.setProperty("--full", String(100 / top));
    gauge.style.setProperty("--extra", String(150 / top));
  }

  const supply = $("dd-supply");
  if (setValue("dd-supply", isNum(sys.supplyCents) ? fmtUsd(sys.supplyCents / 100, sys.supplyCents >= 100000 ? 0 : 2) : null)) {
    supply.title = `${fmtUsd(sys.supplyCents / 100, 2)} DigiDollar`;
  }

  const col = $("dd-collateral");
  if (setValue("dd-collateral", isNum(sys.collateralDgb) ? `${fmtCompact(sys.collateralDgb)} DGB` : null)) {
    col.title = `${sys.collateralDgb.toLocaleString("en-US", { maximumFractionDigits: 2 })} DGB`;
  }
  $("dd-collateral-note").textContent = isNum(sys.collateralDgb) && isNum(price)
    ? `worth about ${fmtUsd(sys.collateralDgb * price, 0)} at the oracle price`
    : "as collateral";
  // What was issued and what's locked behind it, in dollars on one scale; no bars without a price.
  const issued = isNum(sys.supplyCents) ? sys.supplyCents / 100 : null;
  const locked = isNum(sys.collateralDgb) && isNum(price) ? sys.collateralDgb * price : null;
  const most = Math.max(issued || 0, locked || 0);
  for (const [id, usd] of [["dd-supply-bar", issued], ["dd-collateral-bar", locked]]) {
    $(id).classList.toggle("hidden", issued === null || locked === null || most <= 0);
    $(id).style.setProperty("--w", String(most > 0 ? (usd || 0) / most : 0));
  }
  setValue("dd-positions", isNum(sys.positions) ? fmtInt(sys.positions) : null);
}

function setFact(id, text, cls) {
  const el = $(id);
  el.textContent = text;
  el.className = cls ? `is-${cls}` : "";
}

function renderDdProtection(p) {
  $("dd-protection").classList.toggle("hidden", !p);
  if (!p) return;

  const overall = p.overall;
  setBadge($("dd-protection-state"), words(overall), overall === "secure" ? "ok" : overall ? "warn" : "neutral");

  if (overall && overall !== "secure") openFold("dd-protection"); // something is off: show which

  if (p.mintingRestricted === true) {
    setFact("dd-minting", p.restrictedReason ? `Restricted · ${words(p.restrictedReason)}` : "Restricted", "warn");
  } else {
    setFact("dd-minting", p.mintingRestricted === false ? "Open" : "–", p.mintingRestricted === false ? "ok" : null);
  }

  $("dd-minting-switch").dataset.on = String(p.mintingRestricted === false);

  const bar = $("dd-volatility-bar");
  if (isNum(p.volatilityPercent)) {
    const limit = isNum(p.volatilityLimitPercent) && p.volatilityLimitPercent > 0 ? p.volatilityLimitPercent : null;
    const over = limit !== null && p.volatilityPercent >= limit;
    setFact("dd-volatility", limit !== null ? `${p.volatilityPercent}% of ${limit}% limit` : `${p.volatilityPercent}%`, over ? "warn" : limit !== null ? "ok" : null);
    bar.classList.toggle("hidden", limit === null);
    bar.classList.toggle("over", over);
    bar.value = limit !== null ? Math.min(1, p.volatilityPercent / limit) : 0;
  } else {
    setFact("dd-volatility", "–");
    bar.classList.add("hidden");
  }

  if (isNum(p.dcaMultiplier)) {
    const extra = p.dcaMultiplier > 1;
    setFact("dd-dca", `${p.dcaMultiplier}×${p.dcaTier ? ` · ${words(p.dcaTier)}` : ""}`, extra ? "warn" : "ok");
  } else {
    setFact("dd-dca", "–");
  }

  // The steps Core can raise the collateral by: lit up to the one it asks for now.
  [1, 1.25, 1.5, 2].forEach((step, i) => {
    const el = $("dd-dca-steps").children[i];
    el.className = isNum(p.dcaMultiplier) && p.dcaMultiplier >= step ? (p.dcaMultiplier > 1 ? "lit raised" : "lit") : "";
  });

  $("dd-err-button").classList.toggle("lit", p.errActive === true);
  setFact("dd-err", p.errActive === true ? "Active" : p.errActive === false ? "Off" : "–", p.errActive === true ? "bad" : p.errActive === false ? "ok" : null);
}

/** reporting = has sent a price; online = fresh heartbeat but no price; offline = neither. */
function oracleKind(o) {
  if (o.status === "reporting") return "reporting";
  return o.heartbeat === "fresh" ? "online" : "offline";
}

const KIND_TEXT = { reporting: "Reporting", online: "Online, no price", offline: "Offline" };

function cell(text, cls) {
  const td = document.createElement("td");
  td.textContent = text;
  if (cls) td.className = cls;
  return td;
}

const fmtPrice = (v) => `$${v.toLocaleString("en-US", { maximumFractionDigits: 6 })}`;

let oracleList = [];
let pickedOracle = null; // id of the oracle someone clicked or moved to; pointing at another only previews it

function oracleFacts(x) {
  return [
    KIND_TEXT[oracleKind(x)],
    isNum(x.priceUsd) ? `sent ${fmtPrice(x.priceUsd)}${isNum(x.updatedAgeSeconds) ? ` ${fmtAge(x.updatedAgeSeconds)}` : ""}` : null,
    isNum(x.heartbeatAgeSeconds) ? `last heard ${fmtAge(x.heartbeatAgeSeconds)}` : null,
    x.version || null,
  ].filter(Boolean).join(" · ");
}

/** Puts one oracle in the big machine. With none picked it shows the first that reports, so it's never empty. */
function showOracle(id) {
  const x = oracleList.find((y) => y.id === id) || oracleList.find((y) => oracleKind(y) === "reporting") || oracleList[0];
  $("dd-oracle-box").classList.toggle("hidden", !x);
  if (!x) return;
  const kind = oracleKind(x);
  const off = offAgreed(x);
  $("dd-oracle-box").dataset.kind = kind;
  $("dd-plot").querySelectorAll("i").forEach((ball) => ball.classList.toggle("shown", Number(ball.dataset.id) === x.id));
  $("dd-oracle-price").textContent = isNum(x.priceUsd) ? fmtPrice(x.priceUsd) : kind === "offline" ? "Offline" : "No price";
  $("dd-oracle-off").textContent = off === null ? "" : fmtOff(off) === "same" ? "same as agreed" : `${fmtOff(off)} off agreed`;
  $("dd-oracle-name").textContent = `#${x.id} ${x.name}`;
  $("dd-oracle-tag").textContent = KIND_TEXT[kind];
  $("dd-oracle-tag").className = `tag ${kind}`;
  $("dd-oracle-sent").textContent = isNum(x.updatedAgeSeconds) ? fmtAge(x.updatedAgeSeconds) : "–";
  $("dd-oracle-heard").textContent = isNum(x.heartbeatAgeSeconds) ? fmtAge(x.heartbeatAgeSeconds) : "–";
  $("dd-oracle-version").textContent = x.version || "–";
}

function pickOracle(id) {
  pickedOracle = id;
  const chips = [...$("dd-oracle-chips").children];
  const known = chips.some((c) => Number(c.dataset.id) === id);
  chips.forEach((c, i) => {
    const on = Number(c.dataset.id) === id;
    c.setAttribute("aria-pressed", String(on));
    c.tabIndex = on || (!known && i === 0) ? 0 : -1; // one stop for Tab; the arrow keys move within
  });
  showOracle(id);
  $("dd-oracle-rows").querySelectorAll("tr").forEach((tr) => tr.classList.toggle("picked", Number(tr.dataset.id) === id));
}

/** A small machine per oracle, on a shelf. They stay in place between readings, so focus and the pointer aren't lost. */
function drawOracles(oracles) {
  oracleList = oracles;
  const box = $("dd-oracle-chips");
  const old = new Map([...box.children].map((c) => [Number(c.dataset.id), c]));
  oracles.forEach((x, i) => {
    let chip = old.get(x.id);
    old.delete(x.id);
    if (!chip) {
      chip = document.createElement("button");
      chip.type = "button";
      chip.dataset.id = String(x.id);
      const number = document.createElement("b");
      number.textContent = String(x.id);
      chip.append(number, document.createElement("i")); // its number and its lamp
    }
    chip.className = `chip ${oracleKind(x)}`;
    chip.setAttribute("aria-label", `#${x.id} ${x.name}: ${oracleFacts(x)}`);
    if (box.children[i] !== chip) box.insertBefore(chip, box.children[i] || null);
  });
  old.forEach((chip) => chip.remove());
  pickOracle(pickedOracle);
}

(function wireOracles() {
  const box = $("dd-oracle-chips");
  const idOf = (ev) => { const c = ev.target.closest(".chip"); return c ? Number(c.dataset.id) : null; };
  box.addEventListener("click", (ev) => { const id = idOf(ev); if (id !== null) pickOracle(id); });
  box.addEventListener("pointerover", (ev) => { const id = idOf(ev); if (id !== null) showOracle(id); });
  box.addEventListener("pointerleave", () => showOracle(pickedOracle));
  // A ball is the same oracle as its machine: point at one to see it, click to keep it.
  const plot = $("dd-plot");
  const ballId = (ev) => { const ball = ev.target.closest("i"); return ball ? Number(ball.dataset.id) : null; };
  plot.addEventListener("click", (ev) => { const id = ballId(ev); if (id !== null) { pickOracle(id); openFold("dd-oracles"); } });
  plot.addEventListener("pointerover", (ev) => { const id = ballId(ev); if (id !== null) showOracle(id); });
  plot.addEventListener("pointerleave", () => showOracle(pickedOracle));
  box.addEventListener("keydown", (ev) => {
    const chips = [...box.children];
    const at = chips.indexOf(ev.target);
    if (at < 0) return;
    const perRow = chips.filter((c) => c.offsetTop === chips[0].offsetTop).length;
    const to = { ArrowRight: at + 1, ArrowLeft: at - 1, ArrowDown: at + perRow, ArrowUp: at - perRow, Home: 0, End: chips.length - 1 }[ev.key];
    if (to === undefined) return;
    ev.preventDefault();
    if (!chips[to]) return;
    pickOracle(Number(chips[to].dataset.id));
    chips[to].focus();
  });
})();

// ---- the full list

let agreedPrice = null;
let oracleFilter = "all";
let oracleSort = { key: "id", down: false };

/** How far an oracle's price is from the agreed one, in percent. */
const offAgreed = (x) => (isNum(x.priceUsd) && isNum(agreedPrice) && agreedPrice > 0 ? (x.priceUsd / agreedPrice - 1) * 100 : null);
const fmtOff = (v) => (Math.abs(v) < 0.005 ? "same" : `${v > 0 ? "+" : "−"}${Math.abs(v).toFixed(2)}%`);

const SORTS = {
  id: (x) => x.id,
  name: (x) => String(x.name || "").toLowerCase(),
  state: (x) => ["reporting", "online", "offline"].indexOf(oracleKind(x)),
  price: (x) => x.priceUsd,
  off: offAgreed,
  sent: (x) => x.updatedAgeSeconds,
  heard: (x) => x.heartbeatAgeSeconds,
  version: (x) => x.version,
};

/** Oracles without the value being sorted on stay at the end either way; equal ones keep their number's order. */
function compareOracles(a, b) {
  const [x, y] = [SORTS[oracleSort.key](a), SORTS[oracleSort.key](b)];
  if (x == null || y == null) return x == null && y == null ? a.id - b.id : x == null ? 1 : -1;
  const order = typeof x === "string" ? x.localeCompare(y, "en", { numeric: true }) : x - y;
  return (oracleSort.down ? -order : order) || a.id - b.id;
}

function oracleRow(x, widest) {
  const kind = oracleKind(x);
  const off = offAgreed(x);
  const tr = document.createElement("tr");
  tr.dataset.id = String(x.id);
  tr.dataset.kind = kind;
  const state = cell("");
  const tag = document.createElement("span");
  tag.className = `tag ${kind}`;
  tag.textContent = KIND_TEXT[kind];
  state.append(tag);
  const add = (td, column, label) => {
    td.classList.add(`c-${column}`);
    if (label) td.dataset.label = label; // shown beside the value on a phone, where the headings are gone
    tr.append(td);
  };
  add(cell(String(x.id), "num muted"), "id");
  add(cell(x.name), "name");
  add(state, "state");
  add(cell(isNum(x.priceUsd) ? fmtPrice(x.priceUsd) : "–", "num"), "price", "Price");
  const offCell = cell(off === null ? "–" : fmtOff(off), "num");
  if (off !== null) {
    // A needle around the middle (the agreed price); the widest difference in the list reaches the end.
    const dial = document.createElement("i");
    dial.className = "dial";
    dial.style.setProperty("--off", String(off / widest));
    offCell.append(dial);
  }
  add(offCell, "off", "Off agreed price");
  add(cell(isNum(x.updatedAgeSeconds) ? fmtAge(x.updatedAgeSeconds) : "–", "num"), "sent", "Price sent");
  add(cell(isNum(x.heartbeatAgeSeconds) ? fmtAge(x.heartbeatAgeSeconds) : "–", x.heartbeat === "fresh" ? "num" : "num is-warn"), "heard", "Last heard");
  add(cell(x.version || "–"), "version", "Version");
  tr.classList.toggle("no-price", !isNum(x.priceUsd));
  tr.classList.toggle("picked", x.id === pickedOracle);
  return tr;
}

function drawOracleList() {
  const counts = { all: oracleList.length, reporting: 0, online: 0, offline: 0 };
  oracleList.forEach((x) => { counts[oracleKind(x)]++; });
  $("dd-oracle-filter").querySelectorAll("button").forEach((b) => {
    const label = { all: "All", reporting: "Reporting", online: "No price", offline: "Offline" }[b.dataset.kind];
    b.textContent = `${label} ${counts[b.dataset.kind]}`;
    b.setAttribute("aria-pressed", String(b.dataset.kind === oracleFilter));
  });
  $("dd-oracle-list").querySelectorAll("th").forEach((th) => {
    if (th.firstElementChild.dataset.sort === oracleSort.key) th.setAttribute("aria-sort", oracleSort.down ? "descending" : "ascending");
    else th.removeAttribute("aria-sort");
  });
  const shownOracles = oracleList.filter((x) => oracleFilter === "all" || oracleKind(x) === oracleFilter).sort(compareOracles);
  const widest = Math.max(0.5, ...oracleList.map(offAgreed).filter(isNum).map(Math.abs)); // at least 0.5%, so tiny differences look tiny
  $("dd-oracle-rows").replaceChildren(...shownOracles.map((x) => oracleRow(x, widest)));
  $("dd-oracle-none").hidden = shownOracles.length > 0;
}

$("dd-oracle-filter").addEventListener("click", (ev) => {
  const b = ev.target.closest("button");
  if (!b) return;
  oracleFilter = b.dataset.kind;
  drawOracleList();
});
// A click on a machine in the rack puts it in the big one above (the shelf does the same for the keyboard).
$("dd-oracle-rows").addEventListener("click", (ev) => {
  const tr = ev.target.closest("tr");
  if (tr) pickOracle(Number(tr.dataset.id));
});
$("dd-oracle-list").querySelector("thead").addEventListener("click", (ev) => {
  const b = ev.target.closest("button");
  if (!b) return;
  oracleSort = { key: b.dataset.sort, down: oracleSort.key === b.dataset.sort && !oracleSort.down };
  drawOracleList();
});

const PLOT_COLUMNS = 9; // odd, so the agreed price has a column of its own
const LEAST_SPAN = 0.25; // percent either side of the agreed price, so tiny differences look tiny

function fillCells(box, count, classOf) {
  while (box.children.length > count) box.lastChild.remove();
  while (box.children.length < count) box.append(document.createElement("i"));
  [...box.children].forEach((cell, i) => { cell.className = classOf(i); });
}

/** A cell per oracle: those that sent a price first, then the ones only online, then the ones offline. */
function drawRoll(o, oracles, short) {
  const n = { reporting: 0, online: 0, offline: 0 };
  if (oracles.length) oracles.forEach((x) => { n[oracleKind(x)]++; });
  else { n.reporting = o.reporting; n.online = Math.max(0, o.online - o.reporting); }
  n.offline = Math.max(0, o.total - n.reporting - n.online);
  for (const kind of Object.keys(n)) $(`dd-n-${kind}`).textContent = fmtInt(n[kind]);
  const roll = $("dd-quorum");
  fillCells(roll, o.total, (i) => `${i < n.reporting ? "reporting" : i < n.reporting + n.online ? "online" : "offline"}${i + 1 === o.required ? " need" : ""}`);
  roll.classList.toggle("short", short);
  $("dd-reporting-lcd").classList.toggle("short", short);
}

/** Each price sent as a ball, stacked by how far it is from the agreed price (or from the middle one without it). */
function drawPrices(oracles) {
  const sent = oracles.filter((x) => oracleKind(x) === "reporting" && isNum(x.priceUsd)).sort((a, b) => a.priceUsd - b.priceUsd);
  $("dd-prices").classList.toggle("hidden", !sent.length);
  if (!sent.length) return;
  const low = sent[0].priceUsd, high = sent[sent.length - 1].priceUsd;
  $("dd-spread").textContent = low === high ? fmtPrice(low) : `${fmtPrice(low)} to ${fmtPrice(high)}`;

  const agreed = isNum(agreedPrice) && agreedPrice > 0;
  const center = agreed ? agreedPrice : sent[Math.floor(sent.length / 2)].priceUsd;
  const off = (x) => (x.priceUsd / center - 1) * 100;
  const span = Math.max(LEAST_SPAN, ...sent.map((x) => Math.abs(off(x))));
  const half = (PLOT_COLUMNS - 1) / 2;
  const columns = Array.from({ length: PLOT_COLUMNS }, () => document.createElement("div"));
  columns[half].className = "mid";
  for (const x of sent) {
    const ball = document.createElement("i");
    ball.dataset.id = String(x.id);
    ball.title = `#${x.id} ${x.name}: ${fmtPrice(x.priceUsd)}`;
    columns[half + Math.round((off(x) / span) * half)].append(ball);
  }
  $("dd-plot").replaceChildren(...columns);
  const edge = `${span.toFixed(2)}%`;
  $("dd-axis-low").textContent = `−${edge}`;
  $("dd-axis-mid").textContent = `${fmtPrice(center)} ${agreed ? "agreed" : "middle"}`;
  $("dd-axis-high").textContent = `+${edge}`;
}

/** How long the price in the last block that carried one still counts: Core allows it `validityBlocks` more blocks. */
function drawLife(o, blocks) {
  const known = isNum(o.priceHeight) && o.priceHeight > 0;
  $("dd-price-height").textContent = known ? fmtInt(o.priceHeight) : "–";
  const counted = known && isNum(o.validityBlocks) && o.validityBlocks > 0 && isNum(blocks);
  $("dd-life").classList.toggle("hidden", !counted);
  $("dd-life-note").textContent = "";
  if (!counted) return;
  const age = Math.max(0, blocks - o.priceHeight);
  const left = Math.max(0, o.validityBlocks - age);
  fillCells($("dd-life"), Math.min(60, o.validityBlocks), (i) => (i < left ? "lit" : ""));
  $("dd-life").dataset.level = left === 0 ? "bad" : left <= o.validityBlocks / 4 ? "warn" : "ok";
  const when = age === 0 ? "In the newest block" : `${fmtInt(age)} block${age === 1 ? "" : "s"} ago`;
  $("dd-life-note").textContent = age > o.validityBlocks ? `${when}, past the ${o.validityBlocks} it counts for` : `${when} · counts for ${fmtInt(left)} more`;
}

function renderDdOracles(o, price, blocks) {
  agreedPrice = price;
  const panel = $("dd-oracles");
  const list = $("dd-oracle-list");
  panel.classList.toggle("hidden", !o);
  list.classList.toggle("hidden", !o || !o.list || o.list.length === 0);
  if (!o) return;

  const enough = isNum(o.required) ? o.reporting >= o.required : null;
  setBadge($("dd-oracles-state"),
    enough === null ? `${o.reporting} reporting` : enough ? "Enough to agree" : "Too few reporting",
    enough === null ? "neutral" : enough ? "ok" : "bad");

  const oracles = Array.isArray(o.list) ? o.list : [];
  $("dd-reporting").textContent = fmtInt(o.reporting);
  drawLcd("dd-reporting-lcd", String(o.reporting));
  $("dd-reporting-of").textContent = `of ${fmtInt(o.total)} reporting a price`;
  drawRoll(o, oracles, enough === false);
  $("dd-required").textContent = !isNum(o.required) ? ""
    : enough ? `${fmtInt(o.required)} needed to agree on a price`
    : `${fmtInt(o.required)} needed to agree on a price, ${fmtInt(o.required - o.reporting)} more to go`;
  drawPrices(oracles);
  drawLife(o, blocks);
  drawOracles(oracles);

  $("dd-oracle-summary").textContent = `All ${oracles.length} oracles`;
  drawOracleList();
}

// Keeps the last values on screen, greyed out with their time, and says which part is down (FR-004, research R6a).
function showUnreachable(cause) {
  document.body.classList.remove("loading");
  $("sync-panel").classList.add("hidden");
  setBadge($("state"), "Unreachable", "bad");
  document.title = `Unreachable · ${BASE_TITLE}`;
  const since = last ? ` The figures below are from ${fmtTime(last.takenAt)}.` : "";
  if (cause === "node") {
    setHero("bad", "The node isn't answering", "The Node API is up, but the DigiByte node behind it doesn't respond.");
  } else {
    setHero("bad", "The Node API isn't reachable", "The home node may be offline or restarting. This page keeps trying.");
  }
  // The hero already says what's down; the notice only matters when older figures are still on screen.
  const c = $("cause");
  c.textContent =
    cause === "node"
      ? `The DigiByte node is not answering. The Node API is up.${since}`
      : `The Node API is not reachable (the home node may be offline).${since}`;
  c.classList.toggle("hidden", !last);
  $("node").classList.add("stale");
  lightBays(true);
  sound("bad");
}

let heard = null; // the state and newest block last seen, so only a change makes a sound

/** Sounds a change of state, or else a bell for each new block while the node is healthy. */
function sound(state, s) {
  const blocks = (s && s.details && s.details.recentBlocks) || [];
  const newest = s && isNum(s.blocks) ? s.blocks : heard && heard.newest;
  if (heard && state !== heard.state) play(state);
  else if (heard && state === "ok" && isNum(heard.newest) && newest > heard.newest) {
    const added = blocks.filter((b) => b.height > heard.newest).map((b) => b.algo).reverse();
    play("blocks", added.length ? added : [null]);
  }
  heard = { state, newest };
}

function clearUnreachable() {
  $("cause").classList.add("hidden");
  $("node").classList.remove("stale");
}

// ---------------------------------------------------------------- polling

async function poll() {
  if (inFlight) return;
  inFlight = true;
  $("checking").classList.remove("hidden");
  $("refresh").disabled = true;
  try {
    let res;
    try {
      res = await fetch("/api/status", { cache: "no-store", headers: { Accept: "application/json" } });
    } catch {
      showUnreachable("api");
      return;
    }

    let body = null;
    if ((res.headers.get("content-type") || "").includes("application/json")) {
      try { body = await res.json(); } catch { body = null; }
    }

    if (res.ok && body) {
      const grew = last && body.blocks !== last.blocks;
      last = body;
      clearUnreachable();
      render(body);
      if (grew) txBox.refresh();
      loadTrends();
      sound((STATES[body.state] || {}).cls === "ok" ? "ok" : "warn", body);
    } else if (res.status === 503 && body && body.state === "unreachable") {
      // NodeApi answered: it's the node behind it that isn't.
      if (!last) render(body);
      showUnreachable("node");
    } else {
      // 502/504 from the proxy, or anything that isn't NodeApi's own answer.
      showUnreachable("api");
    }
  } finally {
    inFlight = false;
    $("checking").classList.add("hidden");
    $("refresh").disabled = false;
  }
}

function schedule() {
  clearTimeout(timer);
  if (!paused && !document.hidden) {
    timer = setTimeout(async () => { await poll(); schedule(); }, POLL_MS);
  }
  restartCountdown();
}

let trendsAt = 0;

/** The last day's lines. The server adds a reading every 5 minutes, so that's as often as this asks. */
async function loadTrends() {
  if (Date.now() - trendsAt < 300000) return;
  trendsAt = Date.now();
  try {
    const res = await fetch("/api/status/history", { cache: "no-store" });
    if (!res.ok) return;
    const { points, everySeconds } = await res.json();
    drawTrend($("trend-mempool"), "Waiting transactions", points, "mempool", fmtInt, everySeconds);
    drawTrend($("trend-peers"), "Peers", points, "peers", fmtInt, everySeconds);
    drawTrend($("trend-price"), "DGB price", points, "priceUsd", fmtPrice, everySeconds);
  } catch { trendsAt = 0; /* the page is whole without them; the next reading tries again */ }
}

async function refreshNow() {
  await poll();
  schedule();
}

function togglePause() {
  paused = !paused;
  const btn = $("pause");
  $("pause-label").textContent = paused ? "Resume" : "Pause";
  btn.setAttribute("aria-pressed", String(paused));
  $("node").classList.toggle("paused", paused); // the fans stop too
  if (paused) {
    clearTimeout(timer);
    restartCountdown();
  } else refreshNow();
}

$("pause").addEventListener("click", togglePause);
$("sound").addEventListener("click", () => switchSound($("sound")));
$("node").addEventListener("click", (ev) => {
  const key = ev.target.closest("button, .lights a, summary");
  if (key && key.id !== "sound") play("key");
});
$("refresh").addEventListener("click", refreshNow);

// Don't poll a tab nobody is looking at; catch up as soon as it's visible again.
document.addEventListener("visibilitychange", () => {
  if (document.hidden) { clearTimeout(timer); restartCountdown(); }
  else if (!paused) refreshNow();
});

document.addEventListener("keydown", (ev) => {
  if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.target.closest("input, textarea")) return;
  if (ev.key === "r" || ev.key === "R") { ev.preventDefault(); refreshNow(); }
  else if (ev.key === "p" || ev.key === "P") { ev.preventDefault(); togglePause(); }
  else if (ev.key === "s" || ev.key === "S") { ev.preventDefault(); switchSound($("sound")); }
});

drawLcd("blocks-lcd", "--,---,---");
drawLcd("checked-lcd", "--:--");
setInterval(() => { tickUpdated(); tickTip(); }, 1000);
refreshNow();

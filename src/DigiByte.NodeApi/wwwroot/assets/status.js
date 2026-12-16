// Status page (specs/038, User Story 1). Polls the shared reading at /api/status every 15 s.
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self'). Stores nothing.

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

/** Cards rise in one after another the first time real figures arrive. */
let entered = false;
function enterOnce() {
  if (entered) return;
  entered = true;
  document.querySelectorAll("#figures .card").forEach((card, i) => card.style.setProperty("--i", String(Math.min(i, 24))));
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
  $("hero").className = `card hero ${cls}`;
  $("state-title").textContent = title;
  $("summary").textContent = summary;
}

function tickUpdated() {
  const t = $("checked");
  if (!lastTakenAt) return;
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
      return `In sync at block ${fmtInt(s.blocks)} with ${fmtInt(s.peers)} peer${s.peers === 1 ? "" : "s"}.`;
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
  document.title = `${state.text} · ${BASE_TITLE}`;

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
  countTo($("blocks"), f.blocks, fmtInt);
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
  } else tone("f-lastblock", null);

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

  renderDisk(f);
  renderDetails(f.details, f);
  renderDigiDollar(f.digiDollar || { enabled: false });
  renderSync(s);
  $("build").textContent = s.build || "–";
  if (!down) enterOnce();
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

function renderChain(c) {
  c = c || {};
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
  strip.addEventListener("pointerdown", (e) => {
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
  window.addEventListener("pointerup", () => {
    if (!drag) return;
    if (drag.moved) strip.classList.remove("dragging"); // snapping resumes and settles on a block
    drag = null;
  });
})();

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
    li.title = `Block ${fmtInt(b.height)} · ${algoName(b.algo)} · ${fmtInt(b.txs)} tx${age !== null ? ` · ${fmtAge(age)}` : ""}`;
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
  strip.replaceChildren(...items);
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
  const group = grid.closest(".group");
  group.classList.toggle("hidden", !algos || algos.length === 0);
  if (!algos || !algos.length) return;

  const counts = {};
  blocks.forEach((b) => { counts[b.algo] = (counts[b.algo] || 0) + 1; });
  const tipAlgo = chain && chain.tipAlgo;

  algos.forEach((a) => {
    let card = grid.querySelector(`[data-algo="${CSS.escape(a.name)}"]`);
    if (!card) {
      card = document.createElement("div");
      card.className = `card figure algo ${algoClass(a.name)}`;
      card.dataset.algo = a.name;
      const label = document.createElement("div");
      label.className = "label";
      const dot = document.createElement("i");
      dot.className = "dot";
      label.append(dot, document.createTextNode(algoName(a.name)));
      const value = document.createElement("div");
      value.className = "value";
      const note = document.createElement("div");
      note.className = "note";
      const share = document.createElement("div");
      share.className = "share";
      card.append(label, value, note, share);
      grid.append(card);
    }
    const [, value, note, share] = card.children;
    countTo(value, a.hashesPerSecond, (v) => (isNum(v) ? fmtHashrate(v) : "–"));
    note.textContent = isNum(a.difficulty)
      ? `difficulty ${a.difficulty.toLocaleString("en-US", { notation: "compact", maximumFractionDigits: 2 })}`
      : "";
    const n = counts[a.name] || 0;
    share.textContent = blocks.length ? `${n} of the last ${blocks.length} blocks` : "";
    share.style.setProperty("--share", String(blocks.length ? n / blocks.length : 0));

    const wasTip = card.classList.contains("tip");
    card.classList.toggle("tip", a.name === tipAlgo);
    if (a.name === tipAlgo && !wasTip) bump(card);
  });
}

function renderDigiDollar(dd) {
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
  renderDdSystem(dd.system);
  renderDdProtection(dd.protection);
  renderDdOracles(dd.oracles);

  // Healthy = active, index caught up, oracle price not stale (data-model.md).
  const healthy = dd.deploymentActive === true && dd.indexBehind === 0 && dd.oracleStale === false;
  setBadge($("dd-state"), healthy ? "Healthy" : "Needs attention", healthy ? "ok" : "warn");

  const hasPrice = setFigure("dd-price", dd.oraclePriceUsd, (v) => `$${Number(v).toLocaleString("en-US", { maximumFractionDigits: 6 })}`);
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

function renderDdSystem(sys) {
  $("dd-system").classList.toggle("hidden", !sys);
  if (!sys) return;

  const h = sys.healthPercent;
  setValue("dd-health", isNum(h) ? `${fmtInt(h)}%` : null);
  $("dd-health-note").textContent = sys.healthStatus ? `${words(sys.healthStatus)} · 100% means fully backed` : "100% means fully backed";
  // 150% is where the node starts asking for extra collateral, below 100% DigiDollar isn't fully backed.
  tone("f-dd-health", !isNum(h) ? null : h >= 150 ? "ok" : h >= 100 ? "warn" : "bad");

  const supply = $("dd-supply");
  if (setValue("dd-supply", isNum(sys.supplyCents) ? fmtUsd(sys.supplyCents / 100, sys.supplyCents >= 100000 ? 0 : 2) : null)) {
    supply.title = `${fmtUsd(sys.supplyCents / 100, 2)} DigiDollar`;
  }

  const col = $("dd-collateral");
  if (setValue("dd-collateral", isNum(sys.collateralDgb) ? `${fmtCompact(sys.collateralDgb)} DGB` : null)) {
    col.title = `${sys.collateralDgb.toLocaleString("en-US", { maximumFractionDigits: 2 })} DGB`;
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

  if (p.mintingRestricted === true) {
    setFact("dd-minting", p.restrictedReason ? `Restricted · ${words(p.restrictedReason)}` : "Restricted", "warn");
  } else {
    setFact("dd-minting", p.mintingRestricted === false ? "Open" : "–", p.mintingRestricted === false ? "ok" : null);
  }

  const bar = $("dd-volatility-bar");
  if (isNum(p.volatilityPercent)) {
    const limit = isNum(p.volatilityLimitPercent) && p.volatilityLimitPercent > 0 ? p.volatilityLimitPercent : null;
    const over = limit !== null && p.volatilityPercent >= limit;
    setFact("dd-volatility", limit !== null ? `${p.volatilityPercent}% of ${limit}% limit` : `${p.volatilityPercent}%`, over ? "warn" : null);
    bar.classList.toggle("hidden", limit === null);
    bar.classList.toggle("over", over);
    bar.value = limit !== null ? Math.min(1, p.volatilityPercent / limit) : 0;
  } else {
    setFact("dd-volatility", "–");
    bar.classList.add("hidden");
  }

  if (isNum(p.dcaMultiplier)) {
    const extra = p.dcaMultiplier > 1;
    setFact("dd-dca", `${p.dcaMultiplier}×${p.dcaTier ? ` · ${words(p.dcaTier)}` : ""}`, extra ? "warn" : null);
  } else {
    setFact("dd-dca", "–");
  }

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

function renderDdOracles(o) {
  const panel = $("dd-oracles");
  const list = $("dd-oracle-list");
  panel.classList.toggle("hidden", !o);
  list.classList.toggle("hidden", !o || !o.list || o.list.length === 0);
  if (!o) return;

  const enough = isNum(o.required) ? o.reporting >= o.required : null;
  setBadge($("dd-oracles-state"),
    enough === null ? `${o.reporting} reporting` : enough ? "Enough to agree" : "Too few reporting",
    enough === null ? "neutral" : enough ? "ok" : "bad");

  setFact("dd-reporting", `${fmtInt(o.reporting)} of ${fmtInt(o.total)}`, enough === false ? "bad" : null);
  setFact("dd-online", `${fmtInt(o.online)} of ${fmtInt(o.total)}`);
  setFact("dd-required", isNum(o.required) ? fmtInt(o.required) : "–");
  setFact("dd-price-height", isNum(o.priceHeight)
    ? `${fmtInt(o.priceHeight)}${isNum(o.validityBlocks) ? ` · valid ${o.validityBlocks} blocks` : ""}`
    : "–");

  const oracles = Array.isArray(o.list) ? o.list : [];
  const strip = $("dd-oracle-strip");
  const counts = { reporting: 0, online: 0, offline: 0 };
  const dots = oracles.map((x) => {
    const kind = oracleKind(x);
    counts[kind]++;
    const dot = document.createElement("i");
    dot.className = `dot ${kind}`;
    dot.title = `#${x.id} ${x.name}: ${KIND_TEXT[kind]}`;
    return dot;
  });
  strip.replaceChildren(...dots);
  strip.setAttribute("aria-label",
    `${counts.reporting} reporting, ${counts.online} online without a price, ${counts.offline} offline`);

  $("dd-oracle-summary").textContent = `All ${oracles.length} oracles`;
  const rows = oracles.map((x) => {
    const kind = oracleKind(x);
    const tr = document.createElement("tr");
    tr.append(
      cell(String(x.id), "num muted"),
      cell(x.name),
      (() => {
        const td = document.createElement("td");
        const tag = document.createElement("span");
        tag.className = `tag ${kind}`;
        tag.textContent = KIND_TEXT[kind];
        td.append(tag);
        return td;
      })(),
      cell(isNum(x.priceUsd) ? `$${x.priceUsd.toLocaleString("en-US", { maximumFractionDigits: 6 })}` : "–", "num"),
      cell(isNum(x.updatedAgeSeconds) ? fmtAge(x.updatedAgeSeconds) : "–", "num"),
      cell(isNum(x.heartbeatAgeSeconds) ? fmtAge(x.heartbeatAgeSeconds) : "–", x.heartbeat === "fresh" ? "num" : "num is-warn"),
      cell(x.version || "–", "mono small"),
    );
    return tr;
  });
  $("dd-oracle-rows").replaceChildren(...rows);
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
  $("figures").classList.add("stale");
}

function clearUnreachable() {
  $("cause").classList.add("hidden");
  $("figures").classList.remove("stale");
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
      last = body;
      clearUnreachable();
      render(body);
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

async function refreshNow() {
  await poll();
  schedule();
}

function togglePause() {
  paused = !paused;
  const btn = $("pause");
  btn.textContent = paused ? "Resume" : "Pause";
  btn.setAttribute("aria-pressed", String(paused));
  if (paused) {
    clearTimeout(timer);
    restartCountdown();
  } else refreshNow();
}

$("pause").addEventListener("click", togglePause);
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
});

$("host").textContent = location.host;
setInterval(tickUpdated, 1000);
refreshNow();

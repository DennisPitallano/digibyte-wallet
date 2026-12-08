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
const samples = []; // { t, blocks } from this tab's readings, to estimate sync speed (memory only)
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

function summaryOf(s) {
  switch (s.state) {
    case "ok":
      return `In sync at block ${fmtInt(s.blocks)} with ${fmtInt(s.peers)} peer${s.peers === 1 ? "" : "s"}.`;
    case "syncing":
      return "It's working through the chain to reach the network. Wallet data from this node may be out of date until it's done.";
    case "starting":
      return "Loading the block index. This can take a few minutes after a restart.";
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

/** Blocks a minute over the last few minutes of readings, or null until there's enough to say. */
function syncRate(s) {
  const t = new Date(s.takenAt).getTime();
  if (typeof s.blocks !== "number" || isNaN(t)) return null;
  if (!samples.length || samples[samples.length - 1].t !== t) samples.push({ t, blocks: s.blocks });
  while (samples.length > 2 && t - samples[0].t > SAMPLE_WINDOW_MS) samples.shift();
  const first = samples[0];
  const minutes = (t - first.t) / 60000;
  if (minutes < 0.4 || s.blocks <= first.blocks) return null;
  return (s.blocks - first.blocks) / minutes;
}

function renderSync(s) {
  const panel = $("sync-panel");
  const syncing = s.state === "syncing" && typeof s.blocks === "number" && typeof s.headers === "number" && s.headers > 0;
  panel.classList.toggle("hidden", !syncing);
  if (!syncing) { samples.length = 0; return; }

  const progress = typeof s.syncProgress === "number" ? s.syncProgress : s.blocks / s.headers;
  const left = Math.max(0, s.headers - s.blocks);
  $("sync-pct").textContent = fmtPct(progress);
  $("hero-bar").value = progress;
  $("hero-bar").setAttribute("aria-valuetext", `${fmtPct(progress)}% synced`);
  $("sync-blocks").textContent = `block ${fmtInt(s.blocks)} of ${fmtInt(s.headers)} · ${fmtInt(left)} to go`;
  $("sync-target").textContent = `Block ${fmtInt(s.headers)}`;

  const rate = syncRate(s);
  if (rate === null) {
    $("sync-eta").textContent = "Measuring speed…";
    $("sync-rate").textContent = "keep this page open for a minute";
  } else {
    $("sync-eta").textContent = `about ${fmtDuration((left / rate) * 60)} left`;
    $("sync-rate").textContent = `${fmtInt(Math.round(rate))} blocks a minute, estimated`;
  }
  document.title = `${fmtPct(progress).replace(/\.\d+$/, "")}% syncing · ${BASE_TITLE}`;
}

function render(s) {
  document.body.classList.remove("loading");
  const state = STATES[s.state] || { text: s.state, title: s.state, cls: "neutral" };
  setBadge($("state"), state.text, state.cls);
  setHero(state.cls, state.title, summaryOf(s));
  document.title = `${state.text} · ${BASE_TITLE}`;

  const net = $("network");
  net.textContent = s.network === "testnet" ? "Testnet" : "Mainnet";
  net.classList.remove("hidden");

  lastTakenAt = new Date(s.takenAt);
  tickUpdated();

  const down = s.state === "unreachable";

  // Chain
  countTo($("blocks"), s.blocks, fmtInt);
  $("headers").textContent = typeof s.headers === "number" ? `best known header ${fmtInt(s.headers)}` : "";
  tone("f-blocks", down ? null : "ok");

  const lag = $("lag");
  const bar = $("sync-bar");
  if (typeof s.lag === "number") {
    lag.textContent = s.lag === 0 ? "Up to date" : `${fmtInt(s.lag)} behind`;
    tone("f-lag", s.lag === 0 ? "ok" : s.lag > 10 ? "warn" : "ok");
  } else {
    lag.textContent = "–";
    tone("f-lag", null);
  }
  if (typeof s.syncProgress === "number") {
    $("progress").textContent = `${(s.syncProgress * 100).toFixed(2)}% synced`;
    bar.value = s.syncProgress;
    bar.classList.remove("hidden");
  } else {
    $("progress").textContent = "";
    bar.classList.add("hidden");
  }

  if (setFigure("lastblock", s.lastBlockAgeSeconds, fmtDuration)) {
    const age = s.lastBlockAgeSeconds.value;
    // While catching up, the newest block it has is old by design: that's progress, not a fault.
    tone("f-lastblock", s.state === "syncing" ? "warn" : age > 1800 ? "bad" : age > 600 ? "warn" : "ok");
  } else tone("f-lastblock", null);

  // Network
  countTo($("peers"), s.peers, fmtInt);
  if (typeof s.peers === "number") {
    tone("f-peers", s.peers === 0 ? "bad" : s.peers < 4 ? "warn" : "ok");
    $("peers-note").textContent = s.peers === 0 ? "no connections" : s.peers < 4 ? "few connections" : "connected nodes";
  } else {
    tone("f-peers", null);
    $("peers-note").textContent = "connected nodes";
  }
  tone("f-mempool", setFigure("mempool", s.mempoolTxCount, fmtInt, true) ? "ok" : null);

  // Node
  $("txindex").textContent = down ? "–" : s.txindex ? "Ready" : "Building";
  tone("f-txindex", down ? null : s.txindex ? "ok" : "warn");
  $("version").textContent = s.nodeVersion || "–";
  const vnote = $("version-note");
  if (s.versionOk === false && s.recommendedVersion) {
    vnote.textContent = `Older than the recommended ${s.recommendedVersion}`;
    vnote.className = "note warn";
    tone("f-version", "warn");
  } else {
    vnote.textContent = s.recommendedVersion ? `recommended ${s.recommendedVersion}` : "";
    vnote.className = "note";
    tone("f-version", s.nodeVersion ? "ok" : null);
  }

  renderDisk(s);
  renderDetails(s.details, s);
  renderDigiDollar(s.digiDollar || { enabled: false });
  renderSync(s);
  $("build").textContent = s.build || "–";
  if (!down) enterOnce();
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
    $("dd-vaults").classList.add("hidden");
    return;
  }
  figures.classList.remove("hidden");
  more.classList.toggle("hidden", !dd.system && !dd.protection && !dd.oracles);
  renderDdSystem(dd.system);
  renderDdProtection(dd.protection);
  renderDdOracles(dd.oracles);
  loadVaults();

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

// ---------------------------------------------------------------- vaults

// Every vault on chain, a page at a time, from /api/digidollar/vaults. Owner keys never reach this page.
const BLOCK_SECONDS = 15;
const VAULT_PAGE_SIZE = 10;
const VAULT_STATES = {
  open: { text: "Locked", cls: "info" },
  unlockable: { text: "Ready", cls: "ok" },
  redeemed: { text: "Redeemed", cls: "neutral" },
};
const vaultView = { state: "", page: 1 };
let vaultsInFlight = false;

/** 172,800 blocks → "30 days"; 240 → "1 hour". */
function fmtLock(blocks) {
  if (!isNum(blocks)) return "–";
  const s = blocks * BLOCK_SECONDS;
  if (s < 86400) { const h = Math.round(s / 3600); return `${h} hour${h === 1 ? "" : "s"}`; }
  const days = s / 86400;
  if (days >= 365) { const y = Math.round(days / 365); return `${y} year${y === 1 ? "" : "s"}`; }
  return `${Math.round(days)} days`;
}

function fmtVaultDgb(sats) {
  const dgb = sats / 1e8;
  return dgb >= 1e6 ? `${fmtCompact(dgb)}` : dgb.toLocaleString("en-US", { maximumFractionDigits: 2 });
}

function vaultUnlockCell(v) {
  const td = document.createElement("td");
  td.className = "num";
  td.dataset.label = "Unlocks at block";
  const block = document.createElement("span");
  block.textContent = fmtInt(v.unlockHeight);
  const when = document.createElement("span");
  when.className = "sub";
  if (v.state === "redeemed") {
    when.textContent = isNum(v.redeemHeight) ? `redeemed at ${fmtInt(v.redeemHeight)}` : "redeemed";
  } else if (v.blocksToUnlock > 0) {
    const secs = v.blocksToUnlock * BLOCK_SECONDS;
    when.textContent = `in ~${fmtDuration(secs)}`;
    td.title = `About ${new Date(Date.now() + secs * 1000).toLocaleString("en-US", { dateStyle: "medium", timeStyle: "short" })} (${fmtInt(v.blocksToUnlock)} blocks)`;
  } else {
    when.textContent = "unlocked";
  }
  td.append(block, when);
  return td;
}

function vaultRow(v) {
  const tr = document.createElement("tr");
  const labelled = (td, label) => { td.dataset.label = label; return td; };

  const amount = labelled(cell(isNum(v.principalCents) ? fmtUsd(v.principalCents / 100, 2) : "–", "num strong"), "Amount");
  const dgb = labelled(cell(isNum(v.collateralSats) ? fmtVaultDgb(v.collateralSats) : "–", "num"), "DGB locked");
  if (isNum(v.collateralSats)) dgb.title = fmtDgb(v.collateralSats / 1e8);
  const lock = labelled(cell(fmtLock(v.lockBlocks)), "Lock");
  if (isNum(v.mintHeight)) lock.title = `Minted at block ${fmtInt(v.mintHeight)}`;

  const stateTd = labelled(document.createElement("td"), "State");
  const pending = !!v.pendingRedeemTxid;
  const st = pending ? { text: "Redeeming", cls: "warn" } : VAULT_STATES[v.state] || { text: words(v.state), cls: "neutral" };
  const tag = document.createElement("span");
  tag.className = `tag vault-${st.cls}`;
  tag.textContent = st.text;
  if (pending) tag.title = `Redeem ${v.pendingRedeemTxid} is waiting in the mempool`;
  stateTd.append(tag);

  const txTd = labelled(document.createElement("td"), "Mint transaction");
  const tx = document.createElement("span");
  tx.className = "mono txid";
  tx.textContent = `${v.mintTxid}:${v.collateralVout}`;
  tx.title = `Mint ${v.mintTxid}, output ${v.collateralVout}${v.redeemTxid ? `\nRedeem ${v.redeemTxid}` : ""}`;
  txTd.append(tx);

  tr.append(amount, dgb, lock, vaultUnlockCell(v), stateTd, txTd);
  return tr;
}

function vaultError(body, status) {
  const code = body && body.error;
  if (code === "indexer_behind") return "The vault index is catching up with the node. The list shows once it has.";
  if (code === "node_not_synced") return "The node is still syncing. The list shows once it has caught up.";
  return `The vault list isn't available right now${status ? ` (${status})` : ""}.`;
}

function renderVaults(body) {
  const t = body.totals || {};
  const count = (k) => (t[k] && isNum(t[k].count) ? t[k].count : 0);
  const all = count("open") + count("unlockable") + count("redeemed");
  $("dd-vc-all").textContent = fmtInt(all);
  ["open", "unlockable", "redeemed"].forEach((k) => { $(`dd-vc-${k}`).textContent = fmtInt(count(k)); });

  // What the chosen vaults hold: still locked unless they're all redeemed.
  const keys = vaultView.state ? [vaultView.state] : ["open", "unlockable"];
  const cents = keys.reduce((a, k) => a + ((t[k] && t[k].principalCents) || 0), 0);
  const sats = keys.reduce((a, k) => a + ((t[k] && t[k].collateralSats) || 0), 0);
  $("dd-vaults-sum").textContent = vaultView.state === "redeemed"
    ? `${fmtInt(count("redeemed"))} closed · ${fmtUsd(cents / 100, 2)} DigiDollar was repaid · ${fmtVaultDgb(sats)} DGB released`
    : `${fmtUsd(cents / 100, 2)} DigiDollar against ${fmtVaultDgb(sats)} DGB ${vaultView.state ? "in these vaults" : "in open vaults"} · at block ${fmtInt(body.height)}`;

  const vaults = Array.isArray(body.vaults) ? body.vaults : [];
  $("dd-vault-rows").replaceChildren(...vaults.map(vaultRow));
  $("dd-vault-table").classList.toggle("hidden", vaults.length === 0);
  $("dd-vaults-empty").classList.toggle("hidden", vaults.length !== 0);

  const pages = Math.max(1, Math.ceil((body.total || 0) / (body.pageSize || VAULT_PAGE_SIZE)));
  $("dd-vault-pager").classList.toggle("hidden", pages <= 1);
  $("dd-vaults-page").textContent = `Page ${fmtInt(body.page)} of ${fmtInt(pages)}`;
  $("dd-vaults-prev").disabled = body.page <= 1;
  $("dd-vaults-next").disabled = body.page >= pages;
}

async function loadVaults() {
  if (vaultsInFlight) return;
  vaultsInFlight = true;
  const panel = $("dd-vaults");
  const err = $("dd-vaults-error");
  try {
    const q = new URLSearchParams({ page: String(vaultView.page), pageSize: String(VAULT_PAGE_SIZE) });
    if (vaultView.state) q.set("state", vaultView.state);
    let res, body = null;
    try {
      res = await fetch(`/api/digidollar/vaults?${q}`, { cache: "no-store", headers: { Accept: "application/json" } });
      if ((res.headers.get("content-type") || "").includes("application/json")) body = await res.json();
    } catch {
      res = null;
    }
    if (res && res.status === 503 && body && body.error === "digidollar_disabled") {
      panel.classList.add("hidden");
      return;
    }
    panel.classList.remove("hidden");
    if (res && res.ok && body) {
      // A page past the end (vaults vanish in a reorg): go back to the last one.
      const pages = Math.max(1, Math.ceil((body.total || 0) / (body.pageSize || VAULT_PAGE_SIZE)));
      if (body.page > pages) { vaultView.page = pages; vaultsInFlight = false; return loadVaults(); }
      err.classList.add("hidden");
      panel.classList.remove("stale");
      renderVaults(body);
    } else {
      err.textContent = vaultError(body, res && res.status);
      err.classList.remove("hidden");
      panel.classList.add("stale");
    }
  } finally {
    vaultsInFlight = false;
  }
}

function showVaults(state, page) {
  vaultView.state = state;
  vaultView.page = page;
  document.querySelectorAll(".vault-filter button").forEach((b) => {
    b.setAttribute("aria-pressed", String(b.dataset.state === state));
  });
  loadVaults();
}

document.querySelectorAll(".vault-filter button").forEach((b) => {
  b.addEventListener("click", () => showVaults(b.dataset.state, 1));
});
$("dd-vaults-prev").addEventListener("click", () => showVaults(vaultView.state, Math.max(1, vaultView.page - 1)));
$("dd-vaults-next").addEventListener("click", () => showVaults(vaultView.state, vaultView.page + 1));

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

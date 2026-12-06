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

function setFigure(id, figure, format) {
  const el = $(id);
  if (figure && figure.available) {
    el.textContent = format(figure.value);
    el.classList.remove("unavailable");
    return true;
  }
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
  $("blocks").textContent = fmtInt(s.blocks);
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
  $("peers").textContent = fmtInt(s.peers);
  if (typeof s.peers === "number") {
    tone("f-peers", s.peers === 0 ? "bad" : s.peers < 4 ? "warn" : "ok");
    $("peers-note").textContent = s.peers === 0 ? "no connections" : s.peers < 4 ? "few connections" : "connected nodes";
  } else {
    tone("f-peers", null);
    $("peers-note").textContent = "connected nodes";
  }
  tone("f-mempool", setFigure("mempool", s.mempoolTxCount, fmtInt) ? "ok" : null);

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
  renderDigiDollar(s.digiDollar || { enabled: false });
  renderSync(s);
  $("build").textContent = s.build || "–";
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

// Status page (specs/038, User Story 1). Polls the shared reading at /api/status every 15 s.
// Writes with textContent only. Same-origin requests only (CSP connect-src 'self').

const POLL_MS = 15000;

const $ = (id) => document.getElementById(id);

const STATES = {
  ok: { text: "Healthy", cls: "ok" },
  syncing: { text: "Syncing", cls: "warn" },
  starting: { text: "Starting", cls: "warn" },
  unreachable: { text: "Unreachable", cls: "bad" },
};

let inFlight = false;
let paused = false;
let timer = null;
let last = null; // last good snapshot

function fmtInt(n) {
  return typeof n === "number" ? n.toLocaleString("en-US") : "–";
}

function fmtAge(seconds) {
  if (typeof seconds !== "number") return "–";
  if (seconds < 60) return `${seconds} s ago`;
  if (seconds < 3600) return `${Math.floor(seconds / 60)} min ago`;
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  return `${h} h ${m} min ago`;
}

function fmtTime(iso) {
  const d = new Date(iso);
  return isNaN(d) ? "–" : d.toLocaleTimeString("en-US");
}

function setBadge(el, text, cls) {
  el.textContent = text;
  el.className = `badge ${cls}`;
}

function setFigure(id, figure, format) {
  const el = $(id);
  if (figure && figure.available) {
    el.textContent = format(figure.value);
    el.classList.remove("unavailable");
  } else {
    el.textContent = "unavailable";
    el.classList.add("unavailable");
  }
}

function render(s) {
  const state = STATES[s.state] || { text: s.state, cls: "neutral" };
  setBadge($("state"), state.text, state.cls);

  const net = $("network");
  net.textContent = s.network === "testnet" ? "Testnet" : "Mainnet";
  net.classList.remove("hidden");

  $("checked").textContent = fmtTime(s.takenAt);
  $("blocks").textContent = fmtInt(s.blocks);
  $("headers").textContent = typeof s.headers === "number" ? `best header ${fmtInt(s.headers)}` : "";
  $("lag").textContent = fmtInt(s.lag);
  $("progress").textContent =
    typeof s.syncProgress === "number" ? `${(s.syncProgress * 100).toFixed(2)}% synced` : "";
  setFigure("lastblock", s.lastBlockAgeSeconds, fmtAge);
  $("peers").textContent = fmtInt(s.peers);
  setFigure("mempool", s.mempoolTxCount, fmtInt);
  $("txindex").textContent = s.state === "unreachable" ? "–" : s.txindex ? "Ready" : "Building";
  $("version").textContent = s.nodeVersion || "–";

  const vnote = $("version-note");
  if (s.versionOk === false && s.recommendedVersion) {
    vnote.textContent = `⚠ Older than the recommended ${s.recommendedVersion}`;
    vnote.className = "note warn";
  } else {
    vnote.textContent = s.recommendedVersion ? `recommended ${s.recommendedVersion}` : "";
    vnote.className = "note";
  }

  renderDigiDollar(s.digiDollar || { enabled: false });
  $("build").textContent = s.build || "–";
}

function renderDigiDollar(dd) {
  const figures = $("dd-figures");
  if (!dd.enabled) {
    setBadge($("dd-state"), "DigiDollar off", "neutral");
    figures.classList.add("hidden");
    return;
  }
  figures.classList.remove("hidden");

  // Healthy = active, index caught up, oracle price not stale (data-model.md).
  const healthy = dd.deploymentActive === true && dd.indexBehind === 0 && dd.oracleStale === false;
  setBadge($("dd-state"), healthy ? "Healthy" : "Needs attention", healthy ? "ok" : "warn");

  setFigure("dd-price", dd.oraclePriceUsd, (v) => `$${Number(v).toLocaleString("en-US", { maximumFractionDigits: 6 })}`);
  const age = $("dd-age");
  if (typeof dd.oracleAgeSeconds === "number") {
    age.textContent = `updated ${fmtAge(dd.oracleAgeSeconds)}${dd.oracleStale ? " · stale" : ""}`;
    age.className = dd.oracleStale ? "note warn" : "note";
  } else {
    age.textContent = "";
  }
  $("dd-index").textContent =
    typeof dd.indexBehind === "number" ? (dd.indexBehind === 0 ? "Caught up" : `${fmtInt(dd.indexBehind)} blocks behind`) : "–";
  $("dd-deployment").textContent =
    dd.deploymentActive === true ? "Active" : dd.deploymentActive === false ? "Not active" : "–";
}

// Keeps the last values on screen, greyed out with their time, and says which part is down (FR-004, research R6a).
function showUnreachable(cause) {
  setBadge($("state"), "Unreachable", "bad");
  const c = $("cause");
  const since = last ? ` Last values shown are from ${fmtTime(last.takenAt)}.` : "";
  c.textContent =
    cause === "node"
      ? `The DigiByte node is not answering. The Node API is up.${since}`
      : `The Node API is not reachable (the home node may be offline).${since}`;
  c.classList.remove("hidden");
  $("figures").classList.add("stale");
}

function clearUnreachable() {
  $("cause").classList.add("hidden");
  $("figures").classList.remove("stale");
}

async function poll() {
  if (inFlight) return;
  inFlight = true;
  $("checking").classList.remove("hidden");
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
  }
}

function schedule() {
  clearTimeout(timer);
  if (!paused) timer = setTimeout(async () => { await poll(); schedule(); }, POLL_MS);
}

$("pause").addEventListener("click", () => {
  paused = !paused;
  const btn = $("pause");
  btn.textContent = paused ? "Resume" : "Pause";
  btn.setAttribute("aria-pressed", String(paused));
  if (paused) clearTimeout(timer);
  else { poll(); schedule(); }
});

$("refresh").addEventListener("click", async () => {
  await poll();
  schedule();
});

poll().then(schedule);

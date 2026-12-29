// Small lines on the status page: peers, waiting transactions and the DGB price over the last day, from
// GET /api/status/history (one reading every 5 minutes, kept by the server). Each has its low and high in words, and
// pointing at one gives the reading there. The vaults page's charts are picked the same way.

const SVG = "http://www.w3.org/2000/svg";
const W = 240, H = 34;
const isNum = (v) => typeof v === "number" && isFinite(v);

/** "24 h", "3 h", "40 min": how far back the line reaches. */
function reach(ms) {
  const min = Math.round(ms / 60000);
  return min < 90 ? `${min} min` : `${Math.round(min / 60)} h`;
}

/**
 * Hover, touch and the arrow keys pick a point: pick(i, resting) is called with the index under the pointer (by its share
 * of the width, through at(frac)), or the next one; leaving goes back to the resting one (the last unless said), a touch
 * when something else is tapped. The host is focusable and says what it is.
 */
export function pickable(host, plot, n, at, pick, rest = n - 1) {
  let i = rest;
  const go = (k, resting = false) => { i = Math.max(0, Math.min(n - 1, k)); pick(i, resting); };
  const point = (ev) => {
    const r = plot.getBoundingClientRect();
    if (r.width > 0) go(at((ev.clientX - r.left) / r.width));
  };
  plot.addEventListener("pointermove", point);
  plot.addEventListener("pointerdown", point);
  plot.addEventListener("pointerleave", (ev) => { if (ev.pointerType !== "touch" && document.activeElement !== host) go(rest, true); });
  host.tabIndex = 0;
  host.addEventListener("keydown", (ev) => {
    const k = { ArrowLeft: i - 1, ArrowRight: i + 1, Home: 0, End: n - 1 }[ev.key];
    if (k === undefined) return;
    ev.preventDefault();
    go(k);
  });
  host.addEventListener("blur", () => go(rest, true));
  go(rest, true);
}

const clock = (t) => new Date(t).toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });

/**
 * Draws one figure's line in `host`, called `name`; a gap in the readings is a gap in the line. Hidden until there's
 * something to draw. Its words give the low and high, or the reading someone points at.
 */
export function drawTrend(host, name, points, key, fmt, everySeconds) {
  const pts = points.filter((p) => isNum(p[key])).map((p) => ({ t: Date.parse(p.at), y: p[key] }));
  if (pts.length >= 3 && host.matches(":hover, :focus-within")) return; // someone is reading it; the next one will do
  host.classList.toggle("hidden", pts.length < 3);
  if (pts.length < 3) return;
  const lo = Math.min(...pts.map((p) => p.y)), hi = Math.max(...pts.map((p) => p.y));
  const t0 = pts[0].t, t1 = pts[pts.length - 1].t;
  const x = (t) => ((t - t0) / (t1 - t0)) * W;
  const y = (v) => (hi === lo ? H / 2 : H - 3 - ((v - lo) / (hi - lo)) * (H - 6));
  const gap = everySeconds * 2500;
  const d = pts.map((p, i) => `${i && p.t - pts[i - 1].t <= gap ? "L" : "M"}${x(p.t).toFixed(1)},${y(p.y).toFixed(1)}`).join("");
  const svg = document.createElementNS(SVG, "svg");
  for (const [k, v] of Object.entries({ viewBox: `0 0 ${W} ${H}`, preserveAspectRatio: "none", "aria-hidden": "true" })) svg.setAttribute(k, v);
  const line = document.createElementNS(SVG, "path");
  line.setAttribute("d", d);
  line.setAttribute("vector-effect", "non-scaling-stroke");
  svg.append(line);

  const plot = document.createElement("div");
  plot.className = "trend-plot";
  const dot = document.createElement("i");
  plot.append(svg, dot);
  const words = document.createElement("span");
  words.setAttribute("aria-hidden", "true"); // the slider says the same
  const all = `Last ${reach(t1 - t0)}: ${lo === hi ? `steady at ${fmt(lo)}` : `${fmt(lo)} to ${fmt(hi)}`}`;
  const box = document.createElement("div");
  box.className = "trend-box";
  for (const [k, v] of Object.entries({ role: "slider", "aria-label": `${name} over the last ${reach(t1 - t0)}`, "aria-valuemin": 1, "aria-valuemax": pts.length })) box.setAttribute(k, v);
  box.append(plot, words);

  const nearest = (frac) => {
    const t = t0 + Math.max(0, Math.min(1, frac)) * (t1 - t0);
    let best = 0;
    pts.forEach((p, i) => { if (Math.abs(p.t - t) < Math.abs(pts[best].t - t)) best = i; });
    return best;
  };
  pickable(box, plot, pts.length, nearest, (i, resting) => {
    const said = resting ? all : `${clock(pts[i].t)}: ${fmt(pts[i].y)}`;
    dot.classList.toggle("hidden", resting);
    dot.style.setProperty("--x", `${(x(pts[i].t) / W) * 100}%`);
    dot.style.setProperty("--y", `${(y(pts[i].y) / H) * 100}%`);
    words.textContent = said;
    box.setAttribute("aria-valuenow", String(i + 1));
    box.setAttribute("aria-valuetext", said);
  });
  host.replaceChildren(box);
}

// Test console (specs/038, User Stories 2 and 3).
// - The endpoint list comes from the API's own OpenAPI document (FR-007).
// - Read-only: routes tagged x-nodeapi-effect "change" can't be sent (FR-016); the server refuses them too.
// - Every request goes to this same address and carries X-NodeApi-Console: 1 (FR-013, FR-022).
// - The operator key lives in one variable in this module only: never stored, never in history or copied commands (FR-014).
// Writes with textContent only.

const HISTORY_MAX = 20;
const DISPLAY_MAX_CHARS = 200_000;
const HIGHLIGHT_MAX_CHARS = 120_000;
const KEY_PLACEHOLDER = "<OPERATOR_KEY>";
const BUDGET = 30; // console requests a minute per visitor (ConsoleGuard)
const QUICK_START = [
  ["GET", "/api/status"],
  ["GET", "/api/blockchain/info"],
  ["GET", "/api/blockchain/height"],
  ["GET", "/api/network/mempool"],
  ["GET", "/api/network/connections"],
  ["GET", "/api/digidollar/oracle/price"],
];

const $ = (id) => document.getElementById(id);
const el = (tag, props = {}, ...children) => {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (k === "class") node.className = v;
    else if (k === "text") node.textContent = v;
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else node.setAttribute(k, v);
  }
  for (const c of children) if (c) node.append(c);
  return node;
};
const reducedMotion = () => matchMedia("(prefers-reduced-motion: reduce)").matches;

let operatorKey = null; // this tab only
let endpoints = [];
let current = null;
let lastResponse = null;
let view = "all";
let sending = false;
let blockedUntil = 0; // set from a 429's retryAfterSeconds
const sentAt = []; // timestamps of console requests in the last minute (an estimate of the server's count)
const history = [];

// ---------------------------------------------------------------- endpoint list

function describe(path, method, op) {
  const params = (op.parameters || [])
    .filter((p) => p.in === "path" || p.in === "query")
    .map((p) => ({
      name: p.name,
      in: p.in,
      type: (p.schema && (Array.isArray(p.schema.type) ? p.schema.type[0] : p.schema.type)) || "string",
      required: p.in === "path" || !!p.required,
      description: p.description || "",
    }));
  const ext = (name) => op[name];
  const example = ext("x-nodeapi-example");
  return {
    area: (op.tags && op.tags[0]) || "Other",
    method: method.toUpperCase(),
    path,
    summary: op.summary || "",
    parameters: params,
    hasBody: !!op.requestBody,
    bodyRequired: !!(op.requestBody && op.requestBody.required),
    bodyExample: example === undefined ? null : example,
    access: ext("x-nodeapi-access") || "public",
    effect: ext("x-nodeapi-effect") || "change", // unknown counts as change (fail closed)
  };
}

async function loadEndpoints() {
  const status = $("list-status");
  try {
    const res = await fetch("/openapi/v1.json", { cache: "no-store" });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const doc = await res.json();
    endpoints = [];
    for (const [path, item] of Object.entries(doc.paths || {})) {
      if (!path.startsWith("/api/")) continue;
      for (const method of ["get", "post", "put", "delete", "patch"]) {
        if (item[method]) endpoints.push(describe(path, method, item[method]));
      }
    }
    endpoints.sort((a, b) => a.area.localeCompare(b.area) || a.path.localeCompare(b.path) || a.method.localeCompare(b.method));
    renderList();
    renderQuickStart();
  } catch (e) {
    status.textContent = `Couldn't load the endpoint list (${e.message}). Reload to try again.`;
  }
}

function matches(e, q) {
  if (view === "sendable" && e.effect === "change") return false;
  if (view === "public" && (e.access !== "public" || e.effect === "change")) return false;
  if (!q) return true;
  return e.path.toLowerCase().includes(q) || e.summary.toLowerCase().includes(q) || e.area.toLowerCase().includes(q)
    || e.method.toLowerCase() === q;
}

function renderList() {
  const q = $("filter").value.trim().toLowerCase();
  const list = $("list");
  list.replaceChildren();
  const shown = endpoints.filter((e) => matches(e, q));

  const byArea = new Map();
  for (const e of shown) {
    if (!byArea.has(e.area)) byArea.set(e.area, []);
    byArea.get(e.area).push(e);
  }
  for (const [area, items] of byArea) {
    list.append(el("h3", {}, el("span", { text: area }), el("span", { class: "count", text: String(items.length) })));
    const ul = el("ul");
    for (const e of items) {
      const tags = el("span", { class: "tags" });
      if (e.effect === "change") tags.append(el("span", { class: "tag change", text: "change" }));
      if (e.access !== "public") tags.append(el("span", { class: "tag locked", text: e.access === "wallet-scoped" ? "wallet" : "key" }));
      const btn = el(
        "button",
        { type: "button", title: e.summary || e.path, class: e.effect === "change" ? "is-change" : "", onclick: () => select(e, null, true) },
        el("span", { class: `method ${e.method.toLowerCase()}`, text: e.method }),
        el("span", { class: "path", text: e.path.replace(/^\/api/, "") }),
        tags,
      );
      if (current === e) btn.setAttribute("aria-current", "true");
      ul.append(el("li", {}, btn));
    }
    list.append(ul);
  }
  if (shown.length === 0) list.append(el("p", { class: "muted small", text: "No endpoint matches." }));
  $("list-status").textContent = shown.length === endpoints.length
    ? `${endpoints.length} endpoints`
    : `${shown.length} of ${endpoints.length} endpoints`;
}

function renderQuickStart() {
  const box = $("quick");
  if (!box) return;
  box.replaceChildren();
  for (const [method, path] of QUICK_START) {
    const e = endpoints.find((x) => x.method === method && x.path === path && x.effect === "read");
    if (!e) continue;
    box.append(el("button", { type: "button", title: e.summary, onclick: () => select(e, null, true) },
      el("span", { class: `method ${method.toLowerCase()}`, text: method }),
      el("span", { text: path.replace(/^\/api/, "") })));
  }
}

for (const b of document.querySelectorAll(".segmented button")) {
  b.addEventListener("click", () => {
    view = b.dataset.view;
    for (const o of document.querySelectorAll(".segmented button")) o.setAttribute("aria-pressed", String(o === b));
    renderList();
  });
}

// ---------------------------------------------------------------- detail

function select(e, values, fromList) {
  current = e;
  $("response").classList.add("hidden"); // an answer belongs to the endpoint that was sent, not the one now open
  renderList();
  const d = $("detail");
  d.replaceChildren();

  const tags = el("span", { class: "tags" });
  tags.append(el("span", { class: e.effect === "change" ? "tag change" : "tag read", text: e.effect === "change" ? "changes data" : "read only" }));
  tags.append(el("span", { class: e.access === "public" ? "tag" : "tag locked", text: e.access === "public" ? "no key needed" : `${e.access} · needs key` }));
  const head = el("div", {},
    el("h2", {}, el("span", { class: `method ${e.method.toLowerCase()}`, text: e.method }), el("span", { class: "mono", text: e.path })),
    e.summary ? el("p", { class: "summary", text: e.summary }) : null,
    el("div", { class: "tags-row" }, tags));
  d.append(head);

  if (e.effect === "change") {
    d.append(el("p", { class: "notice readonly", text: "Read-only console: this request changes the node or its wallet, so it can't be sent from here. You can still copy it as a command and run it from a terminal." }));
  } else if (e.access !== "public" && !operatorKey) {
    d.append(el("p", { class: "notice locked", text: `This ${e.access} endpoint needs the operator key. Without it the API will refuse the request.` }));
  }

  const form = el("form", { class: "fields", novalidate: "" });
  form.addEventListener("submit", (ev) => { ev.preventDefault(); send(); });
  form.addEventListener("input", updateUrlPreview);
  for (const p of e.parameters) {
    const id = `p-${p.in}-${p.name}`;
    const input = el("input", { id, name: p.name, "data-in": p.in, autocomplete: "off", spellcheck: "false", "aria-describedby": `${id}-err`, placeholder: p.description || p.name });
    if (p.required) input.setAttribute("aria-required", "true");
    if (values && values.params && values.params[p.name] !== undefined) input.value = values.params[p.name];
    form.append(
      el("div", {},
        el("label", { for: id }, document.createTextNode(p.name), el("span", { class: "hint", text: ` · ${p.in}, ${p.type}${p.required ? ", required" : ", optional"}` })),
        input,
        el("div", { class: "field-error", id: `${id}-err`, role: "alert" })),
    );
  }
  if (e.hasBody) {
    const ta = el("textarea", { id: "body", spellcheck: "false", "aria-describedby": "body-err" });
    ta.value =
      values && values.body !== undefined
        ? values.body
        : e.bodyExample !== null
          ? JSON.stringify(e.bodyExample, null, 2)
          : "";
    form.append(
      el("div", {},
        el("label", { for: "body" }, document.createTextNode("Request body"), el("span", { class: "hint", text: ` · JSON${e.bodyRequired ? ", required" : ""}${e.bodyExample !== null ? ", example filled in" : ""}` })),
        ta,
        el("div", { class: "field-error", id: "body-err", role: "alert" })),
    );
  }

  form.append(el("div", { class: "urlbar", "aria-label": "Request preview" },
    el("span", { class: `method ${e.method.toLowerCase()}`, text: e.method }),
    el("span", { id: "url-preview" })));

  const actions = el("div", { class: "actions" });
  if (e.effect !== "change") {
    actions.append(el("button", { type: "submit", class: "primary", id: "send-btn" }, el("span", { text: "Send request" })));
    actions.append(el("span", { class: "kbd-hint" }, el("kbd", { text: "Ctrl" }), el("kbd", { text: "Enter" })));
  }
  actions.append(el("button", { type: "button", text: "Copy as curl", onclick: copyCommand }));
  actions.append(el("span", { id: "copy-status", class: "muted small", role: "status" }));
  form.append(actions);
  d.append(form);
  updateUrlPreview();
  updateSendButton();

  if (fromList) {
    const first = form.querySelector("input, textarea");
    if (first) first.focus({ preventScroll: true });
    else if (form.querySelector("#send-btn")) form.querySelector("#send-btn").focus({ preventScroll: true });
    // On narrow screens the request form sits below the list: bring it into view.
    if (matchMedia("(max-width: 919px)").matches) d.scrollIntoView({ behavior: reducedMotion() ? "auto" : "smooth", block: "start" });
  }
}

function currentParams(placeholders) {
  const params = {};
  if (!current) return params;
  for (const p of current.parameters) {
    const input = $(`p-${p.in}-${p.name}`);
    const v = input ? input.value.trim() : "";
    params[p.name] = v || (placeholders && p.in === "path" ? `{${p.name}}` : v);
  }
  return params;
}

function updateUrlPreview() {
  const target = $("url-preview");
  if (!target || !current) return;
  target.textContent = decodeURIComponent(buildUrl(current, currentParams(true)));
}

// Reads the form; returns null and marks fields when something required is missing or the body isn't JSON (FR-009).
function readForm() {
  const e = current;
  let ok = true;
  const params = {};
  for (const p of e.parameters) {
    const input = $(`p-${p.in}-${p.name}`);
    const err = $(`p-${p.in}-${p.name}-err`);
    const v = input.value.trim();
    params[p.name] = v;
    if (p.required && !v) {
      ok = false;
      input.setAttribute("aria-invalid", "true");
      err.textContent = "Required.";
    } else {
      input.removeAttribute("aria-invalid");
      err.textContent = "";
    }
  }
  let body;
  if (e.hasBody) {
    const ta = $("body");
    const err = $("body-err");
    body = ta.value.trim();
    ta.removeAttribute("aria-invalid");
    err.textContent = "";
    if (!body && e.bodyRequired) {
      ok = false;
      ta.setAttribute("aria-invalid", "true");
      err.textContent = "A JSON body is required.";
    } else if (body) {
      try { JSON.parse(body); } catch (x) {
        ok = false;
        ta.setAttribute("aria-invalid", "true");
        err.textContent = `Not valid JSON: ${x.message}`;
      }
    }
  }
  if (!ok) {
    const bad = $("detail").querySelector("[aria-invalid='true']");
    if (bad) bad.focus();
    return null;
  }
  return { params, body };
}

function buildUrl(e, params) {
  let path = e.path;
  const query = new URLSearchParams();
  for (const p of e.parameters) {
    const v = params[p.name];
    if (p.in === "path") path = path.replace(`{${p.name}}`, encodeURIComponent(v));
    else if (v) query.set(p.name, v);
  }
  const qs = query.toString();
  return qs ? `${path}?${qs}` : path;
}

// ---------------------------------------------------------------- request budget (mirrors ConsoleGuard's 30 a minute)

function budgetLeft() {
  const cutoff = Date.now() - 60_000;
  while (sentAt.length && sentAt[0] < cutoff) sentAt.shift();
  return Math.max(0, BUDGET - sentAt.length);
}

function waitSeconds() {
  return Math.max(0, Math.ceil((blockedUntil - Date.now()) / 1000));
}

function updateBudget() {
  const badge = $("budget");
  const wait = waitSeconds();
  if (wait > 0) {
    badge.textContent = `Limit reached · wait ${wait} s`;
    badge.className = "badge bad";
  } else {
    const left = budgetLeft();
    badge.textContent = `${left} of ${BUDGET} requests left`;
    badge.className = `badge ${left === 0 ? "bad" : left <= 5 ? "warn" : "ok"}`;
  }
  updateSendButton();
}

function updateSendButton() {
  const btn = $("send-btn");
  if (!btn) return;
  const wait = waitSeconds();
  btn.disabled = sending || wait > 0;
  const label = btn.querySelector("span:last-child");
  btn.replaceChildren();
  if (sending) btn.append(el("span", { class: "spinner", "aria-hidden": "true" }));
  btn.append(label || el("span"));
  btn.lastChild.textContent = sending ? "Sending…" : wait > 0 ? `Wait ${wait} s` : "Send request";
}

setInterval(() => { if (sentAt.length || blockedUntil) updateBudget(); }, 1000);

// ---------------------------------------------------------------- send

async function send(replay) {
  const e = current;
  if (!e || e.effect === "change" || sending || waitSeconds() > 0) return; // never sent from here (FR-016)
  const form = replay || readForm();
  if (!form) return;

  const url = buildUrl(e, form.params);
  const headers = { "X-NodeApi-Console": "1", Accept: "application/json" };
  const usedKey = !!operatorKey && e.access !== "public";
  if (usedKey) headers["X-NodeApi-Key"] = operatorKey;
  if (form.body) headers["Content-Type"] = "application/json";

  sending = true;
  sentAt.push(Date.now());
  updateBudget();
  const started = performance.now();
  let entry;
  try {
    const res = await fetch(url, { method: e.method, headers, body: form.body || undefined, cache: "no-store", credentials: "omit" });
    const text = await res.text();
    const durationMs = Math.round(performance.now() - started);
    entry = {
      endpoint: e, params: form.params, body: form.body, url, sentAt: new Date(), usedKey,
      status: res.status, statusText: res.statusText, durationMs, response: text,
      contentType: res.headers.get("content-type") || "", headers: [...res.headers.entries()],
    };
  } catch (x) {
    entry = {
      endpoint: e, params: form.params, body: form.body, url, sentAt: new Date(), usedKey,
      status: "network-error", durationMs: Math.round(performance.now() - started), response: String(x.message || x),
      contentType: "", headers: [],
    };
  } finally {
    sending = false;
  }
  if (entry.status === 429) {
    try {
      const retry = JSON.parse(entry.response).retryAfterSeconds;
      if (typeof retry === "number") blockedUntil = Date.now() + retry * 1000;
    } catch { /* keep the estimate */ }
  }
  updateBudget();
  showResponse(entry, true);
  addHistory(entry);
}

// Pretty JSON with coloured tokens, built from text nodes and spans only.
function highlightJson(text) {
  const frag = document.createDocumentFragment();
  const re = /("(?:\\u[a-fA-F0-9]{4}|\\[^u]|[^\\"])*")(\s*:)?|\b(true|false|null)\b|(-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)/g;
  let at = 0;
  for (let m; (m = re.exec(text));) {
    if (m.index > at) frag.append(text.slice(at, m.index));
    if (m[1]) {
      frag.append(el("span", { class: m[2] ? "j-key" : "j-str", text: m[1] }));
      if (m[2]) frag.append(m[2]);
    } else if (m[3]) frag.append(el("span", { class: "j-lit", text: m[3] }));
    else frag.append(el("span", { class: "j-num", text: m[4] }));
    at = re.lastIndex;
  }
  if (at < text.length) frag.append(text.slice(at));
  return frag;
}

function fmtBytes(n) {
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
  return `${(n / 1024 / 1024).toFixed(2)} MB`;
}

function showResponse(r, scroll) {
  lastResponse = r;
  const box = $("response");
  box.classList.remove("hidden");
  const isError = r.status === "network-error" || r.status >= 400;
  box.classList.toggle("is-error", isError);

  setText("res-status", r.status === "network-error" ? "No response" : `${r.status} ${r.statusText || ""}`.trim());
  $("res-status").className = `badge ${r.status === "network-error" || r.status >= 500 ? "bad" : r.status >= 400 ? "warn" : "ok"}`;
  setText("res-time", `${r.durationMs} ms`);
  setText("res-size", fmtBytes(new Blob([r.response]).size));

  let shown = r.response;
  let type = "";
  let kind = "";
  let parsed = null;
  if (r.contentType.includes("json")) {
    try {
      parsed = JSON.parse(r.response);
      shown = JSON.stringify(parsed, null, 2);
      type = "JSON";
    } catch { type = "invalid JSON"; }
  } else if (r.status !== "network-error") {
    type = r.response ? "text" : "empty body";
  }
  setText("res-type", type);
  $("res-type").classList.toggle("hidden", !type);

  if (r.status === "network-error") {
    kind = "The request didn't reach the Node API. It may be offline, or your connection dropped.";
  } else if (r.status === 429 && parsed && typeof parsed.retryAfterSeconds === "number") {
    kind = `Console limit reached: wait ${parsed.retryAfterSeconds} s before sending again.`;
  } else if ((r.status === 401 || r.status === 503) && r.endpoint.access !== "public" && !r.usedKey) {
    kind = "This endpoint needs the operator key. Paste it above and send again.";
  } else if (r.status === 401 && r.usedKey) {
    kind = "The operator key was refused. Check it and try again.";
  } else if (r.status === 403 && parsed && parsed.error === "read-only console") {
    kind = "Refused: the console is read-only.";
  }
  setText("res-kind", kind);

  const bodyEl = $("res-body");
  if (shown.length > DISPLAY_MAX_CHARS) {
    shown = `${shown.slice(0, DISPLAY_MAX_CHARS)}\n\n… ${(shown.length - DISPLAY_MAX_CHARS).toLocaleString("en-US")} more characters. Use Download for the full response.`;
  }
  if (parsed !== null && shown.length <= HIGHLIGHT_MAX_CHARS) bodyEl.replaceChildren(highlightJson(shown));
  else bodyEl.textContent = shown;
  setText("res-headers", r.headers.map(([k, v]) => `${k}: ${v}`).join("\n"));
  bodyEl.classList.remove("collapsed");
  $("res-collapse").textContent = "Collapse";
  $("res-collapse").setAttribute("aria-pressed", "false");
  $("res-copy").textContent = "Copy";

  if (scroll) box.scrollIntoView({ behavior: reducedMotion() ? "auto" : "smooth", block: "nearest" });
}

function setText(id, text) { $(id).textContent = text; }

// ---------------------------------------------------------------- history

function addHistory(r) {
  // Never the key: only whether one was used (FR-012, SC-006).
  history.unshift({ endpoint: r.endpoint, params: r.params, body: r.body, url: r.url, sentAt: r.sentAt, status: r.status, durationMs: r.durationMs, usedKey: r.usedKey, response: r.response, contentType: r.contentType, headers: r.headers, statusText: r.statusText });
  if (history.length > HISTORY_MAX) history.length = HISTORY_MAX;
  renderHistory();
}

function renderHistory() {
  const ol = $("history");
  ol.replaceChildren();
  $("history-empty").classList.toggle("hidden", history.length > 0);
  for (const h of history) {
    const cls = h.status === "network-error" || h.status >= 500 ? "bad" : h.status >= 400 ? "warn" : "ok";
    ol.append(
      el("li", {},
        el("span", { class: `badge ${cls}`, text: h.status === "network-error" ? "failed" : String(h.status) }),
        el("span", { class: `method ${h.endpoint.method.toLowerCase()}`, text: h.endpoint.method }),
        el("span", { class: "path", text: h.url }),
        el("span", { class: "buttons" },
          el("button", { type: "button", class: "small", text: "Show", onclick: () => { select(h.endpoint, h); showResponse(h, true); } }),
          el("button", { type: "button", class: "small", text: "Re-run", onclick: () => { select(h.endpoint, h); send({ params: h.params, body: h.body }); } })),
        el("span", { class: "when muted", text: `${h.sentAt.toLocaleTimeString("en-US")} · ${h.durationMs} ms${h.usedKey ? " · with key" : ""}` }),
      ),
    );
  }
}

// ---------------------------------------------------------------- copy as command

const shq = (s) => `'${String(s).replace(/'/g, `'\\''`)}'`;

async function copyText(text, statusEl, done) {
  try {
    await navigator.clipboard.writeText(text);
    statusEl.textContent = done;
    setTimeout(() => { if (statusEl.textContent === done) statusEl.textContent = statusEl.id === "res-copy" ? "Copy" : ""; }, 2000);
  } catch {
    if (statusEl.id !== "res-copy") statusEl.textContent = text;
  }
}

function copyCommand() {
  const e = current;
  const params = {};
  for (const p of e.parameters) params[p.name] = $(`p-${p.in}-${p.name}`).value.trim() || `<${p.name}>`;
  const body = e.hasBody ? $("body").value.trim() : "";
  const url = location.origin + buildUrl(e, params).replace(/%3C|%3E/g, (m) => (m === "%3C" ? "<" : ">"));
  const parts = ["curl", "-sS", "-X", e.method, shq(url)];
  // A placeholder, never the key itself (FR-011).
  if (e.access !== "public") parts.push("-H", shq(`X-NodeApi-Key: ${KEY_PLACEHOLDER}`));
  if (body) parts.push("-H", shq("Content-Type: application/json"), "--data", shq(body));
  copyText(parts.join(" "), $("copy-status"), "Copied.");
}

// ---------------------------------------------------------------- response controls

$("res-copy").addEventListener("click", () => {
  if (!lastResponse) return;
  copyText(lastResponse.response, $("res-copy"), "Copied");
});

$("res-collapse").addEventListener("click", () => {
  const body = $("res-body");
  const collapsed = body.classList.toggle("collapsed");
  $("res-collapse").textContent = collapsed ? "Expand" : "Collapse";
  $("res-collapse").setAttribute("aria-pressed", String(collapsed));
});

$("res-download").addEventListener("click", () => {
  if (!lastResponse) return;
  const isJson = lastResponse.contentType.includes("json");
  const blob = new Blob([lastResponse.response], { type: isJson ? "application/json" : "text/plain" });
  const a = el("a", { href: URL.createObjectURL(blob), download: `nodeapi-response.${isJson ? "json" : "txt"}` });
  document.body.append(a);
  a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
});

// ---------------------------------------------------------------- operator key (this tab only)

function showKeyState(message) {
  const badge = $("key-badge");
  badge.textContent = operatorKey ? "Operator key set" : "No operator key";
  badge.className = `badge ${operatorKey ? "ok" : "neutral"}`;
  $("key-status").textContent = message;
}

function useKey() {
  const input = $("key");
  const v = input.value.trim();
  input.value = ""; // the field never keeps it
  if (!v) { input.focus(); return; }
  operatorKey = v;
  showKeyState("Key set for this tab. It is sent only with operator and wallet-scoped requests, and never saved.");
  if (current) select(current, currentFormValues());
}

function currentFormValues() {
  if (!current) return null;
  const ta = $("body");
  return { params: currentParams(false), body: ta ? ta.value : undefined };
}

$("key-set").addEventListener("click", useKey);
$("key").addEventListener("keydown", (ev) => { if (ev.key === "Enter") { ev.preventDefault(); useKey(); } });
$("key-forget").addEventListener("click", () => {
  operatorKey = null;
  $("key").value = "";
  showKeyState("Key forgotten.");
  if (current) select(current, currentFormValues());
});

// ---------------------------------------------------------------- keyboard

$("filter").addEventListener("input", renderList);
$("filter").addEventListener("keydown", (ev) => {
  if (ev.key === "Escape") { $("filter").value = ""; renderList(); }
  else if (ev.key === "Enter") {
    ev.preventDefault();
    const first = $("list").querySelector("li button");
    if (first) first.click();
  }
});

document.addEventListener("keydown", (ev) => {
  const typing = ev.target.closest("input, textarea, select");
  if (ev.key === "/" && !typing && !ev.ctrlKey && !ev.metaKey) {
    ev.preventDefault();
    $("filter").focus();
    $("filter").select();
  } else if (ev.key === "Enter" && (ev.ctrlKey || ev.metaKey) && current && ev.target.closest("#detail")) {
    ev.preventDefault();
    send();
  }
});

$("host").textContent = location.host;
updateBudget();
loadEndpoints();

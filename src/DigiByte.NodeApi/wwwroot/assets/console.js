// Test console (specs/038, User Stories 2 and 3).
// - The endpoint list comes from the API's own OpenAPI document (FR-007).
// - Read-only: routes tagged x-nodeapi-effect "change" can't be sent (FR-016); the server refuses them too.
// - Every request goes to this same address and carries X-NodeApi-Console: 1 (FR-013, FR-022).
// - The operator key lives in one variable in this module only: never stored, never in history or copied commands (FR-014).
// Writes with textContent only.

const HISTORY_MAX = 20;
const DISPLAY_MAX_CHARS = 200_000;
const KEY_PLACEHOLDER = "<OPERATOR_KEY>";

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

let operatorKey = null; // this tab only
let endpoints = [];
let current = null;
let lastResponse = null;
const history = [];

// ---------------------------------------------------------------- endpoint list

function describe(path, method, op) {
  const params = (op.parameters || [])
    .filter((p) => p.in === "path" || p.in === "query")
    .map((p) => ({
      name: p.name,
      in: p.in,
      type: (p.schema && (p.schema.type || (Array.isArray(p.schema.type) ? p.schema.type[0] : null))) || "string",
      required: p.in === "path" || !!p.required,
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
  } catch (e) {
    status.textContent = `Couldn't load the endpoint list (${e.message}).`;
  }
}

function renderList() {
  const q = $("filter").value.trim().toLowerCase();
  const list = $("list");
  list.replaceChildren();
  const shown = endpoints.filter(
    (e) => !q || e.path.toLowerCase().includes(q) || e.summary.toLowerCase().includes(q) || e.area.toLowerCase().includes(q),
  );
  let area = null;
  let ul = null;
  for (const e of shown) {
    if (e.area !== area) {
      area = e.area;
      list.append(el("h3", { text: area }));
      ul = el("ul");
      list.append(ul);
    }
    const tags = el("span", { class: "tags" });
    if (e.effect === "change") tags.append(el("span", { class: "tag change", text: "change" }));
    if (e.access !== "public") tags.append(el("span", { class: "tag locked", text: e.access }));
    const btn = el(
      "button",
      { type: "button", title: e.summary, onclick: () => select(e) },
      el("span", { class: `method ${e.method.toLowerCase()}`, text: e.method }),
      el("span", { class: "path", text: e.path.replace(/^\/api/, "") }),
      tags,
    );
    if (current === e) btn.setAttribute("aria-current", "true");
    ul.append(el("li", {}, btn));
  }
  if (shown.length === 0) list.append(el("p", { class: "muted small", text: "No endpoint matches." }));
  $("list-status").textContent = shown.length === endpoints.length
    ? `${endpoints.length} endpoints`
    : `${shown.length} of ${endpoints.length} endpoints`;
}

// ---------------------------------------------------------------- detail

function select(e, values) {
  current = e;
  $("response").classList.add("hidden"); // an answer belongs to the endpoint that was sent, not the one now open
  renderList();
  const d = $("detail");
  d.replaceChildren();

  const tags = el("span", { class: "tags" });
  tags.append(el("span", { class: e.effect === "change" ? "tag change" : "tag", text: e.effect }));
  tags.append(el("span", { class: e.access === "public" ? "tag" : "tag locked", text: e.access }));
  d.append(
    el("h2", {}, el("span", { class: `method ${e.method.toLowerCase()}`, text: e.method }), el("span", { class: "mono", text: e.path }), tags),
  );
  if (e.summary) d.append(el("p", { class: "muted flush", text: e.summary }));

  if (e.effect === "change") {
    d.append(el("p", { class: "notice readonly", text: "Read-only console: this request changes the node or its wallet, so it cannot be sent from here. You can still copy it as a command and run it from a terminal." }));
  } else if (e.access !== "public" && !operatorKey) {
    d.append(el("p", { class: "notice locked", text: `Locked: this ${e.access} endpoint needs the operator key. Without it the API will refuse the request.` }));
  }

  const form = el("form", { class: "fields", novalidate: "" });
  form.addEventListener("submit", (ev) => { ev.preventDefault(); send(); });
  for (const p of e.parameters) {
    const id = `p-${p.in}-${p.name}`;
    const input = el("input", { id, name: p.name, "data-in": p.in, autocomplete: "off", spellcheck: "false" });
    if (values && values.params && values.params[p.name] !== undefined) input.value = values.params[p.name];
    form.append(
      el(
        "div",
        {},
        el("label", { for: id, text: `${p.name} (${p.in}, ${p.type}${p.required ? ", required" : ""})` }),
        input,
        el("div", { class: "field-error", id: `${id}-err`, role: "alert" }),
      ),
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
      el("div", {}, el("label", { for: "body", text: `Request body (JSON${e.bodyRequired ? ", required" : ""})` }), ta,
        el("div", { class: "field-error", id: "body-err", role: "alert" })),
    );
  }

  const actions = el("div", { class: "actions" });
  if (e.effect !== "change") actions.append(el("button", { type: "submit", class: "primary", text: "Send" }));
  actions.append(el("button", { type: "button", text: "Copy as command", onclick: copyCommand }));
  actions.append(el("span", { id: "copy-status", class: "muted small", role: "status" }));
  form.append(actions);
  d.append(form);

  const first = form.querySelector("input, textarea, button");
  if (first && !values) first.focus({ preventScroll: true });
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

// ---------------------------------------------------------------- send

async function send(replay) {
  const e = current;
  if (!e || e.effect === "change") return; // never sent from here (FR-016)
  const form = replay || readForm();
  if (!form) return;

  const url = buildUrl(e, form.params);
  const headers = { "X-NodeApi-Console": "1", Accept: "application/json" };
  const usedKey = !!operatorKey && e.access !== "public";
  if (usedKey) headers["X-NodeApi-Key"] = operatorKey;
  if (form.body) headers["Content-Type"] = "application/json";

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
  }
  showResponse(entry);
  addHistory(entry);
}

function showResponse(r) {
  lastResponse = r;
  const box = $("response");
  box.classList.remove("hidden");
  const isError = r.status === "network-error" || r.status >= 400;
  box.classList.toggle("is-error", isError);

  setText("res-status", r.status === "network-error" ? "No response" : `${r.status} ${r.statusText || ""}`.trim());
  $("res-status").className = `badge ${isError ? "bad" : "ok"}`;
  setText("res-time", `${r.durationMs} ms`);

  let shown = r.response;
  let kind = "";
  let parsed = null;
  if (r.contentType.includes("json")) {
    try {
      parsed = JSON.parse(r.response);
      shown = JSON.stringify(parsed, null, 2);
      kind = "JSON";
    } catch { kind = "not valid JSON, shown as text"; }
  } else if (r.status !== "network-error") {
    kind = r.response ? "not JSON, shown as text" : "empty body";
  }

  if (r.status === 429 && parsed && typeof parsed.retryAfterSeconds === "number") {
    kind = `Console limit reached: wait ${parsed.retryAfterSeconds} s before sending again.`;
  } else if ((r.status === 401 || r.status === 503) && r.endpoint.access !== "public" && !r.usedKey) {
    kind = "This endpoint needs the operator key.";
  } else if (r.status === 403 && parsed && parsed.error === "read-only console") {
    kind = "Refused: the console is read-only.";
  }
  setText("res-kind", kind);

  if (shown.length > DISPLAY_MAX_CHARS) {
    shown = `${shown.slice(0, DISPLAY_MAX_CHARS)}\n\n… ${(shown.length - DISPLAY_MAX_CHARS).toLocaleString("en-US")} more characters. Use Download for the full response.`;
  }
  setText("res-body", shown);
  setText("res-headers", r.headers.map(([k, v]) => `${k}: ${v}`).join("\n"));
  $("res-body").classList.remove("collapsed");
  $("res-collapse").textContent = "Collapse";
  $("res-collapse").setAttribute("aria-pressed", "false");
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
    const bad = h.status === "network-error" || h.status >= 400;
    ol.append(
      el(
        "li",
        {},
        el("span", { class: `badge ${bad ? "bad" : "ok"}`, text: String(h.status) }),
        el("span", { class: `method ${h.endpoint.method.toLowerCase()}`, text: h.endpoint.method }),
        el("span", { class: "path", text: h.url }),
        el("span", { class: "muted", text: `${h.durationMs} ms · ${h.sentAt.toLocaleTimeString("en-US")}${h.usedKey ? " · with key" : ""}` }),
        el("button", { type: "button", text: "Show", onclick: () => { select(h.endpoint, h); showResponse(h); } }),
        el("button", { type: "button", text: "Re-run", onclick: () => { select(h.endpoint, h); send({ params: h.params, body: h.body }); } }),
      ),
    );
  }
}

// ---------------------------------------------------------------- copy as command

const shq = (s) => `'${String(s).replace(/'/g, `'\\''`)}'`;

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
  const cmd = parts.join(" ");
  const status = $("copy-status");
  navigator.clipboard.writeText(cmd).then(
    () => { status.textContent = "Copied."; },
    () => { status.textContent = cmd; },
  );
}

// ---------------------------------------------------------------- response controls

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

function useKey() {
  const input = $("key");
  const v = input.value.trim();
  input.value = ""; // the field never keeps it
  if (!v) return;
  operatorKey = v;
  $("key-status").textContent = "Key set for this tab. It is sent only with operator and wallet-scoped requests.";
  if (current) select(current);
}

$("key-set").addEventListener("click", useKey);
$("key").addEventListener("keydown", (ev) => { if (ev.key === "Enter") { ev.preventDefault(); useKey(); } });
$("key-forget").addEventListener("click", () => {
  operatorKey = null;
  $("key").value = "";
  $("key-status").textContent = "Key forgotten.";
  if (current) select(current);
});

$("filter").addEventListener("input", renderList);

loadEndpoints();

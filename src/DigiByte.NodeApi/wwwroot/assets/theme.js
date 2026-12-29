// Light/dark switch for the status page and console (specs/038).
// Cycles System → Light → Dark. The choice lasts for this tab only: like the rest of these pages it stores
// nothing in the browser, so a reload goes back to the device's own setting.

const MODES = ["system", "light", "dark"];
const LABELS = { system: "System theme", light: "Light theme", dark: "Dark theme" };

let mode = "system";

function apply() {
  const root = document.documentElement;
  if (mode === "system") root.removeAttribute("data-theme");
  else root.setAttribute("data-theme", mode);

  const btn = document.getElementById("theme");
  if (!btn) return;
  btn.dataset.mode = mode;
  const next = MODES[(MODES.indexOf(mode) + 1) % MODES.length];
  btn.lastChild.textContent = LABELS[mode].replace(" theme", "");
  btn.setAttribute("aria-label", `${LABELS[mode]}. Switch to ${LABELS[next].toLowerCase()}.`);
  btn.title = `${LABELS[mode]} (this tab only). Click for ${LABELS[next].toLowerCase()}.`;
}

// The nameplate says which node this is, on every page.
const host = document.getElementById("host");
if (host) host.textContent = location.host;

const btn = document.getElementById("theme");
if (btn) {
  btn.addEventListener("click", () => {
    mode = MODES[(MODES.indexOf(mode) + 1) % MODES.length];
    apply();
  });
  apply();
}

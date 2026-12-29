// Parts that open and close (status and vaults pages): the "?" keys with their explanations, and on a phone the
// panels folded down to their headline. A key says what it opens with aria-controls and whether it's open with
// aria-expanded. Nothing is remembered.

/** Opens or closes a folded panel. Only a narrow screen shows it folded (node.css). */
export function setFold(key, open) {
  key.setAttribute("aria-expanded", String(open));
  const word = open ? "Hide" : "Show";
  const name = `${word} ${key.dataset.name}`;
  key.textContent = key.classList.contains("wide") ? name : word;
  key.setAttribute("aria-label", name);
  document.getElementById(key.getAttribute("aria-controls")).classList.toggle("folded", !open);
}

/** Opens a panel by itself when it has something to say, unless someone has already used its key. */
export function openFold(id) {
  const key = document.querySelector(`.fold-key[aria-controls="${id}"]`);
  if (key && !key.dataset.used && key.getAttribute("aria-expanded") === "false") setFold(key, true);
}

document.addEventListener("click", (ev) => {
  // A link to a folded part opens it too.
  const jump = ev.target.closest('a[href^="#"]');
  const fold = jump && document.querySelector(`.fold-key[aria-controls="${CSS.escape(jump.hash.slice(1))}"]`);
  if (fold) { fold.dataset.used = "1"; setFold(fold, true); }
  const key = ev.target.closest(".fold-key, .help-key");
  if (!key) return;
  const open = key.getAttribute("aria-expanded") !== "true";
  if (key.classList.contains("fold-key")) {
    key.dataset.used = "1";
    setFold(key, open);
  } else {
    key.setAttribute("aria-expanded", String(open));
    document.getElementById(key.getAttribute("aria-controls")).classList.toggle("hidden", !open);
  }
});

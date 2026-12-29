// "Tell me when it unlocks" on a vault's page: one browser notification while the page stays open, asked for by a click.
// Nothing leaves the browser and nothing is remembered: closing or reloading the page turns it off.

const SOON_BLOCKS = 7 * 5760; // only offered in the last week of a lock: nobody keeps a page open for months

let key, note;
let watching = false;

function say(text) { note.textContent = text; }

/** A phone browser may know Notification and still refuse to make one from a page. */
function notify(title, body) {
  try {
    const n = new Notification(title, { body, icon: "/assets/digidollar-logo-64.png", tag: location.pathname });
    n.addEventListener("click", () => { window.focus(); n.close(); });
    return true;
  } catch { return false; }
}

function set(on) {
  watching = on;
  key.setAttribute("aria-pressed", String(on));
  key.textContent = on ? "Stop the alert" : "Tell me when it unlocks";
}

export function startUnlockAlert(button, status) {
  key = button;
  note = status;
  key.addEventListener("click", async () => {
    if (watching) { set(false); say(""); return; }
    const allowed = await Notification.requestPermission();
    if (allowed !== "granted") { say("Your browser is blocking alerts from this page. You can allow them in its site settings."); return; }
    if (!notify("Alert is on", "You'll get one like this when the vault unlocks.")) { say("This browser can't show alerts from a page."); return; }
    set(true);
    say("On while this page stays open.");
  });
}

/** Each reading of the vault: shows or hides the key, and tells whoever asked once the lock is over. */
export function checkUnlockAlert(v, amount) {
  if (watching && v.state !== "open") {
    set(false);
    say("");
    notify(v.state === "redeemed" ? "Vault redeemed" : "Vault unlocked",
      v.state === "redeemed" ? `The ${amount} vault has been redeemed.` : `The ${amount} vault can be redeemed now.`);
  }
  const offer = "Notification" in window && v.state === "open" && v.blocksToUnlock <= SOON_BLOCKS;
  document.getElementById("d-alert-row").classList.toggle("hidden", !offer);
}

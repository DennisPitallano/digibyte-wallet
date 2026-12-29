// A transaction looked up on the status page: whether it's in a block yet, which one, and what it moves. From the API's
// public transaction endpoint, only when someone asks. Writes with textContent only.

import { txKind } from "./block.js";

const $ = (id) => document.getElementById(id);
const int = (n) => n.toLocaleString("en-US");
const dgb = (n) => `${n.toLocaleString("en-US", { maximumFractionDigits: n >= 1 ? 4 : 8 })} DGB`;
const plural = (n, word) => `${int(n)} ${word}${n === 1 ? "" : "s"}`;
const EXPLORER = "https://digiexplorer.info/tx/";

/** The page of the vault a DigiDollar mint made (always its output 0) or a redeem opened (always its first input). */
function vaultOf(tx, reward) {
  const kind = reward ? "" : txKind(tx, 1);
  if (kind === "DigiDollar mint") return `/vaults/${tx.txid}/0`;
  return kind === "DigiDollar redeem" && tx.vin[0] ? `/vaults/${tx.vin[0].txid}/${tx.vin[0].vout}` : null;
}

/** `tipHeight` gives the newest block's height; `openBlock` opens a block by hash; `onChange` hears the open txid, or null. */
export function createTxBox({ fmtAge, fmtSize, tipHeight, openBlock, onChange }) {
  let tx = null; // the open transaction
  let asked = null; // the last one asked for, so a slow answer can't replace a newer one

  async function read(txid) {
    const res = await fetch(`/api/tx/${txid}`, { cache: "no-store" });
    if (res.status === 400 || res.status === 404) return null;
    if (!res.ok) throw new Error(String(res.status));
    const t = await res.json();
    return t && Array.isArray(t.vout) && Array.isArray(t.vin) ? t : null;
  }

  function close() {
    asked = tx = null;
    $("tx-box").classList.add("hidden");
    onChange(null);
  }

  function draw() {
    const confirmed = !!tx.blockhash && tx.confirmations > 0;
    const reward = tx.vin.some((i) => i.coinbase !== undefined);
    $("tx-box").dataset.tone = confirmed ? "ok" : "warn";
    $("tx-title").textContent = confirmed ? "Confirmed" : "Waiting for a block";
    $("tx-kind").textContent = txKind(tx, reward ? 0 : 1);
    $("tx-conf").textContent = confirmed ? int(tx.confirmations) : "0";
    $("tx-conf-note").textContent = confirmed ? "blocks, counting its own" : "miners haven't picked it up yet";
    const tip = tipHeight();
    $("tx-block").textContent = !confirmed ? "none yet" : tip ? int(tip - tx.confirmations + 1) : "mined";
    const time = tx.blocktime || tx.time;
    $("tx-block-note").textContent = confirmed && time ? `${fmtAge(Math.max(0, Date.now() / 1000 - time))}` : "";
    $("tx-amount").textContent = dgb(tx.vout.reduce((sum, o) => sum + (o.value || 0), 0));
    $("tx-amount-note").textContent = reward ? "new coins and fees" : "with any change sent back";
    $("tx-parts").textContent = `${reward ? "Reward" : plural(tx.vin.length, "input")}, ${plural(tx.vout.length, "output")}`;
    $("tx-size").textContent = fmtSize(tx.vsize || tx.size);
    $("tx-id").textContent = tx.txid;
    $("tx-explorer").href = EXPLORER + tx.txid;
    $("tx-open-block").classList.toggle("hidden", !confirmed);
    const vault = confirmed ? vaultOf(tx, reward) : null;
    $("tx-vault").classList.toggle("hidden", !vault);
    if (vault) $("tx-vault").href = vault; else $("tx-vault").removeAttribute("href");
    $("tx-box").classList.remove("hidden");
  }

  /** Shows a transaction if the node knows it. False when it doesn't; throws when it couldn't be asked. */
  async function show(txid) {
    asked = txid;
    const found = await read(txid);
    if (asked !== txid) return true; // something else was asked for meanwhile
    if (!found) { asked = null; return false; }
    tx = found;
    draw();
    onChange(tx.txid);
    return true;
  }

  $("tx-close").addEventListener("click", close);
  $("tx-open-block").addEventListener("click", () => { const hash = tx.blockhash; close(); openBlock(hash); });
  $("tx-link").addEventListener("click", async () => {
    try {
      await navigator.clipboard.writeText(`${location.origin}${location.pathname}#tx/${tx.txid}`);
      $("tx-link").textContent = "Copied";
      setTimeout(() => { $("tx-link").textContent = "Copy link"; }, 2000);
    } catch { /* the address bar has it */ }
  });

  return {
    show,
    close,
    openId: () => (tx ? tx.txid : null),
    /** A new block may have taken it in, or buried it deeper: ask again while it's open. */
    async refresh() {
      if (!tx) return;
      const id = tx.txid;
      try {
        const now = await read(id);
        if (now && tx && tx.txid === id) { tx = now; draw(); }
      } catch { /* the last answer stays */ }
    },
  };
}

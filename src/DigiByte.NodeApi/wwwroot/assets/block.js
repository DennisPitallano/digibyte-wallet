// The opened block under the chain (status page): what one block holds, from the API's public block endpoint.
// Fetched only when someone opens a block. Writes with textContent only; the miner's tag is the miner's own text.

import { drawLcd } from "./lcd.js";

const $ = (id) => document.getElementById(id);
const MAX_WEIGHT = 4_000_000; // the most a block may weigh
const FIRST_ROWS = 6;
const MOST_ROWS = 100;
const KEEP = 40; // blocks remembered on this page

const isNum = (v) => typeof v === "number" && isFinite(v);
const int = (n) => n.toLocaleString("en-US");
const dgb = (n) => `${n.toLocaleString("en-US", { maximumFractionDigits: n >= 1 ? 4 : 8 })} DGB`;
const plural = (n, word) => `${int(n)} ${word}${n === 1 ? "" : "s"}`;
const total = (tx) => tx.vout.reduce((sum, o) => sum + (o.value || 0), 0);

function el(tag, cls, text) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  if (text !== undefined) node.textContent = text;
  return node;
}

/** The readable text a miner or pool left in the reward's input, such as "/Mining-Dutch/"; null when there's none. */
export function minerTag(hex) {
  let text = "";
  for (let i = 0; i + 1 < (hex || "").length; i += 2) {
    const c = parseInt(hex.slice(i, i + 2), 16);
    text += c >= 0x20 && c <= 0x7e ? String.fromCharCode(c) : "\n";
  }
  const runs = text.split("\n").map((r) => r.trim()).filter((r) => r.length >= 5 && (r.match(/[a-z]/gi) || []).length >= 4);
  const signed = runs.map((r) => (r.match(/\/[^/]{3,}.*/) || [])[0]).find(Boolean);
  const tag = signed || runs.sort((a, b) => b.length - a.length)[0];
  return tag ? tag.slice(0, 48) : null;
}

/** DigiDollar marks its transactions in the version: 0x0770 in the low half, the kind in the top byte. */
export function txKind(tx, index) {
  if (index === 0) return "Reward";
  const v = tx.version >>> 0;
  if ((v & 0xffff) !== 0x0770) return "Payment";
  return { 1: "DigiDollar mint", 2: "DigiDollar transfer", 3: "DigiDollar redeem" }[v >>> 24] || "DigiDollar";
}

/** `tools` are the status page's own formatters; `onChange` hears which block is open, or null. */
export function createBlockBox({ algoName, algoClass, fmtAge, fmtSize, onChange }) {
  const seen = new Map(); // hash → block, oldest first
  let open = null; // hash of the block that's open
  let block = null; // its contents, once they're here
  let tip = null; // the newest reading's blocks and time
  let allRows = false;

  /** `ref` is a hash or a height; kept by hash, since a height can change its block. */
  async function fetchBlock(ref) {
    const res = await fetch(`/api/blockchain/block/${ref}`, { cache: "no-store" });
    if (!res.ok) throw new Error(String(res.status));
    const b = await res.json();
    if (!b || !Array.isArray(b.tx) || !b.tx.length) throw new Error("empty");
    seen.delete(b.hash);
    seen.set(b.hash, b);
    if (seen.size > KEEP) seen.delete(seen.keys().next().value);
    return b;
  }

  function say(text, failed) {
    $("bb-status").textContent = text;
    $("bb-status").classList.toggle("is-bad", !!failed);
    $("bb-retry").classList.toggle("hidden", !failed);
  }

  /** Opens a block by hash or height. `brief` is what the chain already knows of it, shown until the rest is in. */
  async function show(ref, brief) {
    open = ref;
    allRows = false;
    block = seen.get(ref) || null;
    onChange(ref);
    $("block-box").classList.remove("hidden");
    if (block) { draw(); return; }
    if (brief) drawHead(brief.height, brief.algo, brief.time);
    else blankHead(ref);
    $("block-box").classList.add("waiting");
    $("bb-newer").disabled = $("bb-older").disabled = true;
    say("Reading the block…");
    try {
      const b = await fetchBlock(ref);
      if (open !== ref) return; // another block was opened meanwhile
      block = b;
      open = b.hash;
      if (ref !== b.hash) onChange(b.hash);
      draw();
    } catch (e) {
      if (open !== ref) return;
      if (e.message === "400" || e.message === "404") say(/^[0-9a-f]{64}$/.test(ref) ? "This node knows no block or transaction with that ID." : "This node has no block at that height yet.");
      else say(e.message === "429" ? "Too many requests just now. Wait a moment and try again." : "The node didn't answer for this block.", true);
    }
  }

  function close() {
    open = block = null;
    $("block-box").classList.add("hidden");
    say("");
    onChange(null);
  }

  /** Until a block that was looked up is in: its height if that's what was asked for, and nothing of the one before. */
  function blankHead(ref) {
    const height = /^\d{1,9}$/.test(ref) ? int(Number(ref)) : null;
    $("block-box").className = "block-box algo-other";
    $("bb-title").textContent = height ? `Block ${height}` : "Block";
    drawLcd("bb-height", height || "--,---,---");
    $("bb-algo").textContent = "";
    $("bb-age").textContent = "";
    delete $("bb-age").dataset.time;
  }

  function drawHead(height, algo, time) {
    $("block-box").className = `block-box ${algoClass(algo)}`;
    $("bb-title").textContent = `Block ${int(height)}`;
    drawLcd("bb-height", int(height));
    $("bb-algo").textContent = algoName(algo);
    $("bb-age").dataset.time = String(time);
    drawAge();
  }

  function drawAge() {
    const time = Number($("bb-age").dataset.time);
    const now = tip ? tip.now : Date.now() / 1000;
    $("bb-age").textContent = `${fmtAge(Math.max(0, now - time))} · ${new Date(time * 1000).toLocaleString("en-US", { month: "short", day: "numeric", hour: "numeric", minute: "2-digit", second: "2-digit" })}`;
  }

  function draw() {
    const b = block;
    drawHead(b.height, b.pow_algo, b.time);
    say("");
    const [reward, ...rest] = b.tx;
    const fees = rest.every((t) => isNum(t.fee)) ? rest.reduce((sum, t) => sum + t.fee, 0) : null;

    $("bb-reward").textContent = dgb(total(reward));
    $("bb-reward-note").textContent = !rest.length ? "all new coins" : fees === null ? "new coins and fees" : `${dgb(fees)} of it from fees`;
    $("bb-txs").textContent = int(b.nTx);
    $("bb-txs-note").textContent = rest.length ? `${plural(rest.length, "transaction")} besides the reward` : "only the miner's reward";
    $("bb-size").textContent = fmtSize(b.size);
    const full = b.weight / MAX_WEIGHT;
    $("bb-size-note").textContent = full < 0.001 ? "less than 0.1% full" : `${(full * 100).toFixed(1)}% full`;
    $("bb-full").style.setProperty("--w", String(Math.min(1, full)));
    $("bb-diff").textContent = b.difficulty.toLocaleString("en-US", { maximumFractionDigits: b.difficulty < 100 ? 2 : 0 });
    const tag = minerTag(reward.vin[0] && reward.vin[0].coinbase);
    $("bb-tag").textContent = tag || "none";
    const oracle = reward.vout.some((o) => o.scriptPubKey && /^OP_RETURN OP_ORACLE\b/.test(o.scriptPubKey.asm || ""));
    $("bb-oracle").textContent = oracle ? "in this block" : "not in this block";
    $("bb-hash").textContent = b.hash;
    $("bb-older").disabled = !b.previousblockhash;
    drawDepth();
    drawRows();
  }

  /** What changes as the chain grows: how deep the block is, and whether a newer one can be opened. */
  function drawDepth() {
    const b = block;
    const now = tip && tip.blocks.find((x) => x.height === b.height);
    const replaced = b.confirmations < 0 || !!(now && now.hash !== b.hash);
    const top = Math.max(b.height + b.confirmations - 1, tip && tip.blocks[0] ? tip.blocks[0].height : 0);
    $("bb-conf").textContent = replaced ? "Replaced" : int(top - b.height + 1);
    $("bb-conf").classList.toggle("is-bad", replaced);
    $("bb-conf-note").textContent = replaced ? "another block took its place" : top === b.height ? "the newest block" : "counting this block";
    $("bb-newer").disabled = !newerHash();
  }

  function newerHash() {
    const next = tip && tip.blocks.find((x) => x.height === block.height + 1);
    return next ? next.hash : block.nextblockhash || null;
  }

  function drawRows() {
    const count = Math.min(block.tx.length, allRows ? MOST_ROWS : FIRST_ROWS);
    $("bb-list").replaceChildren(...block.tx.slice(0, count).map((tx, i) => {
      const li = el("li");
      const kind = txKind(tx, i);
      li.append(el("span", `tag${kind.startsWith("DigiDollar") ? " dd" : ""}`, kind));
      const link = el("a", "mono", `${tx.txid.slice(0, 10)}…${tx.txid.slice(-6)}`);
      link.href = `#tx/${tx.txid}`; // the status page opens it in place of this block
      link.title = tx.txid;
      link.setAttribute("aria-label", `${link.textContent}, ${kind}: open this transaction`);
      li.append(link, el("span", "amount", dgb(total(tx))));
      li.append(el("span", "more", i === 0
        ? `paid to ${plural(tx.vout.filter((o) => o.value > 0).length, "output")}`
        : `${int(tx.vin.length)} in, ${int(tx.vout.length)} out${isNum(tx.fee) ? ` · fee ${dgb(tx.fee)}` : ""} · ${fmtSize(tx.vsize)}`));
      return li;
    }));
    const left = block.tx.length - count;
    const btn = $("bb-all");
    btn.classList.toggle("hidden", left <= 0 || allRows);
    btn.textContent = block.tx.length > MOST_ROWS ? `Show the first ${MOST_ROWS}` : `Show all ${int(block.tx.length)}`;
    $("bb-list-note").textContent = left > 0 && allRows ? `${plural(left, "more transaction")} not shown.`
      : block.tx.length > 1 ? "Amounts include any change sent back." : "";
  }

  $("bb-newer").addEventListener("click", () => { const hash = block && newerHash(); if (hash) show(hash); });
  $("bb-older").addEventListener("click", () => { if (block && block.previousblockhash) show(block.previousblockhash); });
  $("bb-close").addEventListener("click", close);
  $("bb-retry").addEventListener("click", () => show(open));
  $("bb-all").addEventListener("click", () => {
    allRows = true;
    const from = $("bb-list").children.length;
    drawRows();
    $("bb-list").children[from].querySelector("a").focus(); // the button is gone: carry on at the first new row
  });
  const copies = (id, textOf) => {
    const label = $(id).textContent;
    $(id).addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(textOf());
        $(id).textContent = "Copied";
        setTimeout(() => { $(id).textContent = label; }, 2000);
      } catch { /* the hash is on screen, and the link in the address bar, to copy by hand */ }
    });
  };
  copies("bb-copy", () => block.hash);
  copies("bb-link", () => `${location.origin}${location.pathname}#block/${block.hash}`);

  return {
    /** Opens a block of the chain, or closes it when it's the one already open. */
    toggle(brief) { if (open === brief.hash) close(); else show(brief.hash, brief); },
    show,
    close,
    openHash: () => open,
    /** A new reading: the open block may be deeper now, or replaced. */
    update(blocks, now) {
      tip = { blocks, now };
      if (!open || !$("bb-age").dataset.time) return;
      drawAge();
      if (block) drawDepth();
    },
  };
}

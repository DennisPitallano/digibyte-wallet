// Seven-segment displays (status and vaults pages). The page has the digit as <template id="seg-digit">; node.css draws it.
// Each display is decoration: the plain text next to it is for screen readers.

// Which segments (a b c d e f g) each character lights.
const SEGMENTS = {
  0: "1111110", 1: "0110000", 2: "1101101", 3: "1111001", 4: "0110011", 5: "1011011", 6: "1011111", 7: "1110000",
  8: "1111111", 9: "1111011", "-": "0000001",
};
const MARKS = { ",": "comma-mark", ":": "colon-mark", ".": "point-mark" };

/** Shows digits, dashes, commas, colons and points; $ and % as small signs beside them. */
export function drawLcd(id, text) {
  const box = document.getElementById(id);
  if (box.dataset.text === text) return;
  const shape = text.replace(/[^,:.$%]/g, "0");
  if (box.dataset.shape !== shape) {
    box.dataset.shape = shape;
    box.replaceChildren(...[...shape].map((ch) => {
      if (ch === "0") return document.getElementById("seg-digit").content.firstElementChild.cloneNode(true);
      const mark = document.createElement("i");
      mark.className = MARKS[ch] || "sign-mark";
      if (!MARKS[ch]) mark.textContent = ch;
      return mark;
    }));
  }
  box.dataset.text = text;
  [...text].forEach((ch, i) => {
    const lit = SEGMENTS[ch];
    if (lit) [...box.children[i].children].forEach((seg, k) => seg.classList.toggle("on", lit[k] === "1"));
  });
}

const two = (n) => String(n).padStart(2, "0");

/** 75 → "01:15"; an hour or more → "1:02:05". */
export function fmtClock(seconds) {
  const t = Math.max(0, Math.floor(seconds));
  const h = Math.floor(t / 3600);
  return `${h ? `${h}:` : ""}${two(Math.floor((t % 3600) / 60))}:${two(t % 60)}`;
}

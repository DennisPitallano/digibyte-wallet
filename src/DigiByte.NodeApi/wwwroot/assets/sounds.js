// The node's and the vaults' sounds (status and vaults pages). On unless someone turns them off, for this page only: like the rest of
// these pages it stores nothing in the browser. Every sound is made here, so there are no audio files to load.

let audio = null; // made on the first click: browsers allow no sound before one
let master = null;
let on = true;

/** One note: `at` seconds from now, `length` seconds long. `to` slides the pitch. */
function note(hz, { at = 0, length = 0.2, volume = 1, type = "sine", to = null } = {}) {
  const start = audio.currentTime + 0.01 + at;
  const osc = audio.createOscillator();
  const gain = audio.createGain();
  osc.type = type;
  osc.frequency.setValueAtTime(hz, start);
  if (to) osc.frequency.exponentialRampToValueAtTime(to, start + length);
  gain.gain.setValueAtTime(0.0001, start);
  gain.gain.exponentialRampToValueAtTime(volume, start + 0.008);
  gain.gain.exponentialRampToValueAtTime(0.0001, start + length);
  osc.connect(gain).connect(master);
  osc.start(start);
  osc.stop(start + length + 0.02);
}

// Each algorithm has its own note, all from one scale, so any run of blocks sounds right together.
const BLOCK_NOTES = { sha256d: 523.25, scrypt: 587.33, skein: 659.25, qubit: 783.99, odo: 880 };
const MOST_BLOCKS = 5;

const bolts = (at) => [0, 0.09, 0.18].forEach((d) => note(1250, { at: at + d, length: 0.04, volume: 0.35, type: "square", to: 500 }));
const VAULT_SOUNDS = {
  /** A new vault: the door shuts with a thud and the bolts go home. */
  minted: (at) => { note(130, { at, length: 0.35, volume: 1, type: "triangle", to: 55 }); bolts(at + 0.25); },
  /** A lock has run out: two clear notes. */
  ready: (at) => [659.25, 987.77].forEach((hz, i) => note(hz, { at: at + i * 0.13, length: 0.45, volume: 0.7 })),
  /** A vault redeemed: the bolts draw back and the door swings open. */
  redeemed: (at) => { bolts(at); note(196, { at: at + 0.28, length: 0.5, volume: 0.8, type: "triangle", to: 523.25 }); },
};

const SOUNDS = {
  /** A key pressed. */
  key: () => note(1900, { length: 0.035, volume: 0.35, type: "square", to: 900 }),
  on: () => [523.25, 659.25, 783.99].forEach((hz, i) => note(hz, { at: i * 0.07, length: 0.25, volume: 0.6 })),
  /** New blocks, oldest first: a bell each. */
  blocks: (algos) => algos.slice(-MOST_BLOCKS).forEach((algo, i) => {
    const hz = BLOCK_NOTES[algo] || BLOCK_NOTES.sha256d;
    note(hz, { at: i * 0.16, length: 0.7, volume: 0.8 });
    note(hz * 2, { at: i * 0.16, length: 0.35, volume: 0.25 });
  }),
  /** The node's state changed: to healthy, to needing patience, or to not answering. */
  ok: () => [392, 523.25, 783.99].forEach((hz, i) => note(hz, { at: i * 0.12, length: 0.4, volume: 0.8 })),
  warn: () => [587.33, 587.33].forEach((hz, i) => note(hz, { at: i * 0.18, length: 0.14, volume: 0.6, type: "triangle" })),
  bad: () => [392, 293.66, 196].forEach((hz, i) => note(hz, { at: i * 0.2, length: 0.4, volume: 0.9, type: "triangle" })),
  /** What happened to the vaults since the last look, one after the other. */
  vaults: (events) => events.forEach((name, i) => VAULT_SOUNDS[name](i * 0.9)),
};

export function play(name, detail) {
  if (on && audio && audio.state === "running") SOUNDS[name](detail);
}

/** Gets the sound going. Browsers allow it only from a click or key press. */
async function start() {
  if (!audio) {
    audio = new AudioContext();
    master = audio.createGain();
    master.gain.value = 0.14;
    master.connect(audio.destination);
  }
  await audio.resume();
}

// Sounds are on from the start, so the first click or key press anywhere on the page gets them going.
function firstTouch() {
  if (on) start();
  if (navigator.userActivation && !navigator.userActivation.hasBeenActive) return; // Escape, say, doesn't count
  for (const type of ["click", "keydown"]) document.removeEventListener(type, firstTouch, true);
}
for (const type of ["click", "keydown"]) document.addEventListener(type, firstTouch, true);

async function toggleSound() {
  on = !on;
  if (on) {
    await start();
    play("on");
  } else if (audio) await audio.suspend(); // cuts off anything still ringing
}

/** The sound key: turns the sounds on or off and shows which on the key itself. */
export async function switchSound(key) {
  await toggleSound();
  key.setAttribute("aria-pressed", String(on));
  key.title = on ? "Turn sounds off (S)" : "Turn sounds on (S)";
}

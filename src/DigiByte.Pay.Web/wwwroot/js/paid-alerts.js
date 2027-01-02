// "Tell me when I'm paid" (PaidAlerts.cs): a sound, a count in the tab's title and a browser notification while the
// dashboard is open. Off until the merchant turns it on, in this browser only.
const KEY = 'digipay.dash.paidAlerts:v1';
let audio = null;
let missed = 0;

export function isOn() {
    try { return localStorage.getItem(KEY) === '1'; } catch (_) { return false; }
}

/** granted, denied, default or unsupported. */
export function permission() {
    return typeof Notification === 'undefined' ? 'unsupported' : Notification.permission;
}

function readySound() {
    try {
        audio ??= new (window.AudioContext || window.webkitAudioContext)();
        if (audio.state === 'suspended') audio.resume();
    } catch (_) { /* no sound here */ }
}

function chime() {
    if (!audio || audio.state !== 'running') return;
    const now = audio.currentTime;
    [880, 1320].forEach((hz, i) => {
        const tone = audio.createOscillator(), level = audio.createGain(), at = now + i * 0.14;
        tone.frequency.value = hz;
        level.gain.setValueAtTime(0.0001, at);
        level.gain.exponentialRampToValueAtTime(0.2, at + 0.02);
        level.gain.exponentialRampToValueAtTime(0.0001, at + 0.3);
        tone.connect(level).connect(audio.destination);
        tone.start(at);
        tone.stop(at + 0.32);
    });
}

/** The title's own text node is changed, not replaced: Blazor keeps writing to that same node. */
export function countInTitle(count) {
    const text = document.querySelector('title')?.firstChild;
    if (!text) return;
    const plain = text.data.replace(/^\(\d+\) /, '');
    const wanted = count > 0 ? `(${count}) ${plain}` : plain;
    if (text.data !== wanted) text.data = wanted;
}

function seen() {
    if (document.visibilityState !== 'visible') return;
    missed = 0;
    countInTitle(0);
}

let listening = false;
/** Browsers only allow sound after a click or key on the page, so the first one gets it ready. */
export function listen() {
    if (listening) return;
    listening = true;
    document.addEventListener('visibilitychange', seen);
    for (const event of ['pointerdown', 'keydown']) document.addEventListener(event, readySound, { once: true, capture: true });
}

/** The switch is handled here, in the click itself: browsers don't ask for permission later than that. */
export function bindSwitch(button, page) {
    if (!button || button.dataset.bound) return;
    button.dataset.bound = '1';
    button.addEventListener('click', async () => {
        const on = !isOn();
        try { if (on) localStorage.setItem(KEY, '1'); else localStorage.removeItem(KEY); } catch (_) { /* this visit only */ }
        if (on) {
            listen();
            readySound();
            if (permission() === 'default') { try { await Notification.requestPermission(); } catch (_) { /* the sound still works */ } }
            chime();
        }
        await page.invokeMethodAsync('Switched', on);
    });
}

/** Tells about payments. Returns whether the merchant is looking at the page, which then says it itself. */
export function announce(text, count, href) {
    chime();
    if (document.visibilityState === 'visible') return true;
    missed += count;
    countInTitle(missed);
    if (permission() === 'granted') {
        try {
            const note = new Notification('You got paid', { body: text, icon: '/digipay-logo.svg', tag: 'digipay-paid' });
            note.onclick = () => { window.focus(); note.close(); location.assign(href); };
        } catch (_) { /* some phones only allow these from a service worker */ }
    }
    return false;
}

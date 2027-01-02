// "Suggest it" on the merchant map, and the page "Add your business" (specs/048 contracts/ui.md, FR-030, FR-031, FR-034, FR-041). The
// fields are in MapSuggestFields.razor. What is typed stays until it was sent, also when the dialog is closed. Nothing about the visitor is asked or added.
import { countryName, inCountry } from './card.js';
import { locate } from './here.js';
import { mount as mountPicker } from './pin-picker.js';
import { searchBox } from './search.js';
import { streetView } from './view.js';

/** What to correct, by the field's name in the API. */
export const PROBLEMS = {
    name: 'Enter the name, 2 to 60 characters.',
    category: 'Choose a category.',
    address: 'Enter the address, up to 200 characters.',
    town: 'Search for the town and choose it from the results.',
    pin: 'The pin is far from the town. Move it or remove it, or choose another town.',
    currency: 'Choose what the place takes.',
    proofUrl: 'Add a link that starts with https:// to a public page or post showing that it takes DigiByte. Without one DigiPay can\'t check it.',
    website: 'Enter a full address that starts with https://, or leave it empty.',
    logo: "This logo can't be used. Choose another one or remove it.",
    photo: "This photo can't be used. Choose another one or remove it.",
};

const secure = text => {
    try { return new URL(text).protocol === 'https:'; } catch { return false; }
};

/** People type "example.com" as often as the whole address. */
const fullLink = text => /^[^\s:/]+\.[^\s:/.]{2,}([/?#]\S*)?$/.test(text) ? `https://${text}` : text;
/** Buttons, which have no wrong value of their own. */
const BUTTONS = new Set(['pin', 'logo', 'photo']);

/** The first field that can't be right, or null. The API checks everything again. */
export function wrongField(s) {
    return s.name.length < 2 ? 'name' : !s.category ? 'category' : !s.address ? 'address' : !s.town ? 'town' : !s.dgb && !s.dd ? 'currency'
        : !secure(s.proofUrl) ? 'proofUrl' : s.website && !secure(s.website) ? 'website' : null;
}

/** What a visitor reads when a suggestion couldn't be taken. */
export const problem = status => status === 429 ? "You've sent several places already. Try again in an hour. What you typed stays here until you leave this page."
    : "This couldn't be sent right now. What you typed is still here. Try again later.";

/**
 * @param dialog the <dialog> with the form, or on a page of its own any element with it
 * @param options.towns finds towns, as for the map's own search box
 * @param options.send sends the suggestion; fails with an error that has `status` and, if there was one, the answer's `body`
 * @param options.done called after it was sent
 * @param options.show opens a place that is already on the map
 * @param options.changed called when something was typed or chosen, and when the form was emptied
 * @param options.closed called each time the dialog closes, to put the focus back
 */
export function suggestDialog(dialog, { signal, towns, send, done, show, changed = () => {}, closed = () => {} }) {
    const close = () => dialog.close?.();
    const form = dialog.querySelector('form');
    const part = name => dialog.querySelector(`[data-suggest-${name}]`);
    const field = name => part(`field-${name}`);
    const [error, submit, same, townNote] = ['error', 'send', 'same', 'town-note'].map(part);
    let town = null, sending = null, match = null;
    let country = null;    // the country it was opened for

    const value = name => field(name).value.trim();
    const read = () => ({
        name: value('name'), category: dialog.querySelector('[data-suggest-category]:checked')?.value ?? '', address: value('address'), town, pin,
        dgb: field('currency').checked, dd: part('dd').checked, proofUrl: fullLink(value('proofUrl')), website: fullLink(value('website')) || null,
    });
    function mark(name) {
        for (const key of Object.keys(PROBLEMS)) {
            if (BUTTONS.has(key)) continue;
            if (key === name) field(key).setAttribute('aria-invalid', 'true');
            else field(key).removeAttribute('aria-invalid');
        }
    }
    // Next to the field it is about, as the form is longer than a screen; otherwise above the button.
    const home = error.parentNode, next = error.nextSibling;
    function fail(text, name) {
        const box = name && field(name).closest?.('.field');
        if (box) box.append(error);
        else if (error.parentNode !== home) home.insertBefore(error, next);
        error.textContent = text;
        mark(name);
        if (!name) return;
        // Of the categories the first, as their group itself can't have the focus.
        (name === 'category' ? part('category') : field(name)).focus();
        error.scrollIntoView({ block: 'nearest' });
    }
    function ask(found) {
        match = found;
        same.hidden = !found;
        submit.hidden = !!found;
        if (!found) return;
        part('match-name').textContent = found.name;
        part('match-where').textContent = [found.address, countryName(found.cc)].filter(Boolean).join(', ');
        showQuestion();
    }
    function showQuestion() {
        part('yes').focus();
        // Focus alone shows only the first of the two answers on a phone.
        same.scrollIntoView({ block: 'nearest' });
    }

    // ----- The pin -----

    const [pinMap, pinTools, pinNote, here] = ['pin-map', 'pin-tools', 'pin-note', 'here'].map(part);
    let pin = null, picker = null, asked = 0;
    function showPinTools() {
        const look = part('pin-look');
        part('pin-remove').hidden = look.hidden = !pin;
        if (pin) look.href = streetView(pin);
    }
    function setPin(lat, lon, text = 'Pin placed.') {
        pin = lat === null ? null : { lat: Math.round(lat * 1e6) / 1e6, lon: Math.round(lon * 1e6) / 1e6 };
        showPinTools();
        pinNote.textContent = text;
        // What was wrong, or the question about a similar place, was about the form as it was.
        fail('');
        if (match) ask(null);
    }
    /** Shows the map, once: at the pin, or else at the town. False when this browser can't draw it. */
    function openMap() {
        pinMap.hidden = pinTools.hidden = false;
        showPinTools();
        return picker ??= mountPicker(pinMap, {
            invokeMethodAsync: async (what, lat, lon) => {
                if (what === 'OnPinMoved') setPin(lat, lon);
                else pinNote.textContent = "Some of the map couldn't load. You can still place the pin.";
            },
        }, pin ?? {}).catch(() => null).then(made => {
            if (made?.drawn() && !signal.aborted) return made;
            made?.dispose();
            closeMap();
            return null;
        });
    }
    function closeMap() {
        const old = picker;
        picker = null;
        pinMap.hidden = pinTools.hidden = true;
        old?.then(made => made?.dispose());
    }
    field('pin').addEventListener('click', async () => {
        if (!pin && !town) { fail('Choose the town first, so that the map can start there.', 'town'); return; }
        const made = await openMap();
        if (!made) { pinNote.textContent = "This browser can't show the map. You can send this without a pin."; return; }
        if (pin) made.show(pin.lat, pin.lon, 16, true);
        else {
            made.show(town.lat, town.lon, 13, false);
            pinNote.textContent = 'Zoom in and click the spot.';
        }
        pinMap.scrollIntoView({ block: 'nearest' });
    }, { signal });
    here.addEventListener('click', async () => {
        const mine = ++asked;
        pinNote.textContent = 'Finding where you are…';
        const spot = await locate();
        // Asked again, sent or left in the meantime.
        if (mine !== asked || signal.aborted) return;
        if (!spot) { pinNote.textContent = "Your location isn't available. Place the pin on the map instead."; return; }
        setPin(spot.lat, spot.lon, spot.metres > 50 ? `Pin placed, but your device may be off by ${spot.metres < 1000 ? `about ${Math.ceil(spot.metres / 10) * 10} m` : `about ${(spot.metres / 1000).toFixed(1)} km`}. Move it to the right spot.`
            : 'Pin placed where you are. Move it if needed.');
        const made = await openMap();
        if (mine !== asked || !pin) return;
        made?.show(pin.lat, pin.lon, 16, true);
        if (made) pinMap.scrollIntoView({ block: 'nearest' });
    }, { signal });
    part('pin-middle').addEventListener('click', async () => (await picker)?.placeInMiddle(), { signal });
    part('pin-remove').addEventListener('click', () => {
        asked++;
        closeMap();
        setPin(null, null, 'Pin removed.');
        field('pin').focus();
    }, { signal });

    searchBox(field('town'), part('towns'), {
        signal, prefix: 'map-suggest-option', names: () => [],
        towns: async (q, abort) => (await towns(q, abort)).filter(t => t.tz).sort((a, b) => (b.cc === country) - (a.cc === country)),
        failed: "Searching for towns isn't possible right now. Try again later. What you typed is still here.",
        say: (text, quiet = false) => { townNote.textContent = text; townNote.classList.toggle('sr-only', quiet); },
        cleared: () => {},
        choose({ town: { name, cc, lat, lon, region } }) {
            town = { name, cc, lat, lon };
            townNote.classList.remove('sr-only');
            townNote.textContent = [name, region, countryName(cc)].filter(Boolean).join(', ');
            if (!pin) picker?.then(made => made?.show(lat, lon, 13, false));
            changed();
        },
    });
    // Another text is another town, until one is chosen again.
    field('town').addEventListener('input', () => { town = null; }, { signal });
    // The question was about what was typed before.
    form.addEventListener('input', () => { fail(''); if (match) ask(null); changed(); }, { signal });
    part('cancel')?.addEventListener('click', close, { signal });
    dialog.addEventListener('close', () => {
        sending?.abort();
        sending = null;
        closed();
    }, { signal });
    signal.addEventListener('abort', () => { sending?.abort(); closeMap(); });

    async function post(sameAsChecked) {
        if (sending) return;
        const suggestion = read(), wrong = wrongField(suggestion);
        if (wrong) { fail(PROBLEMS[wrong], wrong); return; }
        fail('');
        const mine = sending = new AbortController();
        submit.setAttribute('aria-disabled', 'true');
        try {
            await send({ ...suggestion, sameAsChecked }, mine.signal);
            if (sending !== mine) return;
            sending = null;
            form.reset();
            town = null;
            townNote.textContent = '';
            asked++;
            closeMap();
            setPin(null, null, '');
            ask(null);
            changed();
            close();
            done();
        } catch (e) {
            // Closed in the meantime: there is nobody to tell.
            if (sending !== mine) return;
            sending = null;
            const wrong = e.body?.field;
            if (e.status === 409 && e.body?.match) ask(e.body.match);
            else if (e.status === 400 && wrong in PROBLEMS && field(wrong)) { ask(null); fail(PROBLEMS[wrong], wrong); }
            else fail(problem(e.status));
        } finally {
            if (!sending) submit.removeAttribute('aria-disabled');
        }
    }
    form.addEventListener('submit', e => {
        e.preventDefault();
        // Enter in a field while the question is open must not answer it.
        if (match) showQuestion();
        else post(false);
    }, { signal });
    part('no').addEventListener('click', () => post(true), { signal });
    part('yes').addEventListener('click', () => {
        const { id } = match;
        ask(null);
        close();
        show(id);
    }, { signal });

    return {
        /** What the form holds now, as it would be sent. */
        read,
        /** @param cc a country code: its towns then come first */
        open(cc = null) {
            fail('');
            ask(null);
            country = cc;
            const where = part('where');
            if (where) where.textContent = cc ? ` ${inCountry(cc)}` : '';
            if (!town) {
                townNote.classList.remove('sr-only');
                townNote.textContent = cc ? `Search for a town ${inCountry(cc)}.` : '';
            }
            dialog.showModal();
        },
    };
}

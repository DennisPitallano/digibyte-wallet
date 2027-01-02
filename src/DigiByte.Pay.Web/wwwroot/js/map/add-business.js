// "Add your business" (specs/048 FR-041, FR-044): the suggestion form of the merchant map as a page of its own, for owners, with a
// preview of their card and a logo and photo.
import { buildCard } from './card.js';
import { writeLink } from './filters.js';
import { suggestDialog } from './suggest-dialog.js';

const DATA = '/map/data';
const PICTURES = ['logo', 'photo'];
const JPEG = 'data:image/jpeg;base64,';

/** What the card of this business would say: as the API puts it together, without what only an operator can know. */
export function previewOf({ name, category, address, town, dgb, dd, website }, pictures = {}) {
    const known = town && address.toLowerCase().includes(town.name.toLowerCase());
    return {
        kind: 'place', name: name || 'Your business', cat: category, address: [address, !known && town?.name].filter(Boolean).join(', '), cc: town?.cc,
        dgb, dd, website, new: true, logo: pictures.logo, photo: pictures.photo,
    };
}

const asText = bytes => new Promise((done, failed) => {
    const reader = new FileReader();
    reader.onload = () => done(reader.result);
    reader.onerror = () => failed(reader.error);
    reader.readAsDataURL(new Blob([bytes], { type: 'image/jpeg' }));
});

/** One of the two pictures: made small here, shown at once, and sent with the rest. */
function pictureField(box, kind, { signal, changed }) {
    const part = name => box.querySelector(`[data-${name}]`);
    const [frame, file, pick, remove, problem, state] = ['box', 'file', 'pick', 'remove', 'problem', 'state'].map(part);
    const none = frame.firstElementChild;
    const field = { value: null, making: null, clear: () => set(null) };
    function set(value) {
        field.value = value;
        const picture = document.createElement('img');
        if (value) Object.assign(picture, { src: value, alt: `Your ${kind}` });
        frame.replaceChildren(value ? picture : none);
        pick.textContent = `${value ? 'Change the' : 'Add a'} ${kind}`;
        remove.hidden = !value;
        problem.textContent = '';
        state.textContent = value ? `Your ${kind} is added.` : '';
        changed();
    }
    async function take() {
        pick.disabled = true;
        pick.textContent = 'Working…';
        try {
            const { make } = await import('./picture-maker.js');
            const value = await asText(await make(file, kind));
            if (!signal.aborted) set(value);
        } catch (e) {
            set(field.value);
            problem.textContent = e.message === 'too_large' ? 'That file is larger than 30 MB. Choose a smaller one.' : "That file can't be read as a picture here. Choose a JPG, PNG or WebP.";
        } finally { pick.disabled = false; }
    }
    pick.addEventListener('click', () => file.click(), { signal });
    file.addEventListener('change', () => { if (file.files.length) field.making = take(); }, { signal });
    remove.addEventListener('click', () => { set(null); pick.focus(); }, { signal });
    pick.disabled = false;
    return field;
}

export function mount(root) {
    const part = name => root.querySelector(`[data-add-${name}]`);
    const life = new AbortController(), { signal } = life;
    const pictures = {};
    const values = () => Object.fromEntries(PICTURES.map(kind => [kind, pictures[kind]?.value]));
    let form = null, sentCard = null;

    // Without the sign-in token: this page is the same for everyone.
    async function post(path, body, abort) {
        const response = await fetch(DATA + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal: abort });
        if (!response.ok) throw Object.assign(new Error(`${response.status}`), { status: response.status, body: await response.json().catch(() => null) });
        return response.status === 201 ? null : response.json();
    }
    async function send(body, abort) {
        // A picture chosen a moment ago must not be left out.
        await Promise.all(PICTURES.map(kind => pictures[kind].making));
        const now = values();
        await post('/suggestions', { ...body, ...Object.fromEntries(PICTURES.filter(kind => now[kind]).map(kind => [kind, now[kind].slice(JPEG.length)])) }, abort);
        sentCard = buildCard(previewOf(body, now));
    }
    function draw() {
        if (form) part('preview').replaceChildren(buildCard(previewOf(form.read(), values())));
    }
    function sent(yes) {
        if (yes) {
            part('sent-card').replaceChildren(sentCard);
            for (const kind of PICTURES) pictures[kind].clear();
        }
        part('form').hidden = yes;
        part('sent').hidden = !yes;
        (yes ? part('thanks') : root.querySelector('[data-suggest-field-name]')).focus();
        window.scrollTo(0, 0);
    }

    for (const kind of PICTURES) pictures[kind] = pictureField(root.querySelector(`[data-add-picture="${kind}"]`), kind, { signal, changed: draw });
    form = suggestDialog(part('form'), {
        signal, send,
        towns: (q, abort) => post('/places', { q }, abort),
        done: () => sent(true),
        show: id => location.assign(`/map${writeLink({ id })}`),
        changed: draw,
    });
    draw();
    // Only there while the map is open.
    part('share')?.addEventListener('click', async () => {
        const url = `${location.origin}/map`, note = part('shared');
        note.textContent = '';
        if (navigator.share && window.matchMedia('(pointer: coarse)').matches) {
            try { await window.digipayShareLink({ title: 'Places that take DigiByte', url }); return; } catch (e) { if (e.name === 'AbortError') return; }
        }
        note.textContent = await window.digipayClipboard.copy(url) ? 'Link copied.' : `Copy this link: ${url}`;
    }, { signal });
    part('again').addEventListener('click', () => sent(false), { signal });
    part('ready').disabled = false;
    // A town typed before this script was here, or kept by the browser, was never searched for.
    const town = root.querySelector('[data-suggest-field-town]');
    if (town.value) town.dispatchEvent(new Event('input', { bubbles: true }));
    return { dispose: () => life.abort() };
}

const page = globalThis.document?.querySelector?.('[data-add-page]');
if (page) mount(page);

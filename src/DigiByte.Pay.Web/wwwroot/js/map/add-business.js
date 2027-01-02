// "Add your business" (specs/048 FR-041): the suggestion form of the merchant map as a page of its own, for owners.
import { writeLink } from './filters.js';
import { suggestDialog } from './suggest-dialog.js';

const DATA = '/map/data';

export function mount(root) {
    const part = name => root.querySelector(`[data-add-${name}]`);
    const life = new AbortController(), { signal } = life;

    // Without the sign-in token: this page is the same for everyone.
    async function post(path, body, abort) {
        const response = await fetch(DATA + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal: abort });
        if (!response.ok) throw Object.assign(new Error(`${response.status}`), { status: response.status, body: await response.json().catch(() => null) });
        return response.status === 201 ? null : response.json();
    }
    function sent(yes) {
        part('form').hidden = yes;
        part('sent').hidden = !yes;
        (yes ? part('thanks') : root.querySelector('[data-suggest-field-name]')).focus();
        window.scrollTo(0, 0);
    }

    suggestDialog(part('form'), {
        signal,
        towns: (q, abort) => post('/places', { q }, abort),
        send: (body, abort) => post('/suggestions', body, abort),
        done: () => sent(true),
        show: id => location.assign(`/map${writeLink({ id })}`),
    });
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
    return { dispose: () => life.abort() };
}

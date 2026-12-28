// "Suggest it" on the merchant map, and the page "Add your business" (specs/048 contracts/ui.md, FR-030, FR-031, FR-034, FR-041). The
// fields are in MapSuggestFields.razor. What is typed stays until it was sent, also when the dialog is closed. Nothing about the visitor is asked or added.
import { countryName } from './card.js';
import { searchBox } from './search.js';

/** What to correct, by the field's name in the API. */
export const PROBLEMS = {
    name: 'Enter the name, 2 to 60 characters.',
    category: 'Choose a category.',
    address: 'Enter the address, up to 200 characters.',
    town: 'Search for the town and choose it from the results.',
    currency: 'Choose what the place takes.',
    proofUrl: 'Add a link that starts with https:// to a public page or post showing that it takes DigiByte. Without one DigiPay can\'t check it.',
    website: 'Enter a full address that starts with https://, or leave it empty.',
};

const secure = text => {
    try { return new URL(text).protocol === 'https:'; } catch { return false; }
};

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
 * @param options.closed called each time the dialog closes, to put the focus back
 */
export function suggestDialog(dialog, { signal, towns, send, done, show, closed = () => {} }) {
    const close = () => dialog.close?.();
    const form = dialog.querySelector('form');
    const part = name => dialog.querySelector(`[data-suggest-${name}]`);
    const field = name => part(`field-${name}`);
    const [error, submit, same, townNote] = ['error', 'send', 'same', 'town-note'].map(part);
    let town = null, sending = null, match = null;

    const value = name => field(name).value.trim();
    const read = () => ({
        name: value('name'), category: value('category'), address: value('address'), town,
        dgb: field('currency').checked, dd: part('dd').checked, proofUrl: value('proofUrl'), website: value('website') || null,
    });
    function mark(name) {
        for (const key of Object.keys(PROBLEMS)) {
            if (key === name) field(key).setAttribute('aria-invalid', 'true');
            else field(key).removeAttribute('aria-invalid');
        }
    }
    function fail(text, name) {
        error.textContent = text;
        mark(name);
        if (name) field(name).focus();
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

    searchBox(field('town'), part('towns'), {
        signal, prefix: 'map-suggest-option', names: () => [],
        towns: async (q, abort) => (await towns(q, abort)).filter(t => t.tz),
        failed: "Searching for towns isn't possible right now. Try again later. What you typed is still here.",
        say: (text, quiet = false) => { townNote.textContent = text; townNote.classList.toggle('sr-only', quiet); },
        cleared: () => {},
        choose({ town: { name, cc, lat, lon, region } }) {
            town = { name, cc, lat, lon };
            townNote.classList.remove('sr-only');
            townNote.textContent = [name, region, countryName(cc)].filter(Boolean).join(', ');
        },
    });
    // Another text is another town, until one is chosen again.
    field('town').addEventListener('input', () => { town = null; }, { signal });
    // The question was about what was typed before.
    form.addEventListener('input', () => { fail(''); if (match) ask(null); }, { signal });
    part('cancel')?.addEventListener('click', close, { signal });
    dialog.addEventListener('close', () => {
        sending?.abort();
        sending = null;
        closed();
    }, { signal });
    signal.addEventListener('abort', () => sending?.abort());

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
            ask(null);
            close();
            done();
        } catch (e) {
            // Closed in the meantime: there is nobody to tell.
            if (sending !== mine) return;
            sending = null;
            const wrong = e.body?.field;
            if (e.status === 409 && e.body?.match) ask(e.body.match);
            else if (e.status === 400 && wrong in PROBLEMS) { ask(null); fail(PROBLEMS[wrong], wrong); }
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
        open() {
            fail('');
            ask(null);
            dialog.showModal();
        },
    };
}

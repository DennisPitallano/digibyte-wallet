// The search box of the merchant map (specs/048 contracts/ui.md): store names from the list, then towns from DigiPay.
import { countryName } from './card.js';

const WAIT = 250;

/**
 * @param options.names finds places by name, at once
 * @param options.towns finds towns; rejects when that isn't possible
 * @param options.choose called with { place } or { town }
 * @param options.failed what to say when towns can't be searched
 * @param options.prefix for the ids of the options, as a page can have two boxes
 * @param options.say shows a message under the box
 */
export function searchBox(input, options, {
    names, towns, choose, say, cleared, signal, prefix = 'map-option', failed: cannot = "Searching for towns isn't possible right now. Store names still work.",
}) {
    let items = [], active = -1, timer, request;
    // Results for what is typed now are still on their way; Enter then takes the first once they are here.
    let pending = false, takeFirst = false;

    const close = () => {
        options.hidden = true;
        input.setAttribute('aria-expanded', 'false');
        input.removeAttribute('aria-activedescendant');
        active = -1;
    };
    const mark = index => {
        active = index;
        [...options.querySelectorAll('[role=option]')].forEach((option, i) => {
            option.setAttribute('aria-selected', String(i === index));
            if (i === index) option.scrollIntoView({ block: 'nearest' });
        });
        if (index < 0) input.removeAttribute('aria-activedescendant');
        else input.setAttribute('aria-activedescendant', `${prefix}-${index}`);
    };
    const pick = index => {
        const item = items[index];
        if (!item) return;
        clearTimeout(timer);
        request?.abort();
        pending = takeFirst = false;
        input.value = item.label;
        close();
        choose(item);
    };
    const draw = () => {
        options.replaceChildren(...items.map((item, i) => {
            const option = document.createElement('div');
            option.id = `${prefix}-${i}`;
            option.setAttribute('role', 'option');
            option.setAttribute('aria-selected', 'false');
            const label = document.createElement('strong'), detail = document.createElement('span');
            [label.textContent, detail.textContent] = [item.label, item.detail];
            option.append(label, detail);
            // Not click: the box would lose the focus first and close the list.
            option.addEventListener('pointerdown', e => e.preventDefault());
            option.addEventListener('click', () => pick(i));
            return option;
        }));
        options.hidden = !items.length;
        input.setAttribute('aria-expanded', String(!!items.length));
        mark(-1);
    };

    async function search() {
        request?.abort();
        const text = input.value.trim();
        const stores = names(text).map(place => ({ place, label: place.name, detail: `Store · ${countryName(place.cc)}` }));
        items = stores;
        draw();
        say('');
        if (text.length < 2) { pending = false; return; }
        const mine = request = new AbortController();
        let found = [], failed = false;
        try { found = await towns(text, mine.signal); } catch { failed = true; }
        if (mine.signal.aborted || signal.aborted) return;
        items = [...stores, ...found.map(town => ({ town, label: town.name, detail: town.tz ? [town.region, countryName(town.cc)].filter(Boolean).join(', ') : 'Country' }))];
        const kept = active;
        draw();
        if (kept >= 0) mark(kept);
        pending = false;
        if (takeFirst && items.length) { pick(0); return; }
        takeFirst = false;
        if (failed) say(cannot);
        else if (!items.length) say('Nothing found. Check the spelling, or try a larger town nearby.');
        else say(`${items.length} ${items.length === 1 ? 'result' : 'results'}`, true);
    }

    const on = (type, handler) => input.addEventListener(type, handler, { signal });
    on('input', () => {
        clearTimeout(timer);
        takeFirst = false;
        if (!input.value.trim()) {
            request?.abort();
            pending = false;
            items = [];
            draw();
            say('');
            cleared();
            return;
        }
        pending = true;
        timer = setTimeout(search, WAIT);
    });
    on('keydown', e => {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            if (!items.length) return;
            e.preventDefault();
            options.hidden = false;
            input.setAttribute('aria-expanded', 'true');
            const step = e.key === 'ArrowDown' ? 1 : -1;
            mark(active < 0 && step < 0 ? items.length - 1 : (active + step + items.length) % items.length);
        } else if (e.key === 'Enter') {
            e.preventDefault();
            if (active >= 0) pick(active);
            else if (pending) takeFirst = true;
            else if (items.length) pick(0);
            // The text came with a link and hasn't been searched for yet.
            else if (input.value.trim()) { pending = takeFirst = true; search(); }
        } else if (e.key === 'Escape') {
            // Nothing to clear: in a dialog it then closes that.
            if (!input.value) return;
            e.preventDefault();
            input.value = '';
            input.dispatchEvent(new Event('input'));
        }
    });
    on('focus', () => { if (items.length && input.value.trim()) { options.hidden = false; input.setAttribute('aria-expanded', 'true'); } });
    on('blur', close);
    return { close };
}

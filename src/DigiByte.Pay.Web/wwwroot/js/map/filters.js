// The filters of the merchant map and the link to a view of it (specs/048 contracts/ui.md). No page and no network here.
import { CATEGORIES } from './card.js';
import { isOpen } from './hours.js';

const CURRENCIES = { dgb: 'Takes DGB', dd: 'Takes DigiDollar' };

/** Every filter, in the order they are shown: `key` is one of the link's parts, `value` one of its values. */
export const FILTERS = [
    { key: 'open', value: '1', label: 'Open now', fits: (place, now) => isOpen(place.hours, place.tz, now) === true },
    ...Object.entries(CATEGORIES).map(([value, label]) => ({
        key: 'cat', value, label, fits: place => (place.cat in CATEGORIES ? place.cat : 'other') === value,
    })),
    ...Object.entries(CURRENCIES).map(([value, label]) => ({ key: 'cur', value, label, fits: place => !!place[value] })),
    { key: 'paid', value: '1', label: 'Recently paid', fits: place => !!place.paid },
    { key: 'dp', value: '1', label: 'DigiPay stores only', fits: place => place.kind === 'store' },
];

/** What is on is a set of `key=value`. */
export const idOf = ({ key, value }) => `${key}=${value}`;

/** Any of the chosen categories, and everything else that is chosen. Places without opening hours are never "open now". */
export function matching(places, on, now = new Date()) {
    if (!on.size) return places;
    const chosen = FILTERS.filter(f => on.has(idOf(f)));
    const kinds = chosen.filter(f => f.key === 'cat'), rest = chosen.filter(f => f.key !== 'cat');
    return places.filter(place => rest.every(f => f.fits(place, now)) && (!kinds.length || kinds.some(f => f.fits(place, now))));
}

/** The filters that would make a difference on this map, and those that are on. "Open now" counts as soon as any place has hours. */
export function offered(places, on) {
    return FILTERS.filter(filter => {
        if (on.has(idOf(filter))) return true;
        if (filter.key === 'open') return places.some(p => p.hours && p.tz);
        const fitting = places.filter(p => filter.fits(p)).length;
        return fitting > 0 && fitting < places.length;
    });
}

const MOST_SEARCHED = 60;

/** Whether the part of an address after "#" is about a view of the map, and not, say, "#main". */
export const isView = hash => /^#?(?:[^#]*&)?(?:q|cat|cur|open|paid|dp|view|at|id)=/.test(hash);

/** @returns {{ q: string, on: Set<string>, flat: boolean, at: { lat, lon, zoom } | null, id: string | null }}; what isn't known is left out */
export function readLink(hash) {
    const parts = new URLSearchParams(hash.replace(/^#/, ''));
    const on = new Set(FILTERS.filter(f => (parts.get(f.key) ?? '').split(',').includes(f.value)).map(idOf));
    return { q: (parts.get('q') ?? '').trim().slice(0, MOST_SEARCHED), on, flat: parts.get('view') === 'flat', at: readAt(parts.get('at')), id: parts.get('id') || null };
}

export function readAt(text) {
    const numbers = (text ?? '').split(',');
    if (numbers.length !== 3 || !numbers.every(n => /^-?\d{1,3}(\.\d{1,10})?$/.test(n))) return null;
    const [lat, lon, zoom] = numbers.map(Number);
    return Math.abs(lat) <= 85 && Math.abs(lon) <= 180 && zoom >= 0 && zoom <= 22 ? { lat, lon, zoom } : null;
}

/** About 10 metres, which is as close as the map goes. */
export const writeAt = ({ lat, lon, zoom }) => [+lat.toFixed(4), +lon.toFixed(4), +zoom.toFixed(1)].join();

/** The link to a view, from "#" on; empty when there is nothing to say. */
export function writeLink({ q = '', on = new Set(), flat = false, at = null, id = null }) {
    const parts = [];
    if (q) parts.push(`q=${encodeURIComponent(q)}`);
    for (const key of ['cat', 'cur', 'open', 'paid', 'dp']) {
        const values = FILTERS.filter(f => f.key === key && on.has(idOf(f))).map(f => f.value);
        if (values.length) parts.push(`${key}=${values.join()}`);
    }
    if (flat) parts.push('view=flat');
    if (at) parts.push(`at=${writeAt(at)}`);
    if (id) parts.push(`id=${encodeURIComponent(id)}`);
    return parts.length ? `#${parts.join('&')}` : '';
}

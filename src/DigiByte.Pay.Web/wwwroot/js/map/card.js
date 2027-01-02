// The public card of a place on the merchant map (specs/048 contracts/ui.md). The dashboard's preview, the operators' page and the
// map itself all use this code. Everything typed by someone is added as text, never as HTML.
import { DAYS, isOpen } from './hours.js';

export const CATEGORIES = {
    food: 'Food and drink', shopping: 'Shopping', services: 'Services', travel: 'Travel and stays',
    health: 'Health and beauty', entertainment: 'Entertainment', other: 'Other',
};
const DAY_NAMES = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

function make(tag, className, text) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
}

export function countryName(code) {
    try { return new Intl.DisplayNames(['en'], { type: 'region' }).of(code) ?? code; } catch { return code ?? ''; }
}

const WITH_THE = new Set(['AE', 'BS', 'CD', 'CF', 'CG', 'CK', 'DO', 'FK', 'FO', 'GB', 'GM', 'KM', 'KY', 'MH', 'MP', 'MV', 'NL', 'PH', 'SB', 'TC', 'US', 'VG', 'VI']);
/** As it reads in a sentence: "in Brazil", "in the Philippines". */
export const inCountry = code => `in ${WITH_THE.has(code) ? 'the ' : ''}${countryName(code)}`;

/** A country's flag, or its two letters when there is no picture. Only decoration: its name always stands next to it. */
export function flag(code) {
    const box = make('span', 'map-flag'), picture = document.createElement('img');
    Object.assign(picture, { src: `/images/flags/${encodeURIComponent(code.toLowerCase())}.webp`, alt: '', width: 40, height: 30, loading: 'lazy', draggable: false });
    box.setAttribute('aria-hidden', 'true');
    picture.addEventListener('error', () => { box.textContent = code; box.classList.add('is-code'); }, { once: true });
    box.append(picture);
    return box;
}

/** Only ordinary secure links are ever made clickable. */
export function safeLink(address) {
    try {
        const url = new URL(address);
        return url.protocol === 'https:' && !url.username && !url.password ? url : null;
    } catch { return null; }
}

function hoursList(hours) {
    const list = make('dl', 'map-card-hours');
    DAYS.forEach((day, i) => {
        const spans = hours[day] ?? [];
        list.append(make('dt', '', DAY_NAMES[i]), make('dd', '', spans.length ? spans.map(s => s === '00:00-00:00' ? 'All day' : s.replace('-', ' to ')).join(', ') : 'Closed'));
    });
    return list;
}

/** What visitors must know about where the details come from (FR-032, FR-038). */
function noteOf(place) {
    if (place.kind !== 'place') return "Details come from the merchant. DigiPay hasn't verified them.";
    const checked = place.checkedAt ? new Date(place.checkedAt) : null;
    const when = checked ? ` Last checked ${new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(checked)}.` : '';
    return `Suggested by the community. DigiPay hasn't verified payments here.${when}`;
}

const kindOf = place => `${place.kind === 'place' ? 'Community place' : 'DigiPay store'} · ${CATEGORIES[place.cat] ?? CATEGORIES.other}`;

/** What stands out about a place, as a list, or null. */
function marksOf(place, now) {
    const marks = make('ul', 'map-card-marks');
    if (place.new) marks.append(make('li', 'is-new', 'New'));
    if (place.dgb) marks.append(make('li', '', 'Takes DGB'));
    if (place.dd) marks.append(make('li', '', 'Takes DigiDollar'));
    const open = isOpen(place.hours, place.tz, now);
    if (open !== null) marks.append(make('li', open ? 'is-open' : 'is-closed', open ? 'Open now' : 'Closed now'));
    // Never an amount, a number or a date: only the merchant knows those.
    if (place.paid) marks.append(make('li', 'is-paid', 'Recently paid with DGB'));
    return marks.children.length ? marks : null;
}

const NAMED = 3;

/** The short version for someone who points at a pin: from the list alone, so DigiPay isn't asked. */
export function buildPreview(places, now = new Date()) {
    const preview = make('div', 'map-preview-text');
    if (places.length === 1) {
        const [place] = places, marks = marksOf(place, now);
        preview.append(make('p', 'map-card-kind', kindOf(place)), make('p', 'map-preview-name', place.name));
        if (place.approx) preview.append(make('p', 'map-card-muted', 'Area only'));
        if (marks) preview.append(marks);
    } else {
        preview.append(make('p', 'map-card-kind', `${places.length} places here`), ...places.slice(0, NAMED).map(p => make('p', 'map-preview-name', p.name)));
        if (places.length > NAMED) preview.append(make('p', 'map-card-muted', `and ${places.length - NAMED} more`));
    }
    return preview;
}

/** @param place an item as the API gives it: kind ("place" for a community one), checkedAt, name, cat, address, cc, approx, dgb, dd, paid, hours, tz, description, website, phone */
export function buildCard(place, now = new Date()) {
    const card = make('article', 'map-card');
    card.append(make('p', 'map-card-kind', kindOf(place)), make('h3', 'map-card-name', place.name));

    const where = [place.address, countryName(place.cc)].filter(Boolean).join(', ');
    card.append(make('p', 'map-card-address', where));
    if (place.approx) card.append(make('p', 'map-card-muted', 'Shows the area, not the exact address.'));

    const marks = marksOf(place, now);
    if (marks) card.append(marks);

    if (place.description) card.append(make('p', 'map-card-text', place.description));
    if (place.hours) card.append(hoursList(place.hours));

    const contact = make('p', 'map-card-contact');
    const site = place.website ? safeLink(place.website) : null;
    if (site) {
        const link = make('a', '', site.hostname);
        link.href = site.href;
        link.target = '_blank';
        link.rel = 'noopener noreferrer nofollow ugc';
        link.append(make('span', 'sr-only', ' (opens another site in a new tab)'));
        contact.append(link);
    }
    if (place.phone) {
        const call = make('a', '', place.phone);
        call.href = `tel:${place.phone.replace(/[^0-9+]/g, '')}`;
        contact.append(call);
    }
    if (contact.children.length) card.append(contact);

    card.append(make('p', 'map-card-note', noteOf(place)));
    return card;
}

/** Puts a place's card into an element, replacing what was there. */
export function show(container, place) {
    container?.replaceChildren(buildCard(place));
}

/** Moves to the field a form's message is about, opening the section it is folded into. */
export function focusField(id) {
    const field = document.getElementById(id);
    const folded = field?.closest('details');
    if (folded) folded.open = true;
    field?.focus();
}

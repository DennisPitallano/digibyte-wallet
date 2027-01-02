// The public card of a place on the merchant map (specs/048 contracts/ui.md). The dashboard's preview, the operators' page and the
// map itself all use this code. Everything typed by someone is added as text, never as HTML.
import { DAYS, isOpen } from './hours.js';

export const CATEGORIES = {
    food: 'Food and drink', shopping: 'Shopping', services: 'Services', travel: 'Travel and stays',
    health: 'Health and beauty', entertainment: 'Entertainment', other: 'Other',
};
/** What kind of business it is, as lines on a 24 by 24 grid. */
export const SYMBOLS = {
    food: 'M7 3v7a2.5 2.5 0 0 0 5 0V3M9.5 3v18M17 21V3c-2.5 1.5-3 5-3 9h3',
    shopping: 'M5 8h14l1 13H4zM8.5 10.5V7a3.5 3.5 0 0 1 7 0v3.5',
    services: 'M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-8 8l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 8-8z',
    travel: 'M3 5v15M3 17h18M21 20v-6a3 3 0 0 0-3-3h-7v6M7 13.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z',
    health: 'M12 20.5C5.5 15.5 3 12.5 3 9a4.7 4.7 0 0 1 9-2 4.7 4.7 0 0 1 9 2c0 3.5-2.5 6.5-9 11.5z',
    entertainment: 'M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z',
    other: 'M12 3l2.7 5.7 6.3.8-4.6 4.3 1.2 6.2L12 17l-5.6 3 1.2-6.2L3 9.5l6.3-.8z',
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

/** A place's picture by its id. The dashboard and the operators' page have the picture itself. Without it there is simply nothing. */
export function picture(source, className, [width, height]) {
    const img = make('img', className);
    Object.assign(img, { alt: '', width, height, decoding: 'async', draggable: false });
    img.addEventListener('error', () => img.remove(), { once: true });
    img.src = source.startsWith('data:image/jpeg;base64,') ? source : `/map/data/pictures/${encodeURIComponent(source)}`;
    return img;
}
export const LOGO = [256, 256];
const PHOTO = [800, 450];

/** The kind and name, with the logo beside them. */
function headOf(place, ...lines) {
    const head = make('div', 'map-card-head'), words = make('div', 'map-card-words');
    words.append(...lines);
    if (place.logo) head.append(picture(place.logo, 'map-card-logo', LOGO));
    head.append(words);
    return head;
}

const COINS = { dgb: '/digibyte-logo.svg', dd: '/images/digidollar-logo-64.png' };
function coinLogo(which, size) {
    const logo = make('img');
    Object.assign(logo, { src: COINS[which], alt: '', width: size, height: size, draggable: false });
    return logo;
}
function coin(which, text) {
    const mark = make('li', 'has-coin');
    mark.append(coinLogo(which, 16), text);
    return mark;
}

/** The logos of what a place takes, for a row of the list, with the words for those who can't see them. */
export function coins({ dgb, dd }) {
    const box = make('span', 'map-row-coins');
    if (dgb) box.append(coinLogo('dgb', 20));
    if (dd) box.append(coinLogo('dd', 20));
    if (dgb || dd) box.append(make('span', 'sr-only', `Takes ${[dgb && 'DGB', dd && 'DigiDollar'].filter(Boolean).join(' and ')}`));
    return box;
}

/** What stands in front of a row: the store's logo, or the sign for its kind of business that its pin has too. */
export function tile(place) {
    const box = make('span', `map-row-tile${place.kind === 'place' ? ' is-community' : ''}`);
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), line = document.createElementNS(svg.namespaceURI, 'path');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    line.setAttribute('d', SYMBOLS[place.cat] ?? SYMBOLS.other);
    svg.append(line);
    box.append(svg);
    if (place.logo) {
        // Over the sign, which shows again when the logo can't be loaded.
        const logo = picture(place.logo, 'map-row-logo', LOGO);
        logo.loading = 'lazy';
        box.append(logo);
    }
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

const kindOf = place => `${place.kind === 'place' ? 'Community place' : 'DigiPay store'}${place.cat === '' ? '' : ` · ${CATEGORIES[place.cat] ?? CATEGORIES.other}`}`;

/** What stands out about a place, as a list, or null. */
function marksOf(place, now) {
    const marks = make('ul', 'map-card-marks');
    if (place.new) marks.append(make('li', 'is-new', 'New'));
    if (place.dgb) marks.append(coin('dgb', 'Takes DGB'));
    if (place.dd) marks.append(coin('dd', 'Takes DigiDollar'));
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
        if (place.photo) preview.append(picture(place.photo, 'map-card-photo', PHOTO));
        preview.append(headOf(place, make('p', 'map-card-kind', kindOf(place)), make('p', 'map-preview-name', place.name)));
        if (place.approx) preview.append(make('p', 'map-card-muted', 'Area only'));
        if (marks) preview.append(marks);
    } else {
        preview.append(make('p', 'map-card-kind', `${places.length} places here`), ...places.slice(0, NAMED).map(p => make('p', 'map-preview-name', p.name)));
        if (places.length > NAMED) preview.append(make('p', 'map-card-muted', `and ${places.length - NAMED} more`));
    }
    return preview;
}

/** @param place an item as the API gives it: kind ("place" for a community one), checkedAt, name, cat, address, cc, approx, dgb, dd, paid, hours, tz, description, website, phone, logo, photo */
export function buildCard(place, now = new Date()) {
    const card = make('article', 'map-card');
    if (place.photo) card.append(picture(place.photo, 'map-card-photo', PHOTO));
    card.append(headOf(place, make('p', 'map-card-kind', kindOf(place)), make('h3', 'map-card-name', place.name)));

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

/**
 * Puts a place's card into an element, replacing what was there.
 * @param form in the dashboard: where the merchant's own pictures are, so that they needn't be sent again for every letter typed
 */
export function show(container, place, form) {
    if (form) for (const kind of ['logo', 'photo']) place[kind] = form.querySelector(`[data-picture="${kind}"] img`)?.src;
    container?.replaceChildren(buildCard(place));
}

/** Moves to the field a form's message is about, opening the section it is folded into. */
export function focusField(id) {
    const field = document.getElementById(id);
    const folded = field?.closest('details');
    if (folded) folded.open = true;
    // Of a group of choices the first, as the group itself can't have the focus.
    (field?.matches('[role=radiogroup]') ? field.querySelector('input') : field)?.focus();
}

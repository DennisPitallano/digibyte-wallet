// Cards beside the globe that say how many places a country has (specs/048 US6), each with a line to where they are. Only a shortcut for
// the mouse and for touch, and hidden from screen readers: the search finds every country too.
import { countryName, flag } from './card.js';
import { PHOTO_UNTIL, radiusOnScreen } from './earth.js';

const RADIANS = Math.PI / 180;
const MOST = 3, MOST_FLAT = 6;
/** From here on the globe is too big for cards beside it. */
const GONE_FROM = PHOTO_UNTIL - 0.4;
/** How far from the middle of the globe a country must be for a card beside it, as a share of the radius. One that has a card keeps it longer. */
const NEW = [0.35, 0.88], KEEP = [0.22, 0.95];
const GAP = 10;
/** A dash and the space after it, as in digipay-map.css. */
const DASH = 6;
/** The line stops short of the place, or its dot would hide the number of the group there. */
const SHORT = 24;

const vector = ({ lat, lon }) => [Math.cos(lat * RADIANS) * Math.cos(lon * RADIANS), Math.cos(lat * RADIANS) * Math.sin(lon * RADIANS), Math.sin(lat * RADIANS)];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

/** The countries with the most places first. Each is shown at the place closest to the middle of all of them, never in the sea. */
export function countries(places) {
    const found = new Map();
    for (const place of places) {
        if (!place.cc) continue;
        if (found.has(place.cc)) found.get(place.cc).push(place);
        else found.set(place.cc, [place]);
    }
    return [...found].map(([cc, members]) => {
        const vectors = members.map(vector), middle = [0, 1, 2].map(i => vectors.reduce((sum, v) => sum + v[i], 0));
        let best = 0;
        const near = vectors.map(v => dot(v, middle));
        near.forEach((n, i) => { if (n > near[best]) best = i; });
        return { cc, count: members.length, members, lat: members[best].lat, lon: members[best].lon, vector: vectors[best] };
    }).sort((a, b) => b.count - a.count || (a.cc < b.cc ? -1 : 1));
}

/**
 * Where the globe opens: as usual, or turned to the country with the most places when nothing could be seen from there. That country
 * is then a little to the east, so that there is room for its card, and the turning globe brings it closer first.
 * @param all as `countries` gives them @param usual { lat, lon }
 */
export function facing(all, usual) {
    if (!all.length || all.some(c => dot(c.vector, vector(usual)) > 0.35)) return usual;
    const [{ lat, lon }] = all;
    return { lat: Math.min(45, Math.max(-35, lat)), lon: (lon - 25 + 540) % 360 - 180 };
}

/** Whether two boxes { x, y, width, height } come closer than the gap. */
export const overlap = (a, b) => a.x < b.x + b.width + GAP && b.x < a.x + a.width + GAP && a.y < b.y + b.height + GAP && b.y < a.y + a.height + GAP;

/** Where a card goes for a point on the globe: outwards from the middle, over the edge of the globe, and inside the stage. */
export function cardBox(point, middle, radius, { width, height }, stage) {
    const [dx, dy] = [point.x - middle.x, point.y - middle.y], length = Math.hypot(dx, dy) || 1;
    const far = Math.max(length + 60, radius * 1.02);
    const x = middle.x + dx / length * far + (dx < 0 ? -0.7 : -0.3) * width, y = middle.y + dy / length * far - height / 2;
    return {
        width, height,
        x: Math.min(stage.width - stage.right - width, Math.max(stage.left, x)),
        y: Math.min(stage.height - stage.bottom - height, Math.max(stage.top, y)),
    };
}

/** Where a card goes on the flat view: above its country, or below when there is no room. Null when it fits neither. */
export function flatBox(point, { width, height }, stage) {
    const x = point.x - width / 2;
    if (x < stage.left || x + width > stage.width - stage.right) return null;
    for (const y of [point.y - 44 - height, point.y + 44])
        if (y >= stage.top && y + height <= stage.height - stage.bottom) return { x, y, width, height };
    return null;
}

/**
 * The one country for a phone, which has room for a single card: the one it had while that is well in view, otherwise the one with the
 * most places near the middle of the globe, or the closest to it. Null when none is in view.
 * @param towards the middle of the globe as a vector @param had its country code before
 */
export function single(all, towards, had) {
    const near = country => dot(country.vector, towards);
    const before = all.find(c => c.cc === had);
    if (before && near(before) > 0.6) return before;
    return all.find(c => near(c) > 0.8) ?? all.reduce((best, c) => near(c) > (best ? near(best) : 0.5) ? c : best, null);
}

/**
 * @param options.flat tells whether the flat view is on
 * @param options.room how much of the map to keep free at each side, in pixels: { top, right, bottom, left }, or null for no cards; with `one`
 * there is a single card at the bottom of the globe
 * @param options.onChoose called with the places of the country
 * @param options.onPoint called when someone points at a card
 */
export function addCallouts(map, { flat, room, onChoose, onPoint }) {
    const layer = document.createElement('div');
    layer.className = 'map-callouts';
    layer.setAttribute('aria-hidden', 'true');
    const hint = document.createElement('p');
    hint.className = 'map-callouts-hint';
    hint.textContent = 'Drag to spin · Pick a country';
    layer.append(hint);
    map.getContainer().append(layer);
    let all = [];
    const shown = new Map();  // country code -> { card, line, spot }
    const sizes = new Map();  // of the cards, so that one needn't be made to see whether it fits

    function make(country) {
        const card = document.createElement('button');
        card.type = 'button';
        card.tabIndex = -1;
        card.className = 'map-callout';
        const name = document.createElement('span'), count = document.createElement('strong');
        name.className = 'map-callout-name';
        name.textContent = countryName(country.cc);
        count.textContent = `${country.count.toLocaleString('en')} ${country.count === 1 ? 'place' : 'places'}`;
        card.append(flag(country.cc), name, count);
        card.addEventListener('click', () => onChoose(country.members));
        card.addEventListener('pointerenter', () => onPoint());
        // Plain boxes that are only moved and turned: drawing lines again in every frame halves the speed of a phone.
        const [line, spot] = ['line', 'spot'].map(name => Object.assign(document.createElement('i'), { className: `map-callout-${name}` }));
        layer.append(line, spot, card);
        shown.set(country.cc, { card, line, spot });
        return { width: card.offsetWidth, height: card.offsetHeight };
    }

    function drop(cc) {
        const { card, line, spot } = shown.get(cc);
        for (const element of [card, line, spot]) element.remove();
        shown.delete(cc);
    }

    function draw({ card, line, spot }, point, box) {
        card.style.transform = `translate(${box.x}px, ${box.y}px)`;
        const end = { x: Math.min(box.x + box.width, Math.max(box.x, point.x)), y: Math.min(box.y + box.height, Math.max(box.y, point.y)) };
        const away = Math.hypot(end.x - point.x, end.y - point.y), share = Math.min(1, SHORT / (away || 1));
        const start = { x: point.x + (end.x - point.x) * share, y: point.y + (end.y - point.y) * share };
        // In whole dashes, so that its size seldom changes.
        const length = `${Math.ceil(Math.hypot(end.x - start.x, end.y - start.y) / DASH) * DASH}px`;
        if (line.style.width !== length) line.style.width = length;
        line.style.transform = `translate(${start.x}px, ${start.y}px) rotate(${Math.atan2(end.y - start.y, end.x - start.x)}rad)`;
        spot.style.transform = `translate(${start.x}px, ${start.y}px)`;
    }

    // Measured once: asking in every frame makes the browser lay out the page again.
    let stageSize;
    const measure = () => { const { clientWidth: width, clientHeight: height } = map.getContainer(); stageSize = { width, height }; };
    measure();

    function place() {
        const zoom = map.getZoom(), { width, height } = stageSize;
        const free = zoom < GONE_FROM && all.length ? room() : null;
        layer.hidden = !free;
        hint.hidden = flat() || free?.one;
        layer.classList.toggle('is-flat', flat());
        if (layer.hidden) { for (const cc of [...shown.keys()]) drop(cc); return; }
        const centre = map.getCenter(), middle = map.project(centre), radius = radiusOnScreen(centre.lat, zoom, height);
        const towards = vector({ lat: centre.lat, lon: centre.lng }), stage = { width, height, ...free };
        const taken = [];
        const put = (country, point, box) => {
            taken.push(box);
            if (!shown.has(country.cc)) make(country);
            draw(shown.get(country.cc), point, box);
        };
        const sizeOf = country => {
            if (!sizes.has(country.cc)) sizes.set(country.cc, make(country));
            return sizes.get(country.cc);
        };
        if (free.one) {
            const country = single(all, towards, [...shown.keys()][0]);
            for (const cc of [...shown.keys()]) if (cc !== country?.cc) drop(cc);
            if (!country) return;
            const { width: w, height: h } = sizeOf(country);
            put(country, map.project([country.lon, country.lat]), { x: (width - w) / 2, y: height - free.bottom - h, width: w, height: h });
            return;
        }
        if (flat()) {
            for (const country of all) {
                // The world repeats itself sideways: the one closest to the middle.
                const point = map.project([country.lon + 360 * Math.round((centre.lng - country.lon) / 360), country.lat]);
                const box = taken.length < MOST_FLAT ? flatBox(point, sizeOf(country), stage) : null;
                if (box && !taken.some(other => overlap(box, other))) put(country, point, box);
                else if (shown.has(country.cc)) drop(country.cc);
            }
            return;
        }
        // Those that have a card first, so that none jumps away for another.
        for (const country of [...all.filter(c => shown.has(c.cc)), ...all.filter(c => !shown.has(c.cc))]) {
            const has = shown.has(country.cc), [from, to] = has ? KEEP : NEW;
            if (taken.length < MOST && dot(country.vector, towards) > 0.15) {
                const point = map.project([country.lon, country.lat]), share = Math.hypot(point.x - middle.x, point.y - middle.y) / radius;
                if (share >= from && share <= to) {
                    const box = cardBox(point, middle, radius, sizeOf(country), stage);
                    const covers = point.x > box.x - 8 && point.x < box.x + box.width + 8 && point.y > box.y - 8 && point.y < box.y + box.height + 8;
                    if (!covers && !taken.some(other => overlap(box, other))) {
                        put(country, point, box);
                        continue;
                    }
                }
            }
            if (shown.has(country.cc)) drop(country.cc);
        }
    }
    // The globe turns by itself so slowly that following it in every fourth frame looks the same, and saves a phone a third of its work.
    let frames = 0;
    map.on('move', e => { if (!e.turning || frames++ % 4 === 0) place(); });
    map.on('resize', () => { measure(); place(); });
    return {
        /** @param found what `countries` made of the places */
        set(found) {
            all = found;
            for (const cc of [...shown.keys()]) drop(cc);
            sizes.clear();
            place();
        },
    };
}

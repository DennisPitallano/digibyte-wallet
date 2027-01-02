// Cards beside the globe that say how many places a country has (specs/048 US6), each with a line to where they are. Only a shortcut for
// the mouse and for touch, and hidden from screen readers: the search finds every country too.
import { countryName } from './card.js';
import { PHOTO_UNTIL, radiusOnScreen } from './earth.js';

const RADIANS = Math.PI / 180;
const MOST = 3, MOST_FLAT = 6;
/** From here on the globe is too big for cards beside it. */
const GONE_FROM = PHOTO_UNTIL - 0.4;
/** How far from the middle of the globe a country must be for a card beside it, as a share of the radius. One that has a card keeps it longer. */
const NEW = [0.35, 0.88], KEEP = [0.22, 0.95];
const GAP = 10;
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
 * @param options.flat tells whether the flat view is on
 * @param options.room how much of the map to keep free at each side, in pixels: { top, right, bottom, left }, or null for no cards
 * @param options.onChoose called with the places of the country
 * @param options.onPoint called when someone points at a card
 */
export function addCallouts(map, { flat, room, onChoose, onPoint }) {
    const layer = document.createElement('div');
    layer.className = 'map-callouts';
    layer.setAttribute('aria-hidden', 'true');
    const lines = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    const hint = document.createElement('p');
    hint.className = 'map-callouts-hint';
    hint.textContent = 'Drag to spin · Pick a country';
    layer.append(lines, hint);
    map.getContainer().append(layer);
    let all = [];
    const shown = new Map();  // country code -> { card, line, spot }
    const sizes = new Map();  // of the cards, so that one needn't be made to see whether it fits

    function make(country) {
        const card = document.createElement('button');
        card.type = 'button';
        card.tabIndex = -1;
        card.className = 'map-callout';
        const code = document.createElement('span'), name = document.createElement('span'), count = document.createElement('strong');
        code.className = 'map-callout-code';
        [code.textContent, name.textContent] = [country.cc, countryName(country.cc)];
        count.textContent = `${country.count.toLocaleString('en')} ${country.count === 1 ? 'place' : 'places'}`;
        card.append(code, name, count);
        card.addEventListener('click', () => onChoose(country.members));
        card.addEventListener('pointerenter', () => onPoint());
        const [line, spot] = ['line', 'circle'].map(tag => document.createElementNS('http://www.w3.org/2000/svg', tag));
        spot.setAttribute('r', 4);
        lines.append(line, spot);
        layer.append(card);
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
        for (const [name, value] of Object.entries({ x1: start.x, y1: start.y, x2: end.x, y2: end.y })) line.setAttribute(name, value);
        spot.setAttribute('cx', start.x);
        spot.setAttribute('cy', start.y);
    }

    function place() {
        const zoom = map.getZoom(), { clientWidth: width, clientHeight: height } = map.getContainer();
        const free = zoom < GONE_FROM && all.length ? room() : null;
        layer.hidden = !free;
        hint.hidden = flat();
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
    map.on('move', place);
    map.on('resize', place);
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

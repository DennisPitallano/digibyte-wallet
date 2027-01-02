// What the merchant map shows, worked out from the list of places (specs/048). No page and no network here, so it can be tested alone.

const RADIANS = Math.PI / 180;
const names = new Intl.Collator('en');

/** Done once: everything below keeps this order, so moving the map needs no sorting. */
export const byName = places => [...places].sort((a, b) => names.compare(a.name, b.name));

/** Kilometres between two points, the short way round. */
export function distance(a, b) {
    const dLat = (b.lat - a.lat) * RADIANS, dLon = (b.lon - a.lon) * RADIANS;
    const h = Math.sin(dLat / 2) ** 2 + Math.cos(a.lat * RADIANS) * Math.cos(b.lat * RADIANS) * Math.sin(dLon / 2) ** 2;
    return 2 * 6371 * Math.asin(Math.min(1, Math.sqrt(h)));
}

/** Places with their distance from a point, closest first. */
export const nearest = (places, from) =>
    places.map(place => ({ place, km: distance(from, place) })).sort((a, b) => a.km - b.km);

export function distanceText(km, approx) {
    const text = km < 1 ? 'less than 1 km' : km < 10 ? `${km.toFixed(1)} km` : `${Math.round(km).toLocaleString('en')} km`;
    return approx ? `about ${text}` : text;
}

/** @param bounds { west, south, east, north }, or null for everything. East and west may lie beyond the date line. */
export function inView(places, bounds) {
    if (!bounds) return places;
    const { west, south, east, north } = bounds;
    return places.filter(({ lat, lon }) => lat >= south && lat <= north
        && [lon - 360, lon, lon + 360].some(l => l >= west && l <= east));
}

/**
 * The rows of the list: the places in view. Closest first from `from`, if given, with distances; otherwise in the order given.
 * @returns {{ place, km? }[]}
 */
export function rows(places, bounds, from) {
    const shown = inView(places, bounds);
    return from ? nearest(shown, from) : shown.map(place => ({ place }));
}

/** Without case or accents, so "cafe" finds "Café". */
export const fold = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim();

/** Places whose name has a word starting with the text; names starting with it come first. */
export function searchNames(places, text, limit = 5) {
    const wanted = fold(text);
    if (!wanted) return [];
    const first = [], later = [];
    for (const place of places) {
        const name = fold(place.name);
        if (name.startsWith(wanted)) first.push(place);
        else if (new RegExp(`[^\\p{L}\\p{N}]${wanted.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`, 'u').test(name)) later.push(place);
    }
    return [...first, ...later].slice(0, limit);
}

/** Links that open directions in the visitor's own maps app. An approximate place only has its area's centre to go to. */
export function directions({ lat, lon }) {
    const to = `${lat},${lon}`;
    return [
        { name: 'Apple Maps', href: `https://maps.apple.com/?daddr=${to}` },
        { name: 'Google Maps', href: `https://www.google.com/maps/dir/?api=1&destination=${encodeURIComponent(to)}` },
        { name: 'OpenStreetMap', href: `https://www.openstreetmap.org/directions?route=${encodeURIComponent(`;${to}`)}` },
    ];
}

/** The places as points for the map. */
export const toPoints = places => ({
    type: 'FeatureCollection',
    features: places.map(({ id, kind, cat, name, lat, lon, approx }) => ({
        type: 'Feature', properties: { id, kind, cat, name, approx }, geometry: { type: 'Point', coordinates: [lon, lat] },
    })),
});

/** Photos of the street at a point, on Google's own page: a plain link, so nothing is loaded from Google before it is opened. */
export const streetView = ({ lat, lon }) => `https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=${encodeURIComponent(`${lat},${lon}`)}`;

/** The smallest box around some points, across the date line if that is shorter: [[west, south], [east, north]]. */
export function box(points) {
    const lats = points.map(p => p.lat), first = points[0].lon;
    const lons = points.map(({ lon }) => first + ((lon - first + 540) % 360) - 180);
    return [[Math.min(...lons), Math.min(...lats)], [Math.max(...lons), Math.max(...lats)]];
}

/**
 * A few places to start with, for a list of the whole world: new ones and recently paid ones, each place once. Which of them is left to
 * chance, so that it isn't always the first of the alphabet.
 * @returns [{ title, places }]
 */
export function highlights(places, most = 3, random = Math.random) {
    const some = from => {
        const left = [...from], taken = [];
        while (left.length && taken.length < most) taken.push(...left.splice(Math.floor(random() * left.length), 1));
        return taken;
    };
    const fresh = some(places.filter(p => p.new));
    const groups = [{ title: 'New', places: fresh }, { title: 'Recently paid with DGB', places: some(places.filter(p => p.paid && !fresh.includes(p))) }].filter(g => g.places.length);
    return groups.length || !places.length ? groups : [{ title: 'A few to start with', places: some(places) }];
}

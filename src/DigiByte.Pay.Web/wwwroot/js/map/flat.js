// The flat view of the merchant map (specs/048 US6): every country in a colour for how many places it has, until the map is close.
// The shapes of the countries are only loaded when someone asks for this view.
import { PHOTO_UNTIL, DRAWN_FROM } from './earth.js';
import { readCountries } from './map-data.js';

/** From how many places on each colour counts; the first is for none. */
export const STEPS = [0, 1, 5, 20, 100];
export const SHADES = {
    light: { none: '#d3dbe6', sea: '#eaf2fb', line: '#ffffff', steps: ['#a9cdf2', '#63a3e3', '#2673c4', '#0b458a'] },
    dark: { none: '#1d3656', sea: '#001529', line: '#001529', steps: ['#1f5a96', '#2f7fcc', '#5ba6ee', '#a9d4ff'] },
};
/** From here on a click means the map, not a country. */
export const COUNTRIES_UNTIL = (PHOTO_UNTIL + DRAWN_FROM) / 2;

/** Which step a number of places is on. */
export const stepOf = count => STEPS.findLastIndex(from => count >= from);

/** What the legend says for each step. */
export const legend = () => STEPS.map((from, i) => !from ? 'None' : i === STEPS.length - 1 ? `${from}+` : `${from}–${STEPS[i + 1] - 1}`);

/** The colour of each country, as the map library wants it. @param counts a Map from country code to number of places */
export function shading(counts, { none, steps }) {
    const pairs = [...counts].filter(([, count]) => count > 0).flatMap(([cc, count]) => [cc, steps[stepOf(count) - 1]]);
    return pairs.length ? ['match', ['get', 'cc'], ...pairs, none] : none;
}

/** @param load reads one of the map's files; @param shades gives the current theme's colours */
export function addCountries(map, above, { load, shades, onFail }) {
    let counts = new Map(), on = false, asked = null;
    const colour = () => { if (map.getLayer('countries')) map.setPaintProperty('countries', 'fill-color', shading(counts, shades())); };
    const visible = () => { if (map.getLayer('countries')) map.setLayoutProperty('countries', 'visibility', on ? 'visible' : 'none'); };
    const fetchThem = () => asked ??= fetchNow();
    async function fetchNow() {
        try {
            const data = readCountries(await load('countries.json'));
            if (!map.style) return;  // gone meanwhile
            map.addSource('countries', { type: 'geojson', data });
            map.addLayer({
                id: 'countries', type: 'fill', source: 'countries', maxzoom: DRAWN_FROM,
                paint: { 'fill-antialias': false, 'fill-opacity': ['interpolate', ['linear'], ['zoom'], PHOTO_UNTIL, 1, DRAWN_FROM, 0] },
            }, above);
            colour();
            visible();
        } catch { asked = null; onFail(); }
    }
    return {
        /** Settles when the countries are there, or can't be. */
        async show(value) { on = value; visible(); if (on) await fetchThem(); },
        count(value) { counts = value; colour(); },
        recolour: colour,
        retry() { if (on) fetchThem(); },
        /** The code of the country at a point of the screen, or null. */
        at(point) {
            if (!on || !map.getLayer('countries') || map.getZoom() >= COUNTRIES_UNTIL) return null;
            return map.queryRenderedFeatures(point, { layers: ['countries'] })[0]?.properties.cc ?? null;
        },
    };
}

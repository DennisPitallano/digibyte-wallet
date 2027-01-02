// The world map under every merchant map view (specs/048 contracts/ui.md): borders and town names, all from this site.
// Streets close up come from another company (streets.js).
// Loads the map library only when a page asks for a map.
import { readBorders, readTowns } from './map-data.js';
import { addEarth, between, either, PHOTO_UNTIL } from './earth.js';
import { fadeAtEdge, FLAT_ZOOM, nameClearness } from './discover.js';
import { addCountries, SHADES } from './flat.js';
import { addStreets } from './streets.js';

const LIBRARY = '/vendor/maplibre/';
const DATA = '/data/map/';
const MAX_ZOOM = 14;
/** With streets there is something to see closer up. */
const MAX_STREET_ZOOM = 17;

const COLOURS = {
    light: { sea: '#dbe7f3', land: '#ffffff', line: '#93a5bd', text: '#334155', halo: '#ffffff', area: '#0066cc' },
    dark: { sea: '#001529', land: '#0a2a55', line: '#4577b8', text: '#dbe7f3', halo: '#0a2a55', area: '#80b3ff' },
};

/** On the photo of Earth, which looks the same in both themes. */
const ON_PHOTO = { line: 'rgba(255, 255, 255, 0.38)', text: '#ffffff', halo: 'rgba(0, 21, 41, 0.75)' };

const isDark = () => document.documentElement.classList.contains('dark');
let lessMotion;
export const reducedMotion = () => (lessMotion ??= window.matchMedia('(prefers-reduced-motion: reduce)')).matches;

/** The current theme's colours, for layers a page adds itself. */
export const colours = () => COLOURS[isDark() ? 'dark' : 'light'];

export function canDraw() {
    try { return !!document.createElement('canvas').getContext('webgl2'); } catch { return false; }
}

function addStyles() {
    if (document.querySelector('link[data-map-library]')) return;
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = `${LIBRARY}maplibre-gl.css`;
    link.dataset.mapLibrary = '';
    document.head.append(link);
}

async function json(name) {
    const response = await fetch(DATA + name);
    if (!response.ok) throw new Error(`${name}: ${response.status}`);
    return response.json();
}

const empty = { type: 'FeatureCollection', features: [] };

/** @param c the theme's colours */
const names = c => ({
    type: 'symbol',
    // Smaller towns appear while zooming in.
    filter: ['<=', ['get', 'size'], ['step', ['zoom'], 1, 3, 2, 4, 3, 5, 4, 6, 5, 7, 6]],
    // No "glyphs" address in this style: the names are drawn with the device's own fonts.
    layout: { 'text-field': ['get', 'name'], 'text-size': 12, 'symbol-sort-key': ['get', 'order'], 'text-padding': 6,
        // Close up, next to a pin or group that is in the way. Further out that would be in another country.
        'text-variable-anchor': ['step', ['zoom'], ['literal', ['center']], 9, ['literal', ['center', 'bottom', 'top', 'left', 'right']]], 'text-radial-offset': 1.8 },
    paint: { 'text-color': c.text, 'text-halo-color': c.halo, 'text-halo-width': 1.2, 'text-opacity': ['coalesce', ['feature-state', 'clear'], 1] },
});

function style() {
    const c = colours();
    return {
        version: 8,
        projection: { type: 'globe' },
        sources: Object.fromEntries(['land', 'lines', 'cities', 'towns'].map(id => [id, { type: 'geojson', data: empty }])),
        layers: [
            { id: 'sea', type: 'background', paint: { 'background-color': c.sea } },
            { id: 'land', type: 'fill', source: 'land', paint: { 'fill-color': c.land, 'fill-antialias': false } },
            { id: 'lines', type: 'line', source: 'lines', paint: { 'line-color': c.line, 'line-width': 0.8 } },
            // The largest ones, as long as the globe has an edge: few enough to fade there without slowing a phone down.
            { ...names(c), id: 'cities', source: 'cities', maxzoom: FLAT_ZOOM },
            { ...names(c), id: 'towns', source: 'towns', minzoom: FLAT_ZOOM },
        ],
    };
}

/** @param tint gives the colour to use from one for the photo and one for the simple map */
function applyTheme(map, tint, flat) {
    const c = colours(), f = SHADES[isDark() ? 'dark' : 'light'];
    map.setPaintProperty('sea', 'background-color', flat ? between(f.sea, c.sea) : c.sea);
    map.setPaintProperty('land', 'fill-color', flat ? between(f.none, c.land) : c.land);
    map.setPaintProperty('lines', 'line-color', flat ? between(f.line, c.line) : tint(ON_PHOTO.line, c.line));
    for (const layer of ['cities', 'towns']) {
        map.setPaintProperty(layer, 'text-color', tint(ON_PHOTO.text, c.text, either));
        map.setPaintProperty(layer, 'text-halo-color', tint(ON_PHOTO.halo, c.halo, either));
    }
}

/**
 * Draws the map in `container`. Resolves once it can be used, before all borders have arrived.
 * @param options.label what screen readers call the map
 * @param options.streets whether to show streets close up, which the visitor's browser then gets from OpenFreeMap
 * @param options.photo whether the globe is a photo of Earth while all of it is in view
 * @param options.onPartial called when some of the background couldn't load
 * @returns {{ map, library, load, streets, countries, tint, setFlat, dispose }} or null; `load()` tries the background again when this browser can't draw it
 */
export async function createMap(container, { center = [10, 25], zoom = 1.2, label = 'Map', streets = false, photo = false, onPartial, onTheme } = {}) {
    if (!canDraw()) return null;
    addStyles();
    const library = await import(`${LIBRARY}maplibre-gl.mjs`);
    let map;
    try {
        map = new library.Map({
            container, center, zoom, style: style(), maxZoom: streets ? MAX_STREET_ZOOM : MAX_ZOOM, minZoom: 0.5, dragRotate: false, pitchWithRotate: false, touchPitch: false,
            fadeDuration: reducedMotion() ? 0 : 200, locale: { 'Map.Title': label },
            attributionControl: { compact: true, customAttribution: '<a href="https://www.naturalearthdata.com/" target="_blank" rel="noopener noreferrer">Natural Earth</a> · <a href="https://www.geonames.org/" target="_blank" rel="noopener noreferrer">GeoNames</a>' },
        });
    } catch { return null; }
    map.touchZoomRotate.disableRotation();
    map.addControl(new library.NavigationControl({ showCompass: false }), 'top-right');
    map.addControl(new library.ScaleControl({}), 'bottom-left');
    await new Promise(done => map.once('style.load', done));

    let gone = false, big = [];
    if (photo) fadeAtEdge(map, 'cities', { spots: zoom => big.filter(t => t.size <= (zoom < 3 ? 1 : zoom < 4 ? 2 : 3)), clearAt: nameClearness });
    const show = data => {
        if (gone) return;
        const { land, lines } = readBorders(data);
        map.getSource('land').setData(land);
        map.getSource('lines').setData(lines);
    };
    // The rough outline first, so something shows quickly.
    const loadWorld = () => json('borders-small.json').then(show, () => {}).then(() => Promise.all([
        json('borders.json').then(show),
        json('towns.json').then(data => {
            if (gone) return;
            const towns = readTowns(data);
            // As many as the filter of their layer shows that far out.
            const cities = towns.features.filter(t => t.properties.size <= 3);
            big = cities.map(({ id, properties: { size }, geometry: { coordinates: [lon, lat] } }) => ({ id, size, lat, lon }));
            map.getSource('cities').setData({ ...towns, features: cities });
            map.getSource('towns').setData(towns);
        }),
    ])).catch(() => { if (!gone) onPartial?.(); });
    loadWorld();
    const close = streets ? addStreets(map, isDark, () => { if (!gone) onPartial?.(); }) : null;
    const load = () => { loadWorld(); close?.retry(); countries?.retry(); };

    let onPhoto = false, flat = false, covered = false;
    const tint = (bright, drawn, blend = between) => onPhoto && !flat ? blend(bright, drawn) : drawn;
    const countries = photo ? addCountries(map, 'lines', { load: json, shades: () => SHADES[isDark() ? 'dark' : 'light'], onFail: () => { if (!gone) onPartial?.(); } }) : null;
    /** Everything that differs between the photo, the flat view and the two themes. */
    const paint = () => {
        applyTheme(map, tint, flat);
        countries?.recolour();
        if (map.getLayer('earth')) map.setLayoutProperty('earth', 'visibility', flat ? 'none' : 'visible');
        for (const [id, type] of [['sea', 'background'], ['land', 'fill']])
            map.setPaintProperty(id, `${type}-opacity`, covered && !flat ? ['interpolate', ['linear'], ['zoom'], PHOTO_UNTIL - 0.3, 0, PHOTO_UNTIL, 1] : 1);
        onTheme?.();
    };
    /** Changes between the globe and the flat view of whole countries. Close up both are the same map. */
    const setFlat = value => {
        if (flat === value) return Promise.resolve();
        flat = value;
        map.setProjection({ type: flat ? 'mercator' : 'globe' });
        const there = countries?.show(flat);
        paint();
        return there;
    };
    if (photo) addEarth(map, 'lines', {
        still: reducedMotion(), hidden: () => flat,
        onReady(wait) {
            onPhoto = true;
            paint();
            // Once the photo covers it, the simple globe goes, or its rough edge would stick out.
            setTimeout(() => {
                if (gone || !map.getLayer('earth')) return;
                covered = true;
                paint();
            }, wait);
        },
    }).catch(error => console.error(error));

    const themes = new MutationObserver(() => { paint(); close?.recolour(); });
    themes.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
    return {
        map, library, load, streets: close, countries, tint, setFlat,
        dispose() {
            gone = true;
            themes.disconnect();
            map.remove();
        },
    };
}

/**
 * Moves there: flying, or at once when the visitor asked for less motion. What would take longer than 2.5 seconds is a jump too,
 * unless `flight` says how long it may take, in milliseconds.
 */
export function goTo(map, lat, lon, zoom, flight) {
    map.flyTo({ center: [lon, lat], zoom, ...(reducedMotion() ? { duration: 0 } : flight ? { duration: flight } : { maxDuration: 2500 }) });
}

/** A circle around the centre of an approximate area, about 1 km across, as GeoJSON. */
export function areaCircle(lat, lon, metres = 800) {
    const dLat = metres / 111_320, dLon = dLat / Math.max(0.01, Math.cos(lat * Math.PI / 180));
    const ring = Array.from({ length: 49 }, (_, i) => {
        const angle = (i % 48) * Math.PI / 24;
        return [lon + dLon * Math.cos(angle), lat + dLat * Math.sin(angle)];
    });
    return { type: 'Feature', properties: {}, geometry: { type: 'Polygon', coordinates: [ring] } };
}

/** Adds the soft circle used for approximate places and returns a function that moves or hides it. */
export function addArea(map) {
    map.addSource('area', { type: 'geojson', data: empty });
    map.addLayer({ id: 'area', type: 'fill', source: 'area', paint: { 'fill-color': colours().area, 'fill-opacity': 0.25 } }, 'towns');
    map.addLayer({ id: 'area-edge', type: 'line', source: 'area', paint: { 'line-color': colours().area, 'line-width': 2 } }, 'towns');
    return spot => map.getSource('area').setData(spot ? areaCircle(spot.lat, spot.lon) : empty);
}

export function recolourArea(map) {
    if (!map.getLayer('area')) return;
    map.setPaintProperty('area', 'fill-color', colours().area);
    map.setPaintProperty('area-edge', 'line-color', colours().area);
}

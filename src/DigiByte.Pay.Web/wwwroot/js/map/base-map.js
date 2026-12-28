// The world map under every merchant map view (specs/048 contracts/ui.md): borders and town names, all from this site.
// Only the public map adds streets close up, from another company (streets.js).
// Loads the map library only when a page asks for a map.
import { readBorders, readTowns } from './map-data.js';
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

const isDark = () => document.documentElement.classList.contains('dark');
export const reducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;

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

function style() {
    const c = colours();
    return {
        version: 8,
        projection: { type: 'globe' },
        sources: Object.fromEntries(['land', 'lines', 'towns'].map(id => [id, { type: 'geojson', data: empty }])),
        layers: [
            { id: 'sea', type: 'background', paint: { 'background-color': c.sea } },
            { id: 'land', type: 'fill', source: 'land', paint: { 'fill-color': c.land, 'fill-antialias': false } },
            { id: 'lines', type: 'line', source: 'lines', paint: { 'line-color': c.line, 'line-width': 0.8 } },
            {
                id: 'towns', type: 'symbol', source: 'towns',
                // Smaller towns appear while zooming in.
                filter: ['<=', ['get', 'size'], ['step', ['zoom'], 1, 3, 2, 4, 3, 5, 4, 6, 5, 7, 6]],
                // No "glyphs" address in this style: the names are drawn with the device's own fonts.
                layout: { 'text-field': ['get', 'name'], 'text-size': 12, 'symbol-sort-key': ['get', 'order'], 'text-padding': 6,
                    // Close up, next to a pin or group that is in the way. Further out that would be in another country.
                    'text-variable-anchor': ['step', ['zoom'], ['literal', ['center']], 9, ['literal', ['center', 'bottom', 'top', 'left', 'right']]], 'text-radial-offset': 1.8 },
                paint: { 'text-color': c.text, 'text-halo-color': c.halo, 'text-halo-width': 1.2 },
            },
        ],
    };
}

function applyTheme(map) {
    const c = colours();
    map.setPaintProperty('sea', 'background-color', c.sea);
    map.setPaintProperty('land', 'fill-color', c.land);
    map.setPaintProperty('lines', 'line-color', c.line);
    map.setPaintProperty('towns', 'text-color', c.text);
    map.setPaintProperty('towns', 'text-halo-color', c.halo);
}

/**
 * Draws the map in `container`. Resolves once it can be used, before all borders have arrived.
 * @param options.label what screen readers call the map
 * @param options.streets whether to show streets close up, which the visitor's browser then gets from OpenFreeMap
 * @param options.onPartial called when some of the background couldn't load
 * @returns {{ map, library, load, streets, dispose }} or null; `load()` tries the background again when this browser can't draw it
 */
export async function createMap(container, { center = [10, 25], zoom = 1.2, label = 'Map', streets = false, onPartial, onTheme } = {}) {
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

    let gone = false;
    const show = data => {
        if (gone) return;
        const { land, lines } = readBorders(data);
        map.getSource('land').setData(land);
        map.getSource('lines').setData(lines);
    };
    // The rough outline first, so something shows quickly.
    const loadWorld = () => json('borders-small.json').then(show, () => {}).then(() => Promise.all([
        json('borders.json').then(show),
        json('towns.json').then(data => { if (!gone) map.getSource('towns').setData(readTowns(data)); }),
    ])).catch(() => { if (!gone) onPartial?.(); });
    loadWorld();
    const close = streets ? addStreets(map, isDark, () => { if (!gone) onPartial?.(); }) : null;
    const load = () => { loadWorld(); close?.retry(); };

    const themes = new MutationObserver(() => { applyTheme(map); close?.recolour(); onTheme?.(); });
    themes.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
    return {
        map, library, load, streets: close,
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

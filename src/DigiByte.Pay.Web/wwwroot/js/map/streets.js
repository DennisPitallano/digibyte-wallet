// Streets for whoever zooms into a town (specs/048 research R21), drawn over the simple world map from OpenFreeMap's OpenStreetMap data.
// OpenFreeMap is another company: nothing is asked of it before the map is this close, or while `hold(true)` applies.

const TILES = 'https://tiles.openfreemap.org/planet';
/** A little further out than where a town search goes, which can end just below 11. */
export const STREETS_FROM = 10.5;
/** Ours, not the one that comes with the data: the map library puts it on the page as HTML. */
const CREDIT = ['https://openfreemap.org|OpenFreeMap', 'https://www.openmaptiles.org/|© OpenMapTiles', 'https://www.openstreetmap.org/copyright|© OpenStreetMap']
    .map(link => link.split('|')).map(([href, text]) => `<a href="${href}" target="_blank" rel="noopener noreferrer">${text}</a>`).join(' · ');

const COLOURS = {
    light: { land: '#f3f5f8', green: '#dcebdd', water: '#c5d9ec', building: '#e3e7ee', edge: '#c3ccd9', road: '#ffffff', main: '#fbe7b5', rail: '#b6bfcd', border: '#7c8ba1', text: '#475569', halo: '#ffffff' },
    dark: { land: '#0a2a55', green: '#0d3a4f', water: '#001529', building: '#123768', edge: '#051d3f', road: '#2b4f82', main: '#4a72ab', rail: '#3b5f92', border: '#80a3d3', text: '#c3d3e8', halo: '#0a2a55' },
};

const MAIN = ['motorway', 'trunk', 'primary'], MIDDLE = ['secondary', 'tertiary'], SMALL = ['minor', 'service'];
const isClass = classes => ['in', ['get', 'class'], ['literal', classes]];
const width = (...stops) => ['interpolate', ['exponential', 1.5], ['zoom'], ...stops];
const WIDTHS = { main: [11, 1.5, 14, 5, 17, 18], middle: [11, 0.8, 14, 3.5, 17, 14], small: [13, 0.6, 14, 1.8, 17, 9] };
const wider = stops => stops.map((value, i) => i % 2 ? value + 1.5 : value);
/** As written on the spot, or in Latin letters where the map library can't draw the script. */
const NAME = ['case', ['is-supported-script', ['coalesce', ['get', 'name'], '']], ['coalesce', ['get', 'name'], ''], ['coalesce', ['get', 'name:latin'], '']];

function layers(c) {
    const line = (id, sourceLayer, filter, colour, stops, minzoom = STREETS_FROM) => ({
        id, type: 'line', 'source-layer': sourceLayer, minzoom, filter, layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': colour, 'line-width': width(...stops) },
    });
    const fill = (id, sourceLayer, colour, minzoom = STREETS_FROM) => ({ id, type: 'fill', 'source-layer': sourceLayer, minzoom, paint: { 'fill-color': colour } });
    const text = { 'text-color': c.text, 'text-halo-color': c.halo, 'text-halo-width': 1.2 };
    return [
        // Hides the rough coast of the world map once there is a better one.
        { id: 'street-land', type: 'background', minzoom: STREETS_FROM, paint: { 'background-color': c.land } },
        { ...fill('street-woods', 'landcover', c.green), filter: isClass(['wood', 'grass']) },
        fill('street-parks', 'park', c.green),
        fill('street-water', 'water', c.water),
        line('street-rivers', 'waterway', ['!=', ['get', 'brunnel'], 'tunnel'], c.water, [11, 0.8, 17, 5]),
        fill('street-buildings', 'building', c.building, 14),
        line('street-rail', 'transportation', isClass(['rail']), c.rail, [11, 0.6, 17, 2]),
        line('street-small-edge', 'transportation', isClass(SMALL), c.edge, wider(WIDTHS.small), 13),
        line('street-middle-edge', 'transportation', isClass(MIDDLE), c.edge, wider(WIDTHS.middle)),
        line('street-main-edge', 'transportation', isClass(MAIN), c.edge, wider(WIDTHS.main)),
        line('street-paths', 'transportation', isClass(['path', 'track']), c.edge, [15, 0.8, 17, 2], 15),
        line('street-small', 'transportation', isClass(SMALL), c.road, WIDTHS.small, 13),
        line('street-middle', 'transportation', isClass(MIDDLE), c.road, WIDTHS.middle),
        line('street-main', 'transportation', isClass(MAIN), c.main, WIDTHS.main),
        line('street-borders', 'boundary', ['==', ['get', 'admin_level'], 2], c.border, [11, 1.5, 17, 3]),
        {
            id: 'street-names', type: 'symbol', 'source-layer': 'transportation_name', minzoom: 13, filter: isClass([...MAIN, ...MIDDLE, ...SMALL]),
            layout: { 'symbol-placement': 'line', 'text-field': NAME, 'text-size': ['interpolate', ['linear'], ['zoom'], 13, 11, 17, 14], 'symbol-spacing': 350 }, paint: text,
        },
        {
            id: 'street-places', type: 'symbol', 'source-layer': 'place', minzoom: STREETS_FROM, maxzoom: 16, filter: isClass(['village', 'suburb', 'quarter']),
            layout: { 'text-field': NAME, 'text-size': 12, 'text-padding': 12, 'text-max-width': 8 }, paint: text,
        },
    ].map(layer => layer.type === 'background' ? layer : { ...layer, source: 'streets' });
}

/**
 * @param dark tells whether the dark theme is on
 * @param onFail called when streets can't be loaded; the simple map stays
 * @returns {{ hold, recolour, retry }}
 */
export function addStreets(map, dark, onFail) {
    let held = false, seen = false;
    const own = () => layers(COLOURS[dark() ? 'dark' : 'light']);
    const cover = () => map.setPaintProperty('street-land', 'background-opacity', seen ? 1 : 0);
    const remove = () => {
        if (!map.getSource('streets')) return;
        for (const { id } of own()) map.removeLayer(id);
        map.removeSource('streets');
        map.getContainer().classList.remove('has-streets');
        seen = false;
    };
    const update = () => {
        const there = map.getSource('streets');
        // Taken away and not just hidden: then it is certain that nothing is asked for.
        if (held) { remove(); return; }
        if (there || map.getZoom() < STREETS_FROM) return;
        map.addSource('streets', { type: 'vector', url: TILES, attribution: CREDIT });
        const order = map.getLayersOrder(), above = order[order.indexOf('lines') + 1];
        for (const layer of own()) map.addLayer(layer, above);
        cover();
        // Shows the credits on the map too.
        map.getContainer().classList.add('has-streets');
    };
    map.on('zoom', update);
    map.on('sourcedata', e => {
        if (e.sourceId !== 'streets' || !e.tile || e.tile.state !== 'loaded' || seen || !map.getLayer('street-land')) return;
        seen = true;
        cover();
    });
    map.on('error', e => {
        if (e.sourceId === 'streets') onFail?.();
        else console.error(e.error);
    });
    update();
    return {
        /** No streets, and nothing asked of OpenFreeMap, until it is let go. */
        hold(on) { held = on; update(); },
        recolour() {
            if (!map.getSource('streets')) return;
            for (const { id, paint } of own()) for (const [property, value] of Object.entries(paint)) if (property.endsWith('-color')) map.setPaintProperty(id, property, value);
        },
        retry() { remove(); update(); },
    };
}

// The places on the merchant map (specs/048 contracts/ui.md, "Pins"): groups with a count, filled drops for DigiPay stores, outlined
// diamonds for community places, both with a symbol for the kind of business, and soft circles for approximate ones, which never get a point.
import { areaCircle, colours } from './base-map.js';
import { CATEGORIES } from './card.js';
import { fadeAtEdge } from './discover.js';
import { toPoints } from './view.js';

const BLUE = '#0052a3';
/** Up to here places are grouped; one step further everything stands alone. */
export const LAST_GROUPED_ZOOM = 13;
/** From here an area is drawn at its real size. */
const AREAS_FROM = 10;
const DROP = 'M16 1C8 1 2 7 2 15c0 10 14 24 14 24s14-14 14-24C30 7 24 1 16 1z';

const none = { type: 'FeatureCollection', features: [] };

/** What kind of business it is, as lines on a 24 by 24 grid. */
const SYMBOLS = {
    food: 'M7 3v7a2.5 2.5 0 0 0 5 0V3M9.5 3v18M17 21V3c-2.5 1.5-3 5-3 9h3',
    shopping: 'M5 8h14l1 13H4zM8.5 10.5V7a3.5 3.5 0 0 1 7 0v3.5',
    services: 'M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-8 8l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 8-8z',
    travel: 'M3 5v15M3 17h18M21 20v-6a3 3 0 0 0-3-3h-7v6M7 13.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z',
    health: 'M12 20.5C5.5 15.5 3 12.5 3 9a4.7 4.7 0 0 1 9-2 4.7 4.7 0 0 1 9 2c0 3.5-2.5 6.5-9 11.5z',
    entertainment: 'M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z',
    other: 'M12 3l2.7 5.7 6.3.8-4.6 4.3 1.2 6.2L12 17l-5.6 3 1.2-6.2L3 9.5l6.3-.8z',
};

/** A picture in twice the size it is shown in, drawn in the units of its own shape. */
function draw(width, height, scale, paint) {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [width * scale, height * scale];
    const c = canvas.getContext('2d');
    c.scale(scale, scale);
    c.lineJoin = c.lineCap = 'round';
    paint(c);
    return c.getImageData(0, 0, canvas.width, canvas.height);
}

function symbol(c, category, x, y, size) {
    c.translate(x - size / 2, y - size / 2);
    c.scale(size / 24, size / 24);
    c.strokeStyle = BLUE;
    c.lineWidth = 2.5;
    c.stroke(new Path2D(SYMBOLS[category]));
}

/** The pin of a DigiPay store: a filled drop, with the kind of business on a white disc. */
const pinImage = category => draw(32, 40, 2.5, c => {
    const drop = new Path2D(DROP);
    c.fillStyle = BLUE;
    c.strokeStyle = '#ffffff';
    c.lineWidth = 2;
    c.fill(drop);
    c.stroke(drop);
    c.fillStyle = '#ffffff';
    c.beginPath();
    c.arc(16, 15, 10.5, 0, 7);
    c.fill();
    symbol(c, category, 16, 15, 14);
});

/** A community place: an outlined diamond, so another shape and not just another colour (FR-032). Its lowest point is the place. */
const diamondImage = category => draw(40, 40, 2, c => {
    const diamond = new Path2D('M20 4 36 20 20 36 4 20z');
    for (const [colour, width] of [['#ffffff', 7], [BLUE, 3]]) {
        c.strokeStyle = colour;
        c.lineWidth = width;
        c.stroke(diamond);
    }
    c.fillStyle = '#ffffff';
    c.fill(diamond);
    symbol(c, category, 20, 20, 14);
});

/** @param tint as in base-map.js: picks between a colour for the photo of Earth and one for the simple map */
export function addPins(map, tint = (_, drawn) => drawn) {
    for (const category of Object.keys(SYMBOLS)) {
        map.addImage(`pin-${category}`, pinImage(category), { pixelRatio: 2 });
        map.addImage(`diamond-${category}`, diamondImage(category), { pixelRatio: 2 });
    }
    map.addSource('places', { type: 'geojson', data: none, cluster: true, clusterRadius: 44, clusterMaxZoom: LAST_GROUPED_ZOOM });
    for (const id of ['areas', 'chosen', 'pointed', 'me']) map.addSource(id, { type: 'geojson', data: none });

    const area = { 'fill-color': colours().area, 'fill-opacity': 0.25 };
    const single = ['!', ['has', 'point_count']];
    const category = ['match', ['get', 'cat'], Object.keys(SYMBOLS), ['get', 'cat'], 'other'];
    const pin = { 'icon-image': ['concat', ['match', ['get', 'kind'], 'place', 'diamond-', 'pin-'], category], 'icon-anchor': 'bottom', 'icon-allow-overlap': true };
    const name = {
        // Close up, what it is stands under the name.
        'text-field': ['step', ['zoom'], ['format', ''], 11, ['format', ['get', 'name'], '\n', ['match', ['get', 'cat'], ...Object.entries(CATEGORIES).flat(), CATEGORIES.other], { 'font-scale': 0.85 }]],
        'text-size': 13, 'text-anchor': 'top', 'text-offset': [0, 0.3], 'text-optional': true, 'text-max-width': 12,
    };
    const clear = ['coalesce', ['feature-state', 'clear'], 1];
    const text = { 'text-color': colours().text, 'text-halo-color': colours().halo, 'text-halo-width': 1.5 };
    map.addLayer({ id: 'areas', type: 'fill', source: 'areas', minzoom: AREAS_FROM, paint: area });
    map.addLayer({ id: 'areas-edge', type: 'line', source: 'areas', minzoom: AREAS_FROM, paint: { 'line-color': colours().area, 'line-width': 1.5 } });
    map.addLayer({
        id: 'area-dots', type: 'circle', source: 'places', maxzoom: AREAS_FROM, filter: ['all', single, ['get', 'approx']],
        paint: { 'circle-radius': 12, 'circle-color': colours().area, 'circle-opacity': 0.3, 'circle-stroke-color': colours().area, 'circle-stroke-width': 1.5 },
    });
    map.addLayer({ id: 'area-names', type: 'symbol', source: 'places', minzoom: 11, filter: ['all', single, ['get', 'approx']], layout: { ...name, 'text-anchor': 'center', 'text-offset': [0, 0] }, paint: text });
    map.addLayer({ id: 'stores', type: 'symbol', source: 'places', filter: ['all', single, ['!', ['get', 'approx']]], layout: { ...pin, ...name }, paint: text });
    map.addLayer({
        id: 'groups', type: 'circle', source: 'places', filter: ['has', 'point_count'],
        paint: { 'circle-radius': ['step', ['get', 'point_count'], 17, 10, 21, 100, 26], 'circle-color': BLUE, 'circle-stroke-color': '#ffffff', 'circle-stroke-width': 2,
            'circle-opacity': clear, 'circle-stroke-opacity': clear },
    });
    map.addLayer({
        id: 'group-counts', type: 'symbol', source: 'places', filter: ['has', 'point_count'],
        layout: { 'text-field': ['get', 'point_count_abbreviated'], 'text-size': 14, 'text-allow-overlap': true }, paint: { 'text-color': '#ffffff', 'text-opacity': clear },
    });
    fadeAtEdge(map, 'places');
    map.addLayer({ id: 'chosen', type: 'symbol', source: 'chosen', layout: { ...pin, 'icon-size': 1.25 } });
    // A place someone points at in the list: its own pin, also where a group stands for it.
    map.addLayer({
        id: 'pointed-spot', type: 'circle', source: 'pointed',
        paint: { 'circle-radius': 15, 'circle-color': '#ffb020', 'circle-opacity': 0.45, 'circle-stroke-color': '#ffb020', 'circle-stroke-width': 2.5 },
    });
    map.addLayer({ id: 'pointed', type: 'symbol', source: 'pointed', filter: ['!', ['get', 'approx']], layout: { ...pin, 'icon-size': 1.25 } });
    map.addLayer({
        id: 'me', type: 'circle', source: 'me', paint: { 'circle-radius': 7, 'circle-color': '#c2410c', 'circle-stroke-color': '#ffffff', 'circle-stroke-width': 3 },
    });

    const around = ({ x, y }, pixels) => [[x - pixels, y - pixels], [x + pixels, y + pixels]];
    const far = (feature, point) => {
        const at = map.project(feature.geometry.coordinates);
        return Math.hypot(at.x - point.x, at.y - point.y);
    };
    return {
        set(places) {
            map.getSource('places').setData(toPoints(places));
            map.getSource('areas').setData({
                type: 'FeatureCollection',
                features: places.filter(p => p.approx).map(p => ({ ...areaCircle(p.lat, p.lon), properties: { id: p.id } })),
            });
        },
        choose(place) { map.getSource('chosen').setData(place && !place.approx ? toPoints([place]) : none); },
        point(place) { map.getSource('pointed').setData(place ? toPoints([place]) : none); },
        me(spot) { map.getSource('me').setData(spot ? toPoints([{ id: 'me', name: '', approx: false, ...spot }]) : none); },
        /** What is at a point of the screen: `{ group }`, `{ ids }`, or null. */
        at(point) {
            // Groups are found by their count: asking for the circles misses many of them on the globe (research R2).
            const groups = map.queryRenderedFeatures(around(point, 24), { layers: ['group-counts'] })
                .map(feature => ({ feature, pixels: far(feature, point) })).filter(g => g.pixels <= 28).sort((a, b) => a.pixels - b.pixels);
            if (groups.length) return { group: groups[0].feature };
            const found = map.queryRenderedFeatures(around(point, 6), { layers: ['stores', 'area-dots', 'areas'] });
            const ids = [...new Set(found.map(f => f.properties.id))];
            return ids.length ? { ids } : null;
        },
        /** Everyone in a group, and the zoom at which it falls apart. */
        async open(group) {
            const source = map.getSource('places'), { cluster_id: id, point_count: count } = group.properties;
            const [zoom, members] = await Promise.all([source.getClusterExpansionZoom(id), source.getClusterLeaves(id, count, 0)]);
            return { zoom, ids: members.map(f => f.properties.id) };
        },
        recolour() {
            const c = colours();
            for (const [layer, property, value] of [
                ['areas', 'fill-color', c.area], ['areas-edge', 'line-color', c.area], ['area-dots', 'circle-color', tint('#9fd0ff', c.area)], ['area-dots', 'circle-stroke-color', tint('#d6ebff', c.area)],
                ['stores', 'text-color', c.text], ['stores', 'text-halo-color', c.halo], ['area-names', 'text-color', c.text], ['area-names', 'text-halo-color', c.halo],
            ]) map.setPaintProperty(layer, property, value);
        },
    };
}

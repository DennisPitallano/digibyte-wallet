// The places on the merchant map (specs/048 contracts/ui.md, "Pins"): groups with a count, filled drops for DigiPay stores, outlined
// diamonds for community places, and soft circles for approximate ones, which never get a point.
import { areaCircle, colours } from './base-map.js';
import { fadeAtEdge } from './discover.js';
import { toPoints } from './view.js';

const BLUE = '#0052a3';
/** Up to here places are grouped; one step further everything stands alone. */
export const LAST_GROUPED_ZOOM = 13;
/** From here an area is drawn at its real size. */
const AREAS_FROM = 10;
const DROP = 'M16 1C8 1 2 7 2 15c0 10 14 24 14 24s14-14 14-24C30 7 24 1 16 1z';

const none = { type: 'FeatureCollection', features: [] };

/** The pin of a DigiPay store: a filled drop with the DigiPay mark. */
async function pinImage() {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [64, 80];
    const c = canvas.getContext('2d');
    c.scale(2, 2);
    const drop = new Path2D(DROP);
    c.fillStyle = BLUE;
    c.strokeStyle = '#ffffff';
    c.lineWidth = 2;
    c.fill(drop);
    c.stroke(drop);
    c.fillStyle = '#ffffff';
    c.beginPath();
    c.arc(16, 15, 9.5, 0, 7);
    c.fill();
    try {
        const mark = new Image(64, 64);
        mark.src = '/digipay-logo.svg';
        await mark.decode();
        c.beginPath();
        c.roundRect(9.5, 8.5, 13, 13, 3);
        c.clip();
        c.drawImage(mark, 9.5, 8.5, 13, 13);
    } catch { /* a pin without the mark will do */ }
    return c.getImageData(0, 0, canvas.width, canvas.height);
}

/** A community place: an outlined diamond, so another shape and not just another colour (FR-032). Its lowest point is the place. */
function diamondImage() {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [64, 64];
    const c = canvas.getContext('2d');
    c.scale(2, 2);
    c.lineJoin = 'round';
    const diamond = new Path2D('M16 4 28 16 16 28 4 16z');
    for (const [colour, width] of [['#ffffff', 8], [BLUE, 4]]) {
        c.strokeStyle = colour;
        c.lineWidth = width;
        c.stroke(diamond);
    }
    c.fillStyle = '#ffffff';
    c.fill(diamond);
    c.fillStyle = BLUE;
    c.beginPath();
    c.arc(16, 16, 3, 0, 7);
    c.fill();
    return c.getImageData(0, 0, canvas.width, canvas.height);
}

export async function addPins(map) {
    map.addImage('pin', await pinImage(), { pixelRatio: 2 });
    map.addImage('diamond', diamondImage(), { pixelRatio: 2 });
    map.addSource('places', { type: 'geojson', data: none, cluster: true, clusterRadius: 44, clusterMaxZoom: LAST_GROUPED_ZOOM });
    for (const id of ['areas', 'chosen', 'me']) map.addSource(id, { type: 'geojson', data: none });

    const area = { 'fill-color': colours().area, 'fill-opacity': 0.25 };
    const single = ['!', ['has', 'point_count']];
    const pin = { 'icon-image': ['match', ['get', 'kind'], 'place', 'diamond', 'pin'], 'icon-anchor': 'bottom', 'icon-allow-overlap': true };
    const name = {
        'text-field': ['step', ['zoom'], '', 11, ['get', 'name']], 'text-size': 13, 'text-anchor': 'top', 'text-offset': [0, 0.3], 'text-optional': true, 'text-max-width': 12,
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
    map.addLayer({ id: 'chosen', type: 'symbol', source: 'chosen', layout: { ...pin, 'icon-size': 1.4 } });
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
                ['areas', 'fill-color', c.area], ['areas-edge', 'line-color', c.area], ['area-dots', 'circle-color', c.area], ['area-dots', 'circle-stroke-color', c.area],
                ['stores', 'text-color', c.text], ['stores', 'text-halo-color', c.halo], ['area-names', 'text-color', c.text], ['area-names', 'text-halo-color', c.halo],
            ]) map.setPaintProperty(layer, property, value);
        },
    };
}

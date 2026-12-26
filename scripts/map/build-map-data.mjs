// Builds the merchant map's background: node scripts/map/build-map-data.mjs [folder with downloads]
//   borders-small.json, borders.json   land areas and country borders (Natural Earth, public domain)
//   towns.json                         town labels (GeoNames, CC BY 4.0)
// The format is read by src/DigiByte.Pay.Web/wwwroot/js/map/map-data.js.
import { writeFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { places, source } from './sources.mjs';

const out = new URL('../../src/DigiByte.Pay.Web/wwwroot/data/map/', import.meta.url);
const SCALE = 250; // steps per degree: about 450 m, finer than the source data
const MAX_TOTAL = 1024 * 1024;

function arcsOf(topology) {
    const { scale, translate } = topology.transform;
    return topology.arcs.map(arc => {
        let x = 0, y = 0;
        return arc.map(([dx, dy]) => [(x += dx) * scale[0] + translate[0], (y += dy) * scale[1] + translate[1]]);
    });
}

const arcPoints = (arcs, i) => (i < 0 ? [...arcs[~i]].reverse() : arcs[i]);
const ringPoints = (arcs, ring) => ring.flatMap((i, n) => arcPoints(arcs, i).slice(n ? 1 : 0));
const polygonsOf = g => (g.type === 'Polygon' ? [g.arcs] : g.type === 'MultiPolygon' ? g.arcs : (g.geometries ?? []).flatMap(polygonsOf));

/** Longitudes that keep counting past 180 instead of jumping to the other side. */
function unwrap(points) {
    let add = 0;
    return points.map(([x, y], i) => {
        if (i) {
            const d = x - points[i - 1][0];
            if (d > 180) add -= 360; else if (d < -180) add += 360;
        }
        return [x + add, y];
    });
}

function clip(points, edge, keepBelow) {
    const inside = p => (keepBelow ? p[0] <= edge : p[0] >= edge);
    const result = [];
    points.forEach((p, i) => {
        const q = points[(i + 1) % points.length];
        if (inside(p)) result.push(p);
        if (inside(p) !== inside(q)) result.push([edge, p[1] + (q[1] - p[1]) * (edge - p[0]) / (q[0] - p[0])]);
    });
    return result;
}

const windows = points => {
    const xs = points.map(p => p[0]);
    const first = Math.floor((Math.min(...xs) + 180 - 1e-9) / 360), last = Math.ceil((Math.max(...xs) + 180 + 1e-9) / 360) - 1;
    return Array.from({ length: Math.max(1, last - first + 1) }, (_, i) => (first + i) * 360);
};

const area = ring => Math.abs(ring.reduce((sum, [x, y], i) => {
    const [nx, ny] = ring[(i + 1) % ring.length];
    return sum + x * ny - nx * y;
}, 0)) / 2;

/** A ring as one or more rings that stay between 180 west and 180 east. */
function splitRing(ring) {
    let points = unwrap(ring);
    const turn = points.at(-1)[0] - points[0][0];
    if (Math.abs(turn) > 180) points = [...points, [points.at(-1)[0], -90], [points[0][0], -90]]; // around the South Pole
    else points = points.slice(0, -1);
    return windows(points).map(shift => clip(clip(points, shift - 180, false), shift + 180, true).map(([x, y]) => [x - shift, y]))
        .filter(r => r.length > 2 && area(r) > 1e-3); // the source has empty slivers at the South Pole
}

const inRing = ([x, y], ring) => ring.reduce((inside, a, i) => {
    const b = ring[(i + 1) % ring.length];
    return (a[1] > y) !== (b[1] > y) && x < a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) ? !inside : inside;
}, false);

/** A line as one or more lines that don't cross the date line. */
function splitLine(line) {
    const points = unwrap(line), result = [];
    for (const shift of windows(points)) {
        let part = [];
        const flush = () => { if (part.length > 1) result.push(part); part = []; };
        points.forEach((p, i) => {
            const inside = p[0] >= shift - 180 && p[0] <= shift + 180;
            const prev = points[i - 1];
            if (prev && inside !== (prev[0] >= shift - 180 && prev[0] <= shift + 180)) {
                const edge = Math.max(p[0], prev[0]) > shift + 180 ? shift + 180 : shift - 180;
                const cut = [edge - shift, prev[1] + (p[1] - prev[1]) * (edge - prev[0]) / (p[0] - prev[0])];
                part.push(cut);
                if (!inside) flush();
            }
            if (inside) part.push([p[0] - shift, p[1]]);
        });
        flush();
    }
    return result;
}

/** Whole steps, each as the difference from the point before; repeated points are dropped. */
function encode(points) {
    let px = 0, py = 0;
    const flat = [];
    points.forEach(([lon, lat], i) => {
        const x = Math.round(lon * SCALE), y = Math.round(lat * SCALE);
        if (i && x === px && y === py) return;
        flat.push(x - px, y - py);
        [px, py] = [x, y];
    });
    return flat;
}

function borders(topology) {
    const arcs = arcsOf(topology);
    const land = polygonsOf(topology.objects.land).flatMap(polygon => {
        const [outer, ...holes] = polygon.map(ring => ringPoints(arcs, ring));
        const parts = splitRing(outer);
        // A lake belongs to the part of the land it lies in.
        const lakes = holes.flatMap(splitRing);
        // Counting all its points, because one of them may lie exactly on the coast.
        const owner = lake => parts.findIndex(part => lake.filter(p => inRing(p, part)).length > lake.length / 2);
        for (const l of lakes) if (owner(l) < 0) throw new Error(`a lake outside its land, near ${l[0]}`);
        return parts.map((part, i) => [part, ...lakes.filter(l => owner(l) === i)].map(encode).filter(r => r.length >= 6));
    }).filter(p => p.length);
    const uses = new Map();
    for (const country of topology.objects.countries.geometries)
        for (const i of new Set(polygonsOf(country).flat(2).map(a => (a < 0 ? ~a : a)))) uses.set(i, (uses.get(i) ?? 0) + 1);
    const lines = [...uses].filter(([, n]) => n > 1).flatMap(([i]) => splitLine(arcs[i])).map(encode).filter(l => l.length >= 4);
    return { scale: SCALE, land, borders: lines };
}

function towns(list) {
    // 1 = shown first. Capitals count as at least a large town.
    const size = p => (p.population >= 5e6 ? 1 : p.population >= 1e6 || p.feature === 'PPLC' ? 2 : p.population >= 3e5 ? 3 : p.population >= 1e5 ? 4 : p.population >= 4e4 ? 5 : 6);
    const sorted = list.filter(p => p.feature !== 'PPLX').map(p => ({ ...p, size: size(p) })).sort((a, b) => a.size - b.size);
    return {
        scale: SCALE * 2,
        names: sorted.map(p => p.name),
        lon: sorted.map(p => Math.round(p.lon * SCALE * 2)),
        lat: sorted.map(p => Math.round(p.lat * SCALE * 2)),
        size: sorted.map(p => p.size).join(''),
    };
}

const files = {
    'borders-small.json': borders(JSON.parse(await source('countries-110m.json'))),
    'borders.json': borders(JSON.parse(await source('countries-50m.json'))),
    'towns.json': towns(await places('cities15000.zip')),
};
let total = 0;
for (const [name, data] of Object.entries(files)) {
    const text = JSON.stringify(data);
    const packed = gzipSync(text, { level: 9 }).length;
    total += packed;
    console.log(`${name}: ${(text.length / 1024).toFixed(0)} KB, ${(packed / 1024).toFixed(0)} KB compressed`);
    files[name] = text;
}
if (total > MAX_TOTAL) throw new Error(`the map data is ${(total / 1024).toFixed(0)} KB compressed, over the limit of 1 MB`);
for (const [name, text] of Object.entries(files)) writeFileSync(new URL(name, out), text);
console.log(`total: ${(total / 1024).toFixed(0)} KB compressed`);

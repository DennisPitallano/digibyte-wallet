// Builds the merchant map's background: node scripts/map/build-map-data.mjs [folder with downloads]
//   borders-small.json, borders.json   land areas and country borders (Natural Earth, public domain)
//   towns.json                         town labels (GeoNames, CC BY 4.0)
// The format is read by src/DigiByte.Pay.Web/wwwroot/js/map/map-data.js.
import { writeFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { arcsOf, encode, inRing, polygonsOf, ringPoints, SCALE, splitLine, splitRing } from './shapes.mjs';
import { places, source } from './sources.mjs';

const out = new URL('../../src/DigiByte.Pay.Web/wwwroot/data/map/', import.meta.url);
const MAX_TOTAL = 1024 * 1024;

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
        return parts.map((part, i) => [part, ...lakes.filter(l => owner(l) === i)].map(r => encode(r)).filter(r => r.length >= 6));
    }).filter(p => p.length);
    const uses = new Map();
    for (const country of topology.objects.countries.geometries)
        for (const i of new Set(polygonsOf(country).flat(2).map(a => (a < 0 ? ~a : a)))) uses.set(i, (uses.get(i) ?? 0) + 1);
    const lines = [...uses].filter(([, n]) => n > 1).flatMap(([i]) => splitLine(arcs[i])).map(r => encode(r)).filter(l => l.length >= 4);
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

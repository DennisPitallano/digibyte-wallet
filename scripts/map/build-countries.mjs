// Builds the countries of the merchant map's flat view: node scripts/map/build-countries.mjs [folder with downloads]
//   countries.json   the land of each country with its two-letter code (Natural Earth, public domain; codes from GeoNames, CC BY 4.0)
// The format is read by src/DigiByte.Pay.Web/wwwroot/js/map/map-data.js.
import { writeFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { arcsOf, encode, inRing, polygonsOf, ringPoints, splitRing } from './shapes.mjs';
import { source } from './sources.mjs';

const out = new URL('../../src/DigiByte.Pay.Web/wwwroot/data/map/countries.json', import.meta.url);
const COARSE = 100; // steps per degree: about 1 km, enough for a view of whole countries
const MAX = 300 * 1024;
/** Areas the source draws apart and without a number. */
const NAMED = { Kosovo: 'XK', 'N. Cyprus': 'CY', Somaliland: 'SO' };

const codes = new Map((await source('countryInfo.txt')).toString('utf8').split('\n').filter(l => l && !l.startsWith('#')).map(l => l.split('\t')).map(c => [+c[2], c[0]]));
const topology = JSON.parse(await source('countries-50m.json')), arcs = arcsOf(topology), countries = {};
for (const country of topology.objects.countries.geometries) {
    const cc = NAMED[country.properties.name] ?? codes.get(+country.id);
    if (!cc) { console.log(`no code for ${country.properties.name}: left out`); continue; }
    for (const polygon of polygonsOf(country)) {
        const [outer, ...holes] = polygon.map(ring => ringPoints(arcs, ring)), cut = holes.flatMap(splitRing);
        for (const part of splitRing(outer)) {
            const rings = [part, ...cut.filter(h => h.filter(p => inRing(p, part)).length > h.length / 2)].map(r => encode(r, COARSE)).filter(r => r.length >= 6);
            if (rings.length) (countries[cc] ??= []).push(rings);
        }
    }
}
const text = JSON.stringify({ scale: COARSE, countries }), packed = gzipSync(text, { level: 9 }).length;
console.log(`${Object.keys(countries).length} countries, ${(text.length / 1024).toFixed(0)} KB, ${(packed / 1024).toFixed(0)} KB compressed`);
if (packed > MAX) throw new Error('too large');
writeFileSync(out, text);

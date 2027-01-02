// node --test for the merchant map's background files and wwwroot/js/map/map-data.js (specs/048-merchant-map).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { readBorders, readCountries, readTowns } from '../../wwwroot/js/map/map-data.js';

const text = name => readFileSync(new URL(`../../wwwroot/data/map/${name}`, import.meta.url), 'utf8');
const inRing = ([x, y], ring) => ring.reduce((inside, a, i) => {
    const b = ring[(i + 1) % ring.length];
    return (a[1] > y) !== (b[1] > y) && x < a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) ? !inside : inside;
}, false);
const onLand = (land, point) => land.geometry.coordinates.some(([outer, ...holes]) => inRing(point, outer) && !holes.some(h => inRing(point, h)));

for (const name of ['borders-small.json', 'borders.json']) {
    const { land, lines } = readBorders(JSON.parse(text(name)));

    test(`${name}: every point is on the globe and nothing crosses the date line`, () => {
        for (const line of [...land.geometry.coordinates.flat(), ...lines.geometry.coordinates]) {
            line.forEach(([x, y], i) => {
                assert.ok(Math.abs(x) <= 180 && Math.abs(y) <= 90, `${x},${y}`);
                // Only the closing edge along the South Pole may be long.
                if (i && !(y === -90 && line[i - 1][1] === -90)) assert.ok(Math.abs(x - line[i - 1][0]) < 90, `${line[i - 1]} to ${x},${y}`);
            });
        }
    });

    test(`${name}: no line is drawn along the date line or the pole`, () => {
        for (const line of lines.geometry.coordinates)
            line.forEach((p, i) => {
                const q = line[i - 1];
                if (q) assert.ok(!(Math.abs(p[0]) === 180 && p[0] === q[0]) && !(p[1] === -90 && q[1] === -90), `${q} to ${p}`);
            });
    });

    test(`${name}: land and sea are where they should be`, () => {
        const places = { Berlin: [13.4, 52.5], Kansas: [-98, 38.5], Alice: [133.9, -23.7], Chukotka: [-175, 66.5], Yakutsk: [129.7, 62], 'South Pole': [0, -89], Antarctica: [178, -85] };
        for (const [place, point] of Object.entries(places)) assert.ok(onLand(land, point), place);
        for (const point of [[-30, 40], [-150, 0], [80, -30], [179, 0], [-179, 45]]) assert.ok(!onLand(land, point), `${point}`);
    });
}

test('countries: each place is in its own country', () => {
    const { features } = readCountries(JSON.parse(text('countries.json')));
    assert.ok(features.length > 200);
    const at = point => features.filter(land => onLand(land, point)).map(f => f.properties.cc);
    for (const [cc, point] of Object.entries({ DE: [13.4, 52.5], FR: [2.35, 48.85], NO: [10.75, 59.95], US: [-98, 38.5], PH: [121, 15.5], RU: [-175, 66.5], ZA: [26, -29], LS: [28.3, -29.6], XK: [21, 42.6] }))
        assert.deepEqual(at(point), [cc], cc);
    for (const land of features) for (const line of land.geometry.coordinates.flat())
        line.forEach(([x], i) => assert.ok(Math.abs(x) <= 180 && (!i || Math.abs(x - line[i - 1][0]) < 90 || land.properties.cc === 'AQ'), land.properties.cc));
    // Loaded apart, by those who open the flat view.
    assert.ok(gzipSync(text('countries.json'), { level: 9 }).length < 200 * 1024);
});

test('towns: large ones first, on the globe, with their own names', () => {
    const { features } = readTowns(JSON.parse(text('towns.json')));
    assert.ok(features.length > 25_000);
    for (const name of ['Tokyo', 'São Paulo', 'Reykjavík', 'Manila']) assert.ok(features.some(f => f.properties.name === name), name);
    features.forEach((f, i) => {
        assert.ok(f.properties.name && f.properties.size >= 1 && f.properties.size <= 6);
        if (i) assert.ok(f.properties.size >= features[i - 1].properties.size);
        assert.ok(Math.abs(f.geometry.coordinates[0]) <= 180 && Math.abs(f.geometry.coordinates[1]) <= 90);
    });
});

test('the map files stay under 1 MB compressed', () => {
    const total = ['borders-small.json', 'borders.json', 'towns.json'].reduce((sum, n) => sum + gzipSync(text(n), { level: 9 }).length, 0);
    assert.ok(total < 1024 * 1024, `${total}`);
});

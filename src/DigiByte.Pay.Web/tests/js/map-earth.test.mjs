// node --test for js/map/earth.js and callouts.js (specs/048 US6): the sums behind the globe. How it looks is in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { radiusOnScreen, sunFor, zoomFor } from '../../wwwroot/js/map/earth.js';
import { cardBox, countries, facing, overlap, single } from '../../wwwroot/js/map/callouts.js';

test('the opening zoom gives the globe the size that was asked for', () => {
    for (const [pixels, lat, height] of [[270, 25, 730], [144, 25, 780], [400, -60, 1100]])
        assert.ok(Math.abs(radiusOnScreen(lat, zoomFor(pixels, lat, height), height) - pixels) < 0.01);
});

test('the light comes from the upper left, wherever the globe has turned to', () => {
    const rad = Math.PI / 180, at = (lat, lon) => [Math.sin(lon * rad) * Math.cos(lat * rad), Math.sin(lat * rad), Math.cos(lon * rad) * Math.cos(lat * rad)];
    const light = (sun, p) => sun.reduce((sum, s, i) => sum + s * p[i], 0);
    for (const lon of [-170, 0, 10, 130]) {
        const sun = sunFor(0, lon);
        assert.ok(Math.abs(Math.hypot(...sun) - 1) < 1e-9);
        assert.ok(light(sun, at(0, lon - 60)) > light(sun, at(0, lon)));
        assert.ok(light(sun, at(0, lon)) > 0);
        assert.ok(light(sun, at(0, lon + 70)) < 0);
        assert.ok(light(sun, at(50, lon)) > light(sun, at(-50, lon)));
    }
});

test('countries come with the most places first, at one of their places', () => {
    const place = (id, cc, lat, lon) => ({ id, cc, lat, lon });
    const found = countries([place('a', 'PH', 14, 121), place('b', 'DE', 48, 11), place('c', 'DE', 52, 13), place('d', 'DE', 50, 12), place('e', null, 0, 0)]);
    assert.deepEqual(found.map(c => [c.cc, c.count]), [['DE', 3], ['PH', 1]]);
    assert.deepEqual([found[0].lat, found[0].lon], [50, 12]);
    // Across the date line the middle isn't on the other side of the world.
    const fiji = countries([place('a', 'FJ', -17, 179), place('b', 'FJ', -17, -179), place('c', 'FJ', -17, 179.5)])[0];
    assert.ok(Math.abs(fiji.lon) > 178);
    assert.deepEqual(countries([]), []);
});

test('the globe opens facing a country with places when none could be seen', () => {
    const usual = { lat: 25, lon: 10 }, at = (cc, lat, lon) => ({ cc, lat, lon });
    const manila = at('PH', 14.6, 121), fiji = at('FJ', -18, -179), svalbard = at('SJ', 78, 15);
    assert.deepEqual(facing(countries([manila]), usual), { lat: 14.6, lon: 96 });
    // One that can be seen is enough.
    for (const seen of [at('DE', 52, 13), at('ZA', -26, 28), svalbard]) assert.equal(facing(countries([manila, manila, seen]), usual), usual);
    assert.equal(facing([], usual), usual);
    // The one with the most places, over the date line, and never from above a pole.
    assert.deepEqual(facing(countries([manila, fiji, fiji]), usual), { lat: -18, lon: 156 });
    assert.deepEqual(facing(countries([at('NZ', -45, 170)]), usual), { lat: -35, lon: 145 });
});

test('a phone shows one country, and keeps it while it is well in view', () => {
    const at = (lat, lon) => countries([{ cc: 'XX', lat, lon }])[0].vector;
    const all = countries([['DE', 52, 13, 5], ['NG', 7, 3, 2], ['PE', -12, -77, 9]].flatMap(([cc, lat, lon, n]) => Array.from({ length: n }, () => ({ cc, lat, lon }))));
    assert.equal(single(all, at(25, 10)).cc, 'DE');
    assert.equal(single(all, at(25, 10), 'NG').cc, 'NG');
    assert.equal(single(all, at(-10, -75), 'DE').cc, 'PE');
    assert.equal(single(all, at(0, 180), 'PE'), null);
    assert.equal(single([], at(0, 0)), null);
});

test('a card stands on the outer side of its country and stays on the stage', () => {
    const size = { width: 140, height: 56 }, stage = { width: 900, height: 730, top: 64, right: 16, bottom: 40, left: 16 }, middle = { x: 450, y: 365 };
    const right = cardBox({ x: 600, y: 365 }, middle, 270, size, stage), left = cardBox({ x: 300, y: 365 }, middle, 270, size, stage);
    assert.ok(right.x > 600 && left.x + left.width < 300);
    for (const point of [{ x: 450, y: 110 }, { x: 451, y: 620 }, { x: 690, y: 300 }, { x: 210, y: 420 }]) {
        const box = cardBox(point, middle, 400, size, stage);
        assert.ok(box.x >= 16 && box.x + box.width <= 884 && box.y >= 64 && box.y + box.height <= 690);
    }
    assert.ok(overlap(right, { ...right, x: right.x + 145 }));
    assert.ok(!overlap(right, left));
});

// node --test for the parts of card.js, pin-picker.js and base-map.js that need no browser (specs/048).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { countryName, safeLink } from '../../wwwroot/js/map/card.js';
import { areaCircle } from '../../wwwroot/js/map/base-map.js';
import { step, wrap } from '../../wwwroot/js/map/pin-picker.js';

test('only ordinary secure links can be clicked', () => {
    assert.equal(safeLink('https://example.org/a').hostname, 'example.org');
    for (const bad of ['http://example.org', 'javascript:alert(1)', 'data:text/html,x', 'https://bank.example@evil.example', 'example.org', ''])
        assert.equal(safeLink(bad), null, bad);
});

test('countries have names, and an unknown code is no error', () => {
    assert.equal(countryName('DE'), 'Germany');
    assert.equal(countryName('nonsense'), 'nonsense');
    assert.equal(countryName(undefined), '');
});

test('the pin stays on the globe when the map was turned past the date line', () => {
    assert.equal(wrap(190), -170);
    assert.equal(wrap(-190), 170);
    assert.ok(Math.abs(wrap(13.4) - 13.4) < 1e-9);
    assert.equal(wrap(-540), -180);
});

test('arrow keys move the pin, other keys do nothing', () => {
    assert.deepEqual(step('ArrowLeft', false), [-4, 0]);
    assert.deepEqual(step('ArrowDown', true), [0, 40]);
    assert.equal(step('a', false), null);
});

test('the area circle is closed and as wide as asked at any latitude', () => {
    for (const lat of [0, 52, -70]) {
        const ring = areaCircle(lat, 10).geometry.coordinates[0];
        assert.deepEqual(ring[0], ring.at(-1));
        const width = (ring[0][0] - ring[24][0]) * 111_320 * Math.cos(lat * Math.PI / 180);
        assert.ok(Math.abs(width - 1600) < 5, `${lat}: ${width}`);
    }
});

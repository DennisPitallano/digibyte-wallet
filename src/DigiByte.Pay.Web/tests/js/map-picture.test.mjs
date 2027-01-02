// Where a merchant's picture goes in the one DigiPay keeps (specs/048 contracts/ui.md).
import test from 'node:test';
import assert from 'node:assert/strict';
import { KINDS, placeIn } from '../../wwwroot/js/map/picture-maker.js';

const near = (actual, expected) => { for (const [key, value] of Object.entries(expected)) assert.ok(Math.abs(actual[key] - value) < 0.01, `${key}: ${actual[key]}, not ${value}`); };

test('a logo is shown whole, in the middle, with room around it', () => {
    near(placeIn({ width: 1000, height: 500 }, KINDS.logo, true), { width: 235.52, height: 117.76, x: 10.24, y: 69.12 });
    near(placeIn({ width: 10, height: 40 }, KINDS.logo, true), { height: 235.52, y: 10.24 });
});

test('a photo fills everything, whatever its shape', () => {
    for (const [width, height] of [[4000, 3000], [3000, 4000], [800, 450], [5000, 300]]) {
        const at = placeIn({ width, height }, KINDS.photo, false);
        assert.ok(at.x <= 0.01 && at.y <= 0.01 && at.x + at.width >= 799.99 && at.y + at.height >= 449.99);
        assert.ok(Math.abs(at.width / at.height - width / height) < 0.001, 'not stretched');
        near(at, { x: (800 - at.width) / 2, y: (450 - at.height) / 2 });
    }
});

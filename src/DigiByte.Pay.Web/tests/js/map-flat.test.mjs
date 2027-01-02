// node --test for js/map/flat.js (specs/048 US6): the colours of the flat view. How it looks is in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { legend, shading, SHADES, stepOf } from '../../wwwroot/js/map/flat.js';
import { flatBox } from '../../wwwroot/js/map/callouts.js';

test('every number of places has the colour the legend says', () => {
    assert.deepEqual(legend(), ['None', '1–4', '5–19', '20–99', '100+']);
    assert.deepEqual([0, 1, 4, 5, 19, 20, 99, 100, 12345].map(stepOf), [0, 1, 1, 2, 2, 3, 3, 4, 4]);
    const { light } = SHADES;
    assert.deepEqual(shading(new Map([['DE', 7], ['PH', 1], ['FR', 0]]), light), ['match', ['get', 'cc'], 'DE', light.steps[1], 'PH', light.steps[0], light.none]);
    // The map library refuses a choice without choices.
    assert.equal(shading(new Map(), light), light.none);
});

test('the legend in the style sheet has the same colours', () => {
    const css = readFileSync(new URL('../../wwwroot/css/digipay-map.css', import.meta.url), 'utf8');
    for (const [theme, start] of [['light', '^|} '], ['dark', '\\.dark ']])
        [SHADES[theme].none, ...SHADES[theme].steps].forEach((colour, i) =>
            assert.match(css, new RegExp(`(?:${start})\\.map-legend \\[data-step="${i}"\\] \\{ --step: ${colour}; \\}`, 'm'), `${theme} ${i}`));
});

test('a card stands above its country, below when there is no room, or nowhere', () => {
    const size = { width: 140, height: 56 }, stage = { width: 900, height: 730, top: 64, right: 16, bottom: 64, left: 16 };
    assert.ok(flatBox({ x: 450, y: 400 }, size, stage).y + 56 < 400);
    assert.ok(flatBox({ x: 450, y: 120 }, size, stage).y > 120);
    assert.equal(flatBox({ x: 50, y: 400 }, size, stage), null);
    assert.equal(flatBox({ x: 450, y: 900 }, size, stage), null);
});

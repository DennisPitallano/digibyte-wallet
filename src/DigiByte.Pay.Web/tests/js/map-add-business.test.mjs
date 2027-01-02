// node --test for the preview of js/map/add-business.js (specs/048 FR-044). The page itself is tested in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { previewOf } from '../../wwwroot/js/map/add-business.js';

const BERLIN = { name: 'Berlin', cc: 'DE', lat: 52.5, lon: 13.4 };
const form = { name: '', category: '', address: '', town: null, dgb: false, dd: false, website: null, proofUrl: 'https://example.org/secret' };

test('an empty form already gives a card', () => {
    const card = previewOf(form);
    assert.deepEqual([card.name, card.address, card.cc, card.kind], ['Your business', '', undefined, 'place']);
});

test('the town is added to the address as DigiPay does it, and only once', () => {
    assert.equal(previewOf({ ...form, address: 'Street 5', town: BERLIN }).address, 'Street 5, Berlin');
    assert.equal(previewOf({ ...form, address: 'Street 5, BERLIN', town: BERLIN }).address, 'Street 5, BERLIN');
    assert.equal(previewOf({ ...form, town: BERLIN }).address, 'Berlin');
});

test('the link that shows it is not on the card, and the pictures are', () => {
    const card = previewOf(form, { logo: 'data:image/jpeg;base64,AA', photo: undefined });
    assert.ok(!JSON.stringify(card).includes('secret'));
    assert.deepEqual([card.logo, card.photo], ['data:image/jpeg;base64,AA', undefined]);
});

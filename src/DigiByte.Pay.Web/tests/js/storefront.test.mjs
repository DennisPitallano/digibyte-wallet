// node --test for wwwroot/storefront.js (specs/045, T034 and T037).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import vm from 'node:vm';

const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, '..', '..', 'wwwroot', 'storefront.js'), 'utf8');

function load(localStorage) {
    const window = { localStorage };
    vm.runInNewContext(source, { window, document: { visibilityState: 'visible' } });
    return window.digipayStorefront;
}

function memory(initial = {}) {
    const store = { ...initial };
    return { store, getItem: k => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = String(v); } };
}

test('a design is kept per store', () => {
    const storage = memory();
    const page = load(storage);
    assert.equal(page.save('sto_a', '{"format":"card"}'), true);
    assert.equal(page.read('sto_a'), '{"format":"card"}');
    assert.equal(page.read('sto_b'), '');
    assert.ok('digipay.storefront.sto_a' in storage.store);
});

test('blocked or full storage does not break the page', () => {
    const page = load({ getItem() { throw new Error('blocked'); }, setItem() { throw new Error('full'); } });
    assert.equal(page.read('sto_a'), '');
    assert.equal(page.save('sto_a', '{}'), false);
});

test('only PNG, JPEG and WebP up to 5 MB can be a logo', () => {
    const page = load(memory());
    for (const type of ['image/png', 'image/jpeg', 'image/webp'])
        assert.equal(page.logoProblem({ type, size: 5 * 1024 * 1024 }), null);
    assert.match(page.logoProblem({ type: 'image/svg+xml', size: 10 }), /PNG, JPEG or WebP/);
    assert.match(page.logoProblem({ type: 'text/html', size: 10 }), /PNG, JPEG or WebP/);
    assert.match(page.logoProblem({ type: 'image/png', size: 5 * 1024 * 1024 + 1 }), /over 5 MB/);
    assert.ok(page.logoProblem(undefined));
});

test('the PNG is the sheet at 300 dpi', () => {
    const { width, height } = load(memory()).pixelSize(190, 259);
    assert.equal(width, 2244);
    assert.equal(height, 3059);
});

test('the PNG is named after the store and format', () => {
    const page = load(memory());
    assert.equal(page.fileName('Corner Café & Bar!', 'card'), 'storefront-corner-cafe-bar-card.png');
    assert.equal(page.fileName('  ', 'poster'), 'storefront-store-poster.png');
    assert.equal(page.fileName('../../etc', 'tent'), 'storefront-etc-tent.png');
});

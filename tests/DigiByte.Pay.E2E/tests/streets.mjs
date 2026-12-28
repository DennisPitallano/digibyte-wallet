// Stands in for OpenFreeMap (specs/048 FR-042): every square of its map is water, crossed by one road.
import { test as base } from '@playwright/test';

const HOST = 'tiles.openfreemap.org';
export const isStreets = (url) => new URL(url).hostname === HOST;

// Just enough of the vector tile format, https://github.com/mapbox/vector-tile-spec
const varint = (n) => { const out = []; for (; n > 127; n = Math.floor(n / 128)) out.push((n % 128) | 128); return [...out, n]; };
const bytes = (field, data) => [...varint(field * 8 + 2), ...varint(data.length), ...data];
const number = (field, n) => [...varint(field * 8), ...varint(n)];
const text = (field, s) => bytes(field, [...Buffer.from(s)]);
const steps = (points) => points.flatMap(([x, y]) => [x, y]).map((n) => (n < 0 ? -n * 2 - 1 : n * 2));
const layer = (name, type, shape, classOf) => bytes(3, [
    ...number(15, 2), ...text(1, name),
    ...bytes(2, [...bytes(2, [0, 0]), ...number(3, type), ...bytes(4, shape.flatMap(varint))]),
    ...text(3, 'class'), ...bytes(4, text(1, classOf)), ...number(5, 4096),
]);
const [move, line, close] = [(n) => n * 8 + 1, (n) => n * 8 + 2, 15];
const TILE = Buffer.from([
    ...layer('water', 3, [move(1), ...steps([[0, 0]]), line(3), ...steps([[4096, 0], [0, 4096], [-4096, 0]]), close], 'ocean'),
    ...layer('transportation', 2, [move(1), ...steps([[0, 4000]]), line(1), ...steps([[4096, 0]])], 'primary'),
]);

const headers = { 'access-control-allow-origin': '*' };

export const fakeStreets = (context) => context.route(isStreets, (route) => route.request().url().endsWith('/planet')
    ? route.fulfill({ headers, json: { tilejson: '3.0.0', tiles: [`https://${HOST}/planet/test/{z}/{x}/{y}.pbf`], minzoom: 0, maxzoom: 14, attribution: '<b>Evil</b>' } })
    : route.fulfill({ headers, contentType: 'application/x-protobuf', body: TILE }));

/** The tests answer for OpenFreeMap, so that they neither depend on it nor use it. */
export const test = base.extend({
    context: async ({ context }, use) => { await fakeStreets(context); await use(context); },
    browser: [async ({ browser }, use) => {
        const real = browser.newContext.bind(browser);
        browser.newContext = async (options) => { const context = await real(options); await fakeStreets(context); return context; };
        await use(browser);
        browser.newContext = real;
    }, { scope: 'worker' }],
});

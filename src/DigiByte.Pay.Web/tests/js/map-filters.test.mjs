// node --test for the merchant map's filters and links (specs/048 US3).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { FILTERS, idOf, isView, matching, offered, readAt, readLink, writeLink } from '../../wwwroot/js/map/filters.js';

const place = (name, more) => ({ name, kind: 'store', cat: 'food', dgb: true, dd: false, paid: false, hours: null, tz: null, ...more });
const day = (span, more) => ({ hours: { mon: [].concat(span) }, tz: 'Europe/Berlin', ...more });
const cafe = place('Cafe', { dd: true, ...day(['09:00-12:00', '13:00-18:00']) });
const bar = place('Bar', { paid: true, ...day('20:00-03:00') });
const books = place('Books', { cat: 'shopping', dgb: false, dd: true });
const tokyo = place('Tokyo', { cat: 'services', ...day('09:00-12:00', { tz: 'Asia/Tokyo' }) });
const club = place('Club', { cat: 'unheard-of', kind: 'community' });
const all = [cafe, bar, books, tokyo, club];
// A Monday in winter: Berlin is one hour ahead of UTC, Tokyo nine.
const at = time => new Date(`2026-12-28T${time}:00Z`);
const found = (on, now = at('11:30')) => matching(all, new Set(on), now).map(p => p.name);

test('each filter alone', () => {
    assert.equal(matching(all, new Set()), all);
    assert.deepEqual(found(['cat=food']), ['Cafe', 'Bar']);
    assert.deepEqual(found(['cat=shopping']), ['Books']);
    assert.deepEqual(found(['cat=other']), ['Club']);
    assert.deepEqual(found(['cur=dgb']), ['Cafe', 'Bar', 'Tokyo', 'Club']);
    assert.deepEqual(found(['cur=dd']), ['Cafe', 'Books']);
    assert.deepEqual(found(['paid=1']), ['Bar']);
    assert.deepEqual(found(['dp=1']), ['Cafe', 'Bar', 'Books', 'Tokyo']);
});

test('together: any of the categories, and all of the rest', () => {
    assert.deepEqual(found(['cat=food', 'cat=shopping']), ['Cafe', 'Bar', 'Books']);
    assert.deepEqual(found(['cat=food', 'cat=shopping', 'cur=dd']), ['Cafe', 'Books']);
    assert.deepEqual(found(['cur=dgb', 'cur=dd']), ['Cafe']);
    assert.deepEqual(found(['cat=food', 'cur=dd', 'open=1', 'dp=1'], at('09:00')), ['Cafe']);
    assert.deepEqual(found(['cat=shopping', 'paid=1']), []);
});

test('"open now" goes by the clock of the place', () => {
    const open = time => found(['open=1'], at(time));
    assert.deepEqual(open('08:30'), ['Cafe']);              // 09:30 in Berlin, 17:30 in Tokyo
    assert.deepEqual(open('11:30'), []);                    // between the two spans
    assert.deepEqual(open('12:30'), ['Cafe']);
    assert.deepEqual(open('19:30'), ['Bar']);
    assert.deepEqual(found(['open=1'], new Date('2026-12-29T01:30:00Z')), ['Bar']);     // Tuesday, 02:30
    assert.deepEqual(found(['open=1'], new Date('2026-12-29T02:30:00Z')), []);
    assert.deepEqual(found(['open=1'], new Date('2026-12-28T00:30:00Z')), ['Tokyo']);   // Monday, 09:30 there
    // Without hours, or in a time zone the browser doesn't know, it isn't known.
    assert.deepEqual(matching([books, { ...cafe, tz: 'Mars/Base' }], new Set(['open=1']), at('08:30')), []);
});

test('10,000 places are filtered well within half a second', () => {
    const zones = Intl.supportedValuesOf('timeZone');
    const many = Array.from({ length: 10_000 }, (_, i) => ({ ...cafe, name: `${i}`, tz: zones[i % zones.length] }));
    // The best of three: other work on the computer only ever adds time. A new minute each time, so nothing worked out before is used again.
    const times = ['08:30', '08:31', '08:32'].map(time => {
        const start = performance.now();
        matching(many, new Set(['open=1', 'cat=food', 'cur=dgb']), at(time));
        return performance.now() - start;
    });
    assert.ok(Math.min(...times) < 250, times.join(', '));
});

test('only filters that make a difference are offered, and what is on stays', () => {
    const labels = (places, on = []) => offered(places, new Set(on)).map(f => f.label);
    assert.deepEqual(labels([]), []);
    assert.deepEqual(labels([place('A'), place('B')]), []);
    assert.deepEqual(labels([place('A'), place('B')], ['cur=dd']), ['Takes DigiDollar']);
    assert.deepEqual(labels([place('A', { dd: true }), place('B', { cat: 'travel' })]), ['Food and drink', 'Travel and stays', 'Takes DigiDollar']);
    assert.deepEqual(labels(all), ['Open now', 'Food and drink', 'Shopping', 'Services', 'Other', 'Takes DGB', 'Takes DigiDollar', 'Recently paid', 'DigiPay stores only']);
});

test('a view is written after "#" and read back the same', () => {
    const view = { q: 'Café & bar #1', on: new Set(['cat=food', 'cat=shopping', 'cur=dgb', 'cur=dd', 'open=1', 'paid=1', 'dp=1']), flat: true, at: { lat: 52.5244, lon: -13.4105, zoom: 11.5 }, id: 'lst_abc' };
    const link = writeLink(view);
    const url = new URL(`https://example.org/map${link}`);
    assert.equal(url.search, '');
    assert.equal(url.pathname, '/map');
    assert.match(link, /&cat=food,shopping&cur=dgb,dd&open=1&paid=1&dp=1&view=flat&at=52\.5244,-13\.4105,11\.5&id=lst_abc$/);
    const read = readLink(url.hash);
    assert.deepEqual({ ...read, on: [...read.on].sort() }, { ...view, on: [...view.on].sort() });
    assert.equal(writeLink({}), '');
    for (const filter of FILTERS) assert.deepEqual([...readLink(writeLink({ on: new Set([idOf(filter)]) })).on], [idOf(filter)]);
});

test('what a link says that is not known is left out', () => {
    const read = readLink('#cat=food,<b>,nope&cur=btc&open=yes&paid=0&dp=1&at=91,0,3&new=1&q=%E0%A4%A');
    assert.deepEqual([...read.on], ['cat=food', 'dp=1']);
    assert.equal(read.flat, false);
    assert.equal(read.at, null);
    assert.equal(read.id, null);
    assert.equal(readLink(`#q=${'x'.repeat(500)}`).q.length, 60);
    for (const wrong of [null, '', '1,2', '1,2,3,4', 'a,b,c', '1,181,3', '1,2,-1', '1e1,2,3', '1,2,99', ' 1,2,3', 'NaN,1,1']) assert.equal(readAt(wrong), null, wrong);
    assert.deepEqual(readAt('-33.8688,151.2093,12'), { lat: -33.8688, lon: 151.2093, zoom: 12 });
    for (const other of ['', '#', '#main', '#main?id=1', '#idea=1']) assert.equal(isView(other), false, other);
    for (const mine of ['#id=lst_a', '#q=&at=1,2,3', '#x=1&open=1']) assert.equal(isView(mine), true, mine);
});

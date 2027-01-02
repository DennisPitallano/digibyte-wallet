// node --test for what the merchant map shows (specs/048 US1).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { box, byName, directions, distance, distanceText, highlights, inView, nearest, rows, searchNames, toPoints } from '../../wwwroot/js/map/view.js';

const place = (id, name, lat, lon, more) => ({ id, name, lat, lon, approx: false, ...more });
const berlin = place('b', 'Café Berlin', 52.52, 13.405);
const paris = place('p', 'Paris Books', 48.857, 2.352);
const suva = place('s', 'Suva Surf', -18.14, 178.44);
const apia = place('a', 'Apia Market', -13.83, -171.76);
const all = byName([paris, suva, berlin, apia]);
const names = list => list.map(r => (r.place ?? r).name);

test('distances are right, also across the date line', () => {
    assert.ok(Math.abs(distance(berlin, paris) - 878) < 5);
    assert.ok(distance(suva, apia) < 1200);
    assert.equal(distance(paris, paris), 0);
    assert.equal(distanceText(0.4), 'less than 1 km');
    assert.equal(distanceText(3.14159, true), 'about 3.1 km');
    assert.equal(distanceText(12345.6), '12,346 km');
});

test('the closest come first, across the date line too', () => {
    assert.deepEqual(names(nearest(all, suva)), ['Suva Surf', 'Apia Market', 'Café Berlin', 'Paris Books']);
});

test('places at the same distance stay in the order of their names', () => {
    assert.deepEqual(names(all), ['Apia Market', 'Café Berlin', 'Paris Books', 'Suva Surf']);
    const twins = byName([place('2', 'Zoo', 1, 1), place('1', 'Äpfel', 1, 1), place('3', 'bar', 1, 1)]);
    assert.deepEqual(names(rows(twins, null, paris)), ['Äpfel', 'bar', 'Zoo']);
});

test('the list has the places the map shows, also when it is turned past the date line', () => {
    const europe = { west: -10, south: 40, east: 30, north: 60 };
    assert.deepEqual(names(rows(all, europe)), ['Café Berlin', 'Paris Books']);
    assert.deepEqual(names(rows(all, europe, paris)), ['Paris Books', 'Café Berlin']);
    assert.equal(rows(all, europe, paris)[0].km, 0);
    for (const [west, east] of [[170, 200], [-190, -160], [530, 560].map(l => l - 360)])
        assert.deepEqual(names(inView(all, { west, south: -30, east, north: 0 })).sort(), ['Apia Market', 'Suva Surf']);
    assert.equal(rows(all, null).length, toPoints(all).features.length);
    assert.deepEqual(inView(all, { west: 0, south: 0, east: 1, north: 1 }), []);
});

test('the map is told which places are community places', () => {
    const [store, community] = toPoints([{ id: 'a', kind: 'store', lat: 1, lon: 2 }, { id: 'b', kind: 'place', lat: 1, lon: 2 }]).features;
    assert.deepEqual([store.properties.kind, community.properties.kind, community.geometry.coordinates], ['store', 'place', [2, 1]]);
});

test('names are found without accents or case, by any word, and never as a pattern', () => {
    assert.deepEqual(names(searchNames(all, 'cafe')), ['Café Berlin']);
    assert.deepEqual(names(searchNames(all, 'BERL')), ['Café Berlin']);
    assert.deepEqual(names(searchNames(all, 'ooks')), []);
    assert.deepEqual(names(searchNames([place('1', 'Old Paris', 0, 0), paris], 'paris')), ['Paris Books', 'Old Paris']);
    for (const text of ['', '  ', '.*', '(', '[', '\\']) assert.deepEqual(searchNames(all, text), [], text);
});

test('directions go to the point DigiPay published, in three map services', () => {
    // For an approximate place that point is the middle of its area; the exact one never reaches the page.
    const links = directions(place('x', 'Home bakery', 52.525, -13.41, { approx: true }));
    assert.deepEqual(links.map(l => l.name), ['Apple Maps', 'Google Maps', 'OpenStreetMap']);
    for (const { href } of links) {
        assert.equal(new URL(href).protocol, 'https:');
        assert.match(decodeURIComponent(href), /52\.525,-13\.41$/);
    }
});

test('a box around points takes the short way round', () => {
    const europe = box([berlin, paris]).flat();
    [2.352, 48.857, 13.405, 52.52].forEach((edge, i) => assert.ok(Math.abs(europe[i] - edge) < 1e-9));
    const [[west], [east]] = box([suva, apia]);
    assert.ok(east - west < 15);
});

test('the list of the whole world starts with a few new and recently paid places, each once', () => {
    const some = Array.from({ length: 9 }, (_, i) => place(`x${i}`, `Shop ${i}`, 0, i, { new: i < 5, paid: i > 3 }));
    for (const random of [() => 0, () => 0.999, Math.random]) {
        const [fresh, paid, ...rest] = highlights(some, 3, random);
        assert.deepEqual([fresh.title, paid.title, rest.length], ['New', 'Recently paid with DGB', 0]);
        assert.deepEqual([fresh.places.length, paid.places.length], [3, 3]);
        assert.ok(fresh.places.every(p => p.new) && paid.places.every(p => p.paid));
        assert.equal(new Set([...fresh.places, ...paid.places]).size, 6);
    }
    // Chance decides, not the alphabet.
    assert.notDeepEqual(highlights(some, 3, () => 0)[0].places, highlights(some, 3, () => 0.999)[0].places);
    assert.deepEqual(highlights(all, 2).map(g => [g.title, g.places.length]), [['A few to start with', 2]]);
    assert.deepEqual(highlights([]), []);
});

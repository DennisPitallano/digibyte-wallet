// node --test for js/map/discover.js (specs/048 US6). What the page does with it is in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { clearness, nameClearness, stillness, surprise, turn } from '../../wwwroot/js/map/discover.js';
import { matching } from '../../wwwroot/js/map/filters.js';

const place = (id, cat = 'food') => ({ id, cat, kind: 'store', dgb: true, dd: false });

test('every matching place can come, and no other', () => {
    const all = [place('a'), place('b', 'shopping'), place('c'), place('d')];
    const fit = matching(all, new Set(['cat=food']));
    const got = new Set(Array.from({ length: 300 }, (_, i) => surprise(fit, null, () => i / 300).id));
    assert.deepEqual([...got].sort(), ['a', 'c', 'd']);
    // The highest number a random one can be still gives a place.
    assert.equal(surprise(fit, null, () => 1 - Number.EPSILON / 2).id, 'd');
});

test('never the same twice in a row, unless it is the only one', () => {
    const all = [place('a'), place('b'), place('c')];
    let last = null;
    for (let i = 0; i < 500; i++) {
        const { id } = surprise(all, last);
        assert.notEqual(id, last);
        last = id;
    }
    assert.equal(surprise([place('a')], 'a').id, 'a');
    // The last one no longer fits the filters.
    assert.equal(surprise([place('b')], 'a').id, 'b');
});

test('nothing to pick gives nothing', () => assert.equal(surprise([], 'a'), null));

function globe() {
    const moves = [], frames = [];
    let lng = 10;
    const map = { getCenter: () => ({ lng, lat: 25 }), jumpTo({ center }, data) { [lng] = center; moves.push({ lng, lat: center[1], data }); } };
    return { map, moves, frame: f => frames.push(f), at: now => frames.splice(0).forEach(f => f(now)), waiting: () => frames.length };
}

test('the globe turns slowly eastwards and its moves are marked', () => {
    const g = globe(), rest = stillness(new EventTarget(), new AbortController().signal);
    turn(g.map, rest, { frame: g.frame, reduced: () => false });
    for (let now = 0; now <= 1000; now += 50) g.at(now);
    const last = g.moves.at(-1);
    assert.ok(Math.abs(last.lng - 13) < 1e-9, `${last.lng}`);
    assert.equal(last.lat, 25);
    assert.ok(g.moves.every(m => m.data.turning));
    // A hidden tab gets no frames; afterwards it doesn't leap ahead.
    g.at(600_000);
    assert.ok(g.moves.at(-1).lng - last.lng < 0.5);
});

test('any touch, scroll, key or typing stops it for good, also before it began', () => {
    for (const type of ['pointerdown', 'touchstart', 'wheel', 'keydown', 'input', 'click']) {
        const g = globe(), page = new EventTarget(), rest = stillness(page, new AbortController().signal);
        turn(g.map, rest, { frame: g.frame, reduced: () => false });
        g.at(0);
        page.dispatchEvent(new Event(type));
        const before = g.moves.length;
        g.at(50);
        assert.deepEqual([g.moves.length, g.waiting()], [before, 0], type);
        turn(g.map, rest, { frame: g.frame, reduced: () => false });
        g.at(100);
        assert.equal(g.moves.length, before, type);
    }
});

test('it rests with reduced motion, after one round and when the page is left', () => {
    const still = globe(), life = new AbortController();
    turn(still.map, stillness(new EventTarget(), life.signal), { frame: still.frame, reduced: () => true });
    still.at(0);
    assert.deepEqual([still.moves.length, still.waiting()], [0, 0]);

    const round = globe();
    turn(round.map, stillness(new EventTarget(), life.signal), { frame: round.frame, reduced: () => false });
    let now = 0;
    while (round.waiting() && now < 1e6) round.at(now += 100);
    assert.ok(Math.abs(round.moves.at(-1).lng - 370) < 1, `${round.moves.at(-1).lng}`);

    const left = globe();
    turn(left.map, stillness(new EventTarget(), life.signal), { frame: left.frame, reduced: () => false });
    life.abort();
    left.at(0);
    assert.equal(left.moves.length, 0);
});

test('town names are gone at the edge of the globe and whole well before it', () => {
    const at = lon => nameClearness({ lat: 0, lon: 0 }, { lat: 0, lon }, 1.4, 720);
    assert.deepEqual([at(0), at(40), at(89), at(180)], [1, 1, 0, 0]);
    const steps = Array.from({ length: 90 }, (_, lon) => at(lon));
    assert.ok(steps.every((s, i) => !i || s <= steps[i - 1]) && steps.some(s => s > 0 && s < 1));
    assert.equal(nameClearness({ lat: 0, lon: 0 }, { lat: 0, lon: 89 }, 6, 720), 1);
});

test('the button that stops the globe is no touch of its own, and hears once when it stops', () => {
    const page = new EventTarget(), inside = new EventTarget();
    let heard = 0;
    const rest = stillness(page, new AbortController().signal, { except: { contains: t => t === inside }, onStop: () => heard++ });
    const from = (type, key) => Object.defineProperties(new Event(type), { target: { value: inside }, key: { value: key } });
    for (const own of [from('pointerdown'), from('click'), from('keydown', 'Enter'), from('keydown', ' ')]) page.dispatchEvent(own);
    assert.deepEqual([rest.still, heard], [true, 0]);
    // The button still has the focus, but this key isn't for it.
    page.dispatchEvent(from('keydown', 'Shift'));
    rest.stop();
    assert.deepEqual([rest.still, heard], [false, 1]);

    // After a whole round it has stopped too.
    const g = globe(), round = stillness(new EventTarget(), new AbortController().signal, { onStop: () => heard++ });
    turn(g.map, round, { frame: g.frame, reduced: () => false });
    let now = 0;
    while (g.waiting() && now < 1e6) g.at(now += 100);
    assert.deepEqual([round.still, heard], [false, 2]);
});

test('groups fade towards the edge of the globe, and not when it has none', () => {
    const centre = { lat: 25, lon: 10 }, at = (lon, zoom = 1.4) => clearness(centre, { lat: 0, lon }, zoom, 720);
    assert.equal(at(10), 1);
    assert.equal(at(50), 1);
    const line = [50, 60, 70, 80, 90, 100].map(lon => at(lon));
    assert.deepEqual(line, [...line].sort((a, b) => b - a));
    assert.equal(at(95), 0.2);
    assert.equal(at(-75), 0.2);
    // Across the date line it is still close by.
    assert.equal(clearness({ lat: 0, lon: 179 }, { lat: 0, lon: -179 }, 1.4, 720), 1);
    assert.equal(at(95, 6), 1);
});

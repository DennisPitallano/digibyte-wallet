// node --test for js/map/suggest-dialog.js with a stand-in for the dialog (specs/048 US5). The browser journey is in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { PROBLEMS, problem, suggestDialog, wrongField } from '../../wwwroot/js/map/suggest-dialog.js';

class Part extends EventTarget {
    textContent = ''; hidden = false; value = ''; checked = false; attributes = {}; focused = 0; children = [];
    classList = { toggle() {}, remove() {} };
    setAttribute(name, value) { this.attributes[name] = value; }
    removeAttribute(name) { delete this.attributes[name]; }
    focus() { this.focused++; }
    append(...items) { this.children.push(...items); }
    replaceChildren(...items) { this.children = items; }
    querySelectorAll() { return this.children; }
    scrollIntoView() {}
}
globalThis.document = { createElement: () => new Part() };

const BERLIN = { name: 'Berlin', region: 'State of Berlin', cc: 'DE', lat: 52.5, lon: 13.4, tz: 'Europe/Berlin' };
const settle = () => new Promise(r => setTimeout(r));

async function setup(send, towns = async () => [{ name: 'Berlinland', cc: 'DE', lat: 0, lon: 0, tz: null }, BERLIN]) {
    const names = [...Object.keys(PROBLEMS).map(n => `field-${n}`), 'dd', 'category', 'error', 'send', 'same', 'town-note', 'towns', 'match-name', 'match-where', 'yes', 'no', 'cancel',
        'here', 'pin-note', 'pin-map', 'pin-tools', 'pin-look', 'pin-middle', 'pin-remove'];
    const parts = Object.fromEntries(names.map(n => [n, new Part()]));
    const state = { sent: [], done: 0, closed: 0, shown: [] };
    const form = Object.assign(new Part(), { reset() { for (const p of Object.values(parts)) { p.value = ''; p.checked = false; } } });
    const dialog = Object.assign(new Part(), {
        open: false,
        querySelector: q => q === 'form' ? form : parts[/data-suggest-([\w-]+)/.exec(q)[1]],
        showModal() { this.open = true; },
        close() { this.open = false; this.dispatchEvent(new Event('close')); },
    });
    const life = new AbortController();
    const suggest = suggestDialog(dialog, {
        signal: life.signal, towns, done: () => state.done++, closed: () => state.closed++, show: id => state.shown.push(id),
        send: (body, abort) => { state.sent.push({ body, abort }); return send(body, abort); },
    });
    const press = async name => { parts[name].dispatchEvent(new Event('click')); await settle(); };
    const submit = async () => { form.dispatchEvent(new Event('submit', { cancelable: true })); await settle(); };
    const chooseTown = async () => {
        parts['field-town'].value = 'Berl';
        parts['field-town'].dispatchEvent(new Event('input'));
        await new Promise(r => setTimeout(r, 300));
        // A country can't be where a business is.
        assert.equal(parts.towns.children.length, 1);
        parts.towns.children[0].dispatchEvent(new Event('click'));
    };
    const fill = async () => {
        parts['field-name'].value = '  Blue Note ';
        parts.category.value = 'shopping';
        parts['field-address'].value = 'Street 5';
        parts['field-currency'].checked = true;
        parts['field-proofUrl'].value = 'https://example.org/post';
        await chooseTown();
    };
    suggest.open();
    return { parts, state, dialog, form, suggest, press, submit, fill, life };
}
const refuse = (status, body) => { throw Object.assign(new Error(), { status, body }); };

test('fields are checked from top to bottom', () => {
    const s = { name: 'Blue Note', category: 'food', address: 'x', town: BERLIN, dgb: false, dd: true, proofUrl: 'https://a.example/', website: null };
    assert.equal(wrongField(s), null);
    const order = [['website', 'http://a.example'], ['proofUrl', ''], ['dd', false], ['town', null], ['address', ''], ['category', ''], ['name', 'x']];
    for (const [field, value] of order) {
        s[field] = value;
        assert.equal(wrongField(s), field === 'dd' ? 'currency' : field);
    }
});

test('a suggestion holds what was typed and the chosen town, and the form is empty afterwards', async () => {
    const t = await setup(async () => null);
    await t.fill();
    await t.submit();
    assert.deepEqual(t.state.sent[0].body, {
        name: 'Blue Note', category: 'shopping', address: 'Street 5', town: { name: 'Berlin', cc: 'DE', lat: 52.5, lon: 13.4 }, pin: null,
        dgb: true, dd: false, proofUrl: 'https://example.org/post', website: null, sameAsChecked: false,
    });
    assert.deepEqual([t.dialog.open, t.state.done, t.state.closed, t.parts['field-name'].value], [false, 1, 1, '']);
});

const at = (coords) => Object.defineProperty(globalThis, 'navigator', {
    configurable: true, value: { geolocation: { getCurrentPosition: (found, refused) => coords ? found({ coords }) : refused() } },
});

test('a pin where they are is sent, also without a map, and is gone afterwards', async () => {
    const t = await setup(async () => null);
    await t.fill();
    at({ latitude: 52.53100049, longitude: 13.402, accuracy: 1840 });
    await t.press('here');
    assert.match(t.parts['pin-note'].textContent, /off by about 1\.8 km/);
    assert.match(t.parts['pin-look'].href, /viewpoint=52\.531%2C13\.402$/);
    await t.submit();
    assert.deepEqual(t.state.sent[0].body.pin, { lat: 52.531, lon: 13.402 });
    await t.fill();
    await t.submit();
    assert.equal(t.state.sent[1].body.pin, null);
});

test('a pin can be removed, and a refused location places none', async () => {
    const t = await setup(async () => null);
    await t.fill();
    at({ latitude: 52.531, longitude: 13.402, accuracy: 5 });
    await t.press('here');
    await t.press('pin-remove');
    at(null);
    await t.press('here');
    assert.match(t.parts['pin-note'].textContent, /isn't available/);
    await t.submit();
    assert.equal(t.state.sent[0].body.pin, null);
});

test('a pin too far from the town is explained, and a map needs a town first', async () => {
    const t = await setup(async () => refuse(400, { error: 'invalid_field', field: 'pin' }));
    await t.press('field-pin');
    assert.match(t.parts.error.textContent, /Choose the town first/);
    await t.fill();
    await t.submit();
    assert.deepEqual([t.parts.error.textContent, t.parts['field-pin'].focused, t.parts['field-pin'].attributes['aria-invalid']], [PROBLEMS.pin, 1, undefined]);
});

test('without a proof link nothing is sent and it is explained at the field', async () => {
    const t = await setup(async () => null);
    await t.fill();
    t.parts['field-proofUrl'].value = '';
    await t.submit();
    assert.equal(t.state.sent.length, 0);
    assert.match(t.parts.error.textContent, /showing that it takes DigiByte/);
    assert.deepEqual([t.parts['field-proofUrl'].focused, t.parts['field-proofUrl'].attributes['aria-invalid'], t.parts['field-name'].attributes['aria-invalid']], [1, 'true', undefined]);
});

test('an address typed without https:// is completed, and nothing else is', async () => {
    const t = await setup(async () => null);
    for (const [typed, sent] of [['example.org/we-take-dgb', 'https://example.org/we-take-dgb'], ['www.example.org', 'https://www.example.org'], ['https://example.org', 'https://example.org'],
        ['http://example.org', 'http://example.org'], ['javascript:alert(1)', 'javascript:alert(1)'], ['on our door', 'on our door'], ['', '']]) {
        t.parts['field-proofUrl'].value = typed;
        assert.equal(t.suggest.read().proofUrl, sent);
    }
    t.parts['field-website'].value = 'example.org';
    assert.equal(t.suggest.read().website, 'https://example.org');
});

test('changing the town after choosing it means choosing again', async () => {
    const t = await setup(async () => null);
    await t.fill();
    t.parts['field-town'].value = 'Paris';
    t.parts['field-town'].dispatchEvent(new Event('input'));
    await t.submit();
    assert.equal(t.state.sent.length, 0);
    assert.equal(t.parts.error.textContent, PROBLEMS.town);
    t.life.abort();
});

test('a similar place is asked about: it can be shown, or the suggestion sent anyway', async () => {
    const match = { id: 'lst_a', name: '<b>Blue</b>', address: 'Street 5', cc: 'DE' };
    const t = await setup(async body => body.sameAsChecked ? null : refuse(409, { error: 'maybe_same', match }));
    await t.fill();
    await t.submit();
    assert.deepEqual([t.parts.same.hidden, t.parts.send.hidden, t.parts.yes.focused], [false, true, 1]);
    assert.deepEqual([t.parts['match-name'].textContent, t.parts['match-where'].textContent], ['<b>Blue</b>', 'Street 5, Germany']);
    // Enter doesn't answer the question.
    await t.submit();
    assert.equal(t.state.sent.length, 1);
    await t.press('no');
    assert.deepEqual([t.state.sent[1].body.sameAsChecked, t.state.done, t.dialog.open], [true, 1, false]);

    await t.fill();
    t.suggest.open();
    await t.submit();
    await t.press('yes');
    assert.deepEqual([t.state.shown, t.state.done, t.dialog.open], [['lst_a'], 1, false]);
});

test('changing something takes the question back', async () => {
    const t = await setup(async () => refuse(409, { match: { id: 'lst_a', name: 'Blue', cc: 'DE' } }));
    await t.fill();
    await t.submit();
    t.form.dispatchEvent(new Event('input'));
    assert.deepEqual([t.parts.same.hidden, t.parts.send.hidden], [true, false]);
});

test('a refusal keeps what was typed, also after closing', async () => {
    for (const status of [429, 502, 404]) {
        const t = await setup(async () => refuse(status, null));
        await t.fill();
        await t.submit();
        assert.deepEqual([t.dialog.open, t.parts.error.textContent, t.state.done], [true, problem(status), 0]);
        t.dialog.close();
        t.suggest.open();
        assert.deepEqual([t.parts['field-name'].value.trim(), t.parts.error.textContent], ['Blue Note', '']);
    }
    const t = await setup(async () => refuse(400, { error: 'invalid_field', field: 'proofUrl' }));
    await t.fill();
    await t.submit();
    assert.equal(t.parts.error.textContent, PROBLEMS.proofUrl);
});

test('a second press while sending does nothing, and closing gives up', async () => {
    const t = await setup(() => new Promise(() => {}));
    await t.fill();
    await t.submit();
    await t.submit();
    assert.equal(t.state.sent.length, 1);
    t.dialog.close();
    assert.equal(t.state.sent[0].abort.aborted, true);
    assert.equal(t.state.done, 0);
});

test('when towns can\'t be searched the form says so', async () => {
    const t = await setup(async () => null, async () => refuse(502));
    t.parts['field-town'].value = 'Berlin';
    t.parts['field-town'].dispatchEvent(new Event('input'));
    await new Promise(r => setTimeout(r, 300));
    assert.match(t.parts['town-note'].textContent, /isn't possible right now/);
});

// node --test for js/map/report-dialog.js with a stand-in for the dialog (specs/048 US4). The browser journey is in map.spec.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { problem, reportDialog } from '../../wwwroot/js/map/report-dialog.js';

class Part extends EventTarget {
    textContent = ''; hidden = false; value = ''; attributes = {}; focused = 0;
    setAttribute(name, value) { this.attributes[name] = value; }
    removeAttribute(name) { delete this.attributes[name]; }
    focus() { this.focused++; }
}

function setup(send) {
    const parts = Object.fromEntries(['error', 'send', 'note', 'left', 'owner', 'cancel', 'name'].map(n => [n, new Part()]));
    const radio = Object.assign(new Part(), { value: 'closed' });
    const state = { reason: null, done: 0, closed: 0, sent: [] };
    const form = Object.assign(new Part(), {
        querySelector: q => q.endsWith(':checked') ? state.reason && { value: state.reason } : radio,
        reset() { state.reason = null; parts.note.value = ''; },
    });
    const dialog = Object.assign(new Part(), {
        open: false,
        querySelector: q => q === 'form' ? form : parts[/data-report-(\w+)/.exec(q)[1]],
        showModal() { this.open = true; },
        close() { this.open = false; this.dispatchEvent(new Event('close')); },
    });
    const life = new AbortController();
    const report = reportDialog(dialog, {
        signal: life.signal, done: () => state.done++, closed: () => state.closed++,
        send: (body, abort) => { state.sent.push({ body, abort }); return send(body, abort); },
    });
    const submit = async () => { form.dispatchEvent(new Event('submit', { cancelable: true })); await new Promise(r => setTimeout(r)); };
    return { parts, state, dialog, report, submit, radio, life };
}

test('a report holds the place, the reason and the note, and nothing else', async () => {
    const t = setup(async () => null);
    t.report.open({ id: 'lst_a', name: '<b>Cafe</b>', lat: 52, lon: 13 });
    assert.equal(t.parts.name.textContent, '<b>Cafe</b>');
    t.state.reason = 'no_dgb';
    t.parts.note.value = '  They said no  ';
    await t.submit();
    assert.deepEqual(t.state.sent[0].body, { targetId: 'lst_a', reason: 'no_dgb', note: 'They said no' });
    assert.deepEqual([t.dialog.open, t.state.done, t.state.closed], [false, 1, 1]);
});

test('without a reason nothing is sent', async () => {
    const t = setup(async () => null);
    t.report.open({ id: 'lst_a', name: 'Cafe' });
    await t.submit();
    assert.equal(t.state.sent.length, 0);
    assert.equal(t.parts.error.textContent, 'Choose a reason.');
    assert.equal(t.radio.focused, 1);
});

test('a refusal keeps the dialog open with what was typed, and it can be sent again', async () => {
    const t = setup(async () => { throw Object.assign(new Error(), { status: 429 }); });
    t.report.open({ id: 'lst_a', name: 'Cafe' });
    t.state.reason = 'closed';
    t.parts.note.value = 'Shut';
    await t.submit();
    assert.deepEqual([t.dialog.open, t.state.done, t.parts.note.value, t.parts.error.textContent], [true, 0, 'Shut', problem(429)]);
    assert.equal(t.parts.send.attributes['aria-disabled'], undefined);
    await t.submit();
    assert.equal(t.state.sent.length, 2);
    // The next place starts empty.
    t.dialog.close();
    t.report.open({ id: 'lst_b', name: 'Shop' });
    assert.deepEqual([t.parts.note.value, t.parts.error.textContent, t.state.reason], ['', '', null]);
});

test('a second press while sending does nothing, and closing gives up', async () => {
    let answer;
    const t = setup(() => new Promise(r => { answer = r; }));
    t.report.open({ id: 'lst_a', name: 'Cafe' });
    t.state.reason = 'closed';
    await t.submit();
    await t.submit();
    assert.equal(t.state.sent.length, 1);
    t.report.close();
    assert.equal(t.state.sent[0].abort.aborted, true);
    answer(null);
    await new Promise(r => setTimeout(r));
    assert.equal(t.state.done, 0);
    assert.equal(t.parts.send.attributes['aria-disabled'], undefined);
});

test('leaving the page gives up as well', async () => {
    const t = setup(() => new Promise(() => {}));
    t.report.open({ id: 'lst_a', name: 'Cafe' });
    t.state.reason = 'closed';
    await t.submit();
    t.life.abort();
    assert.equal(t.state.sent[0].abort.aborted, true);
});

test('only the merchant of a DigiPay store is sent to the dashboard', () => {
    const t = setup(async () => null);
    for (const [kind, hidden] of [['store', false], ['place', true]]) {
        t.report.open({ id: 'x', name: 'Cafe', kind });
        t.state.reason = 'owner_removal';
        t.dialog.querySelector('form').dispatchEvent(new Event('input'));
        assert.equal(t.parts.owner.hidden, hidden);
    }
});

test('each refusal has its own words', () => {
    const texts = [404, 429, 400, 502].map(problem);
    assert.equal(new Set(texts).size, 4);
    assert.equal(problem(undefined), problem(502));
});

// node --test for the shared tag script, src/DigiByte.UI/wwwroot/js/nfc.js, with a fake NDEFReader.
// Rules and states: specs/047-nfc-tags/contracts/nfc-script.md.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import vm from 'node:vm';

const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, '..', '..', '..', 'DigiByte.UI', 'wwwroot', 'js', 'nfc.js'), 'utf8');

const LINK = 'https://pay.example/pay/store/sto_1';
const bytes = text => new DataView(new TextEncoder().encode(text).buffer);
const url = text => ({ recordType: 'url', data: bytes(text) });
const text = value => ({ recordType: 'text', encoding: 'utf-8', data: bytes(value) });
const domError = name => Object.assign(new Error('browser text that must never be shown'), { name });
const settle = async () => { for (let i = 0; i < 20; i++) await Promise.resolve(); };

function load({ reader = true, secure = true, framed = false, lockable = true, permission = 'granted',
                scanError = null, writeError = null, lockError = null, holdWrite = false } = {}) {
    const readers = [], states = [], logged = [], timers = new Map();
    const docListeners = {}, winListeners = {};
    let timerId = 0, permissionQueries = 0;

    class FakeReader {
        constructor() { readers.push(this); this.writes = []; this.locks = 0; this.listeners = {}; }
        addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
        async scan({ signal } = {}) { this.signal = signal; if (scanError) throw domError(scanError); }
        async write(message, options) {
            this.writes.push({ message, options });
            if (holdWrite) await new Promise(resolve => { this.finishWrite = resolve; });
            if (writeError) throw domError(writeError);
        }
        fire(type, event = {}) { for (const fn of this.listeners[type] ?? []) fn(event); }
        // Fires even after an abort, so a late event from an old session is really tried.
        async tap(...records) { this.fire('reading', { serialNumber: '', message: { records } }); await settle(); }
    }
    if (lockable) FakeReader.prototype.makeReadOnly = async function () { this.locks++; if (lockError) throw domError(lockError); };

    const document = { visibilityState: 'visible', addEventListener: (t, fn) => { (docListeners[t] ??= []).push(fn); } };
    const window = {
        isSecureContext: secure,
        addEventListener: (t, fn) => { (winListeners[t] ??= []).push(fn); },
        setTimeout: (fn, ms) => { timers.set(++timerId, { fn, ms }); return timerId; },
        clearTimeout: id => timers.delete(id),
    };
    window.self = window;
    window.top = framed ? {} : window;
    if (reader) window.NDEFReader = FakeReader;
    const note = (...args) => logged.push(args);
    vm.runInNewContext(source, {
        window, document, URL, TextDecoder, AbortController, WeakMap, Promise,
        console: { log: note, info: note, warn: note, error: note, debug: note },
        navigator: { permissions: { query: async () => { permissionQueries++; return { state: permission }; } } },
    });
    const sink = { invokeMethodAsync: async (method, state, detail) => { states.push([method, state, detail]); } };
    return {
        nfc: window.digiNfc, readers, sink, logged, document,
        names: () => states.map(s => s[1]),
        last: () => states.at(-1).slice(1),
        states,
        permissionQueries: () => permissionQueries,
        hide() { document.visibilityState = 'hidden'; for (const fn of docListeners.visibilitychange ?? []) fn(); },
        timeouts: () => [...timers.values()].map(t => t.ms),
        expire() { for (const [id, t] of [...timers]) { timers.delete(id); t.fn(); } },
    };
}

async function started(options, run = (e) => e.nfc.write(LINK, e.sink)) {
    const env = load(options);
    run(env);
    await settle();
    return { ...env, reader: env.readers[0] };
}

// ----- facts -----

test('facts reports what the browser can do and never asks for permission', () => {
    const facts = o => { const e = load(o); const f = e.nfc.facts(); assert.equal(e.readers.length + e.permissionQueries(), 0); return [f.canUse, f.canLock]; };
    assert.deepEqual(facts(), [true, true]);
    assert.deepEqual(facts({ lockable: false }), [true, false]);
    assert.deepEqual(facts({ reader: false }), [false, false]);
    assert.deepEqual(facts({ secure: false }), [false, false]);
    assert.deepEqual(facts({ framed: true }), [false, false]);
});

// ----- writing and checking -----

for (const [name, records] of [['no records', []], ['one "empty" record', [{ recordType: 'empty' }]]]) {
    test(`a blank tag (${name}) is written, then ready only after it is read back`, async () => {
        const e = await started();
        assert.deepEqual(e.states[0], ['OnNfcState', 'waiting', '']);
        await e.reader.tap(...records);
        assert.deepEqual(e.names(), ['waiting', 'writing', 'checking']);
        assert.equal(JSON.stringify(e.reader.writes[0].message), JSON.stringify({ records: [{ recordType: 'url', data: LINK }] }));
        await e.reader.tap(url(LINK));
        assert.deepEqual(e.last(), ['ready', '']);
        assert.equal(e.reader.signal.aborted, true);
    });
}

test('other content is never overwritten without being asked, and is not passed on', async () => {
    const e = await started();
    await e.reader.tap(url('https://someone.else/private'));
    assert.deepEqual(e.last(), ['occupied', '']);
    assert.equal(e.reader.writes.length, 0);
});

test('replace writes over other content', async () => {
    const e = await started({}, e => e.nfc.write(LINK, e.sink, { replace: true }));
    await e.reader.tap(text('old'));
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'writing', 'checking', 'ready']);
});

test('a tag that already holds exactly the link is ready without writing', async () => {
    const e = await started();
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'ready']);
    assert.equal(e.reader.writes.length, 0);
});

test('the link plus a second record is other content', async () => {
    const e = await started();
    await e.reader.tap(url(LINK), text('extra'));
    assert.equal(e.last()[0], 'occupied');
});

for (const [name, records] of [['another link', [url(LINK + '2')]], ['nothing', []], ['an extra record', [url(LINK), text('x')]]]) {
    test(`reading back ${name} is a mismatch, never ready`, async () => {
        const e = await started();
        await e.reader.tap();
        await e.reader.tap(...records);
        assert.equal(e.last()[0], 'mismatch');
        assert.ok(!e.names().includes('ready'));
    });
}

test('a read event during the write is ignored', async () => {
    const e = await started({ holdWrite: true });
    await e.reader.tap();
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'writing']);
    assert.equal(e.reader.writes.length, 1);
    e.reader.finishWrite();
    await settle();
    assert.equal(e.last()[0], 'checking');
});

// ----- failures -----

for (const [error, permission, detail] of [
    ['NotAllowedError', 'denied', 'denied'], ['NotAllowedError', 'prompt', 'denied'], ['NotAllowedError', 'granted', 'unknown'],
    ['NotSupportedError', 'granted', 'unavailable'], ['NotReadableError', 'granted', 'unavailable'],
    ['NetworkError', 'granted', 'moved'], ['SomethingNew', 'granted', 'unknown'],
]) {
    test(`${error} with the permission ${permission} fails as ${detail}`, async () => {
        const scan = await started({ scanError: error, permission });
        assert.deepEqual(scan.last(), ['failed', detail]);
        const write = await started({ writeError: error, permission });
        await write.reader.tap();
        assert.deepEqual(write.last(), ['failed', detail]);
        assert.ok(!write.names().includes('ready'));
    });
}

// Chrome fires readingerror both for a tag type it can't use and for a moment's lost contact, and keeps looking.
test('a read error keeps the reader going, and the next good read carries on', async () => {
    const e = await started();
    e.reader.fire('readingerror');
    assert.deepEqual(e.last(), ['retry', '']);
    assert.equal(e.reader.signal.aborted, false);
    assert.deepEqual(e.timeouts(), [60000]);
    await e.reader.tap();
    e.reader.fire('readingerror');
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'retry', 'writing', 'checking', 'retry', 'ready']);
    assert.equal(e.reader.writes.length, 1);
});

test('three read errors in a row fail as unreadable; a good read starts the count again', async () => {
    const e = await started();
    e.reader.fire('readingerror');
    e.reader.fire('readingerror');
    await e.reader.tap();
    e.reader.fire('readingerror');
    e.reader.fire('readingerror');
    assert.equal(e.last()[0], 'retry');
    e.reader.fire('readingerror');
    assert.deepEqual(e.last(), ['failed', 'unreadable']);
    assert.equal(e.reader.signal.aborted, true);
    e.reader.fire('readingerror');
    assert.equal(e.last()[0], 'failed');
});

test('a read error during a write, or from an old session, is ignored', async () => {
    const e = await started({ holdWrite: true });
    await e.reader.tap();
    e.reader.fire('readingerror');
    assert.equal(e.last()[0], 'writing');
    e.nfc.write(LINK, e.sink);
    await settle();
    e.readers[0].fire('readingerror');
    assert.equal(e.last()[0], 'waiting');
});

test('a read error while waiting to lock still needs the right tag', async () => {
    const e = await started({}, e => e.nfc.lock(LINK, e.sink));
    e.reader.fire('readingerror');
    await e.reader.tap(url(LINK + '2'));
    assert.deepEqual(e.last(), ['failed', 'different']);
    assert.equal(e.reader.locks, 0);
});

test('a browser without NFC fails as unavailable instead of throwing', async () => {
    const e = await started({ reader: false });
    assert.deepEqual(e.last(), ['failed', 'unavailable']);
});

for (const bad of ['http://pay.example/x', 'http://localhost.example.com/x', 'http://127.0.0.1/x', 'digibyte:dgb1q', 'javascript:alert(1)',
                   'https://user@pay.example/x', '', null]) {
    test(`${JSON.stringify(bad)} is refused before the reader is touched`, async () => {
        for (const run of [e => e.nfc.write(bad, e.sink), e => e.nfc.lock(bad, e.sink)]) {
            const e = await started({}, run);
            assert.deepEqual(e.last(), ['failed', 'invalid']);
            assert.equal(e.readers.length, 0);
        }
    });
}

test('http://localhost is accepted on any port, for development', async () => {
    for (const link of ['http://localhost/x', 'http://localhost:5999/x']) {
        const e = await started({}, e => e.nfc.write(link, e.sink));
        assert.equal(e.last()[0], 'waiting');
    }
});

// ----- stopping -----

test('hiding the page, 60 seconds without a tag, and cancel each stop the session', async () => {
    for (const stop of [e => e.hide(), e => e.expire(), e => e.nfc.cancel()]) {
        const e = await started();
        assert.deepEqual(e.timeouts(), [60000]);
        stop(e);
        assert.deepEqual(e.last(), ['stopped', '']);
        assert.equal(e.reader.signal.aborted, true);
        assert.deepEqual(e.timeouts(), []);
        await e.reader.tap();
        assert.deepEqual(e.names(), ['waiting', 'stopped']);
    }
});

test('waiting for the check also times out, without saying ready', async () => {
    const e = await started();
    await e.reader.tap();
    e.expire();
    assert.deepEqual(e.names(), ['waiting', 'writing', 'checking', 'stopped']);
});

test('cancelling during a write reports nothing after stopped', async () => {
    const e = await started({ holdWrite: true });
    await e.reader.tap();
    e.nfc.cancel();
    e.reader.finishWrite();
    await settle();
    assert.equal(e.last()[0], 'stopped');
});

test('a new session replaces the old one, whose late events are ignored', async () => {
    const e = await started();
    e.nfc.write(LINK, e.sink);
    await settle();
    assert.equal(e.readers[0].signal.aborted, true);
    await e.readers[0].tap();
    assert.deepEqual(e.names(), ['waiting', 'waiting']);
    assert.equal(e.readers[0].writes.length, 0);
});

test('cancel with nothing running does nothing', () => {
    const e = load();
    e.nfc.cancel();
    assert.equal(e.states.length, 0);
});

// ----- locking -----

test('a lock waits for the tag, compares it, then locks', async () => {
    const e = await started({}, e => e.nfc.lock(LINK, e.sink));
    assert.deepEqual(e.last(), ['waiting', 'lock']);
    assert.equal(e.reader.locks, 0);
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'locking', 'locked']);
    assert.equal(e.reader.locks, 1);
});

for (const [name, records] of [['another link', [url(LINK + '2')]], ['a blank tag', []], ['an extra record', [url(LINK), text('x')]]]) {
    test(`${name} is never locked`, async () => {
        const e = await started({}, e => e.nfc.lock(LINK, e.sink));
        await e.reader.tap(...records);
        assert.deepEqual(e.last(), ['failed', 'different']);
        assert.equal(e.reader.locks, 0);
    });
}

test('a lock that fails is never reported as locked', async () => {
    const e = await started({ lockError: 'NetworkError' }, e => e.nfc.lock(LINK, e.sink));
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.last(), ['failed', 'moved']);
    assert.ok(!e.names().includes('locked'));
});

test('a browser that cannot lock fails as unavailable', async () => {
    const e = await started({ lockable: false }, e => e.nfc.lock(LINK, e.sink));
    assert.deepEqual(e.last(), ['failed', 'unavailable']);
});

// ----- reading -----

test('read gives the first link or text and then stops', async () => {
    const e = await started({}, e => e.nfc.read(e.sink));
    await e.reader.tap({ recordType: 'mime', data: bytes('x') }, text('first'), url(LINK));
    assert.deepEqual(e.last(), ['content', 'first']);
    await e.reader.tap(url(LINK));
    assert.deepEqual(e.names(), ['waiting', 'content']);
});

test('read gives at most 4,096 characters, and empty text for a tag with nothing usable', async () => {
    const long = await started({}, e => e.nfc.read(e.sink));
    await long.reader.tap(text('a'.repeat(5000)));
    assert.equal(long.last()[1].length, 4096);
    const empty = await started({}, e => e.nfc.read(e.sink));
    await empty.reader.tap();
    assert.deepEqual(empty.last(), ['content', '']);
});

// ----- buttons -----

function button(attrs) {
    const listeners = new Set();
    return {
        attrs, listeners,
        getAttribute: k => attrs[k] ?? null,
        addEventListener: (type, fn) => { assert.equal(type, 'click'); listeners.add(fn); },
        removeEventListener: (type, fn) => listeners.delete(fn),
        click() { for (const fn of [...listeners]) fn({}); },
    };
}

test('a bound button starts the reader inside its own click, using its current attributes', async () => {
    const e = load();
    const b = button({ 'data-nfc-action': 'write', 'data-nfc-url': LINK });
    e.nfc.bind(b, e.sink);
    e.nfc.bind(b, e.sink);
    assert.equal(b.listeners.size, 1);
    b.click();
    assert.equal(e.readers.length, 1); // no await first: Chrome only allows it during the click
    assert.ok(e.readers[0].signal);
    await settle();
    b.attrs['data-nfc-replace'] = 'true';
    b.click();
    await settle();
    await e.readers[1].tap(text('old'));
    assert.equal(e.readers[1].writes.length, 1);
});

test('a bound button can lock and read, and does nothing for an unknown action or after unbind', async () => {
    const e = load();
    const b = button({ 'data-nfc-action': 'lock', 'data-nfc-url': LINK });
    e.nfc.bind(b, e.sink);
    b.click(); await settle();
    assert.deepEqual(e.last(), ['waiting', 'lock']);
    b.attrs['data-nfc-action'] = 'read';
    b.click(); await settle();
    assert.deepEqual(e.last(), ['waiting', '']);
    b.attrs['data-nfc-action'] = 'constructor';
    b.click();
    assert.equal(e.readers.length, 2);
    e.nfc.unbind(b);
    assert.equal(b.listeners.size, 0);
    e.nfc.unbind(b);
    e.nfc.bind(null, e.sink);
    e.nfc.unbind(null);
});

test('a page that has gone away does not break the script, and nothing is ever logged', async () => {
    const e = load();
    const gone = { invokeMethodAsync: () => Promise.reject(new Error('disposed')) };
    const goneNow = { invokeMethodAsync: () => { throw new Error('disposed'); } };
    for (const sink of [gone, goneNow]) {
        e.nfc.write(LINK, sink); await settle();
        await e.readers.at(-1).tap(url('https://someone.else/private'));
    }
    assert.deepEqual(e.logged, []);
});

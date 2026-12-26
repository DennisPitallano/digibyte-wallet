// NFC tags for the wallet and DigiPay: write a link and check it, lock a tag, or read one. The only code that uses
// the browser's NDEFReader (Chrome on Android). Contract: specs/047-nfc-tags/contracts/nfc-script.md.
//
// A page gets states through sink.invokeMethodAsync('OnNfcState', state, detail). "ready" is only ever sent after
// the tag was read back and holds exactly the link. Tag content is never logged.
(function () {
    'use strict';

    const WAIT_MS = 60000;
    const MAX_TEXT = 4096;
    const MAX_READ_ERRORS = 3;

    let current = null; // the running session, or null
    const bound = new WeakMap();

    function facts() {
        const canUse = 'NDEFReader' in window && window.isSecureContext === true && window.top === window.self;
        return { canUse, canLock: canUse && 'makeReadOnly' in window.NDEFReader.prototype };
    }

    // https only, plus http://localhost so the sites can be tested on a developer's computer.
    function isTagLink(link) {
        let parsed;
        try { parsed = new URL(link); } catch { return false; }
        if (parsed.username || parsed.password) return false;
        return parsed.protocol === 'https:' || (parsed.protocol === 'http:' && parsed.hostname === 'localhost');
    }

    // ----- Sessions -----

    function send(sink, state, detail = '') {
        // The page may be gone (its .NET reference disposed): nothing to tell, nothing to break.
        try { Promise.resolve(sink.invokeMethodAsync('OnNfcState', state, detail)).catch(() => { }); } catch { }
    }

    function drop(session) {
        if (current === session) current = null;
        window.clearTimeout(session.timer);
        session.abort.abort();
    }

    function end(session, state, detail) {
        if (current !== session) return;
        drop(session);
        send(session.sink, state, detail);
    }

    function watch(session) {
        window.clearTimeout(session.timer);
        session.timer = window.setTimeout(() => end(session, 'stopped'), WAIT_MS);
    }

    function step(session, state, detail) {
        watch(session);
        session.state = state;
        send(session.sink, state, detail);
    }

    async function reasonFor(error) {
        switch (error?.name) {
            case 'NotAllowedError':
                // Also the name for a refused write, so ask whether the permission is the cause.
                try {
                    return (await navigator.permissions.query({ name: 'nfc' })).state === 'granted' ? 'unknown' : 'denied';
                } catch { return 'denied'; }
            case 'NotSupportedError':
            case 'NotReadableError': return 'unavailable';
            case 'NetworkError': return 'moved';
            default: return 'unknown';
        }
    }

    async function fail(session, error) {
        const reason = await reasonFor(error);
        end(session, 'failed', reason);
    }

    // Must reach scan() without waiting for anything: Chrome allows it only during the person's own tap.
    function start(sink, waitingDetail, onTag) {
        if (current) drop(current);
        const session = { sink, abort: new AbortController(), timer: 0, state: 'starting', reader: null, readErrors: 0 };
        current = session;
        try {
            session.reader = new window.NDEFReader();
            session.reader.addEventListener('reading', event => {
                if (current !== session) return;
                session.readErrors = 0;
                onTag(session, event.message?.records ?? []);
            });
            // Fired for a tag type Chrome can't use, but also when contact is lost for a moment. It doesn't say which
            // and keeps looking, so let the person hold the tag there again before giving up.
            session.reader.addEventListener('readingerror', () => {
                if (current !== session || session.state === 'writing' || session.state === 'locking') return;
                if (++session.readErrors >= MAX_READ_ERRORS) return end(session, 'failed', 'unreadable');
                watch(session);
                send(session.sink, 'retry');
            });
            session.reader.scan({ signal: session.abort.signal }).then(
                () => { if (current === session && session.state === 'starting') step(session, 'waiting', waitingDetail); },
                error => fail(session, error));
        } catch (error) {
            fail(session, error);
        }
    }

    // ----- Tag content -----

    function textOf(record) {
        if (!record.data) return '';
        try { return new TextDecoder(record.encoding || 'utf-8').decode(record.data); } catch { return ''; }
    }

    const isBlank = records => records.length === 0 || (records.length === 1 && records[0].recordType === 'empty');
    const holds = (records, link) => records.length === 1 && records[0].recordType === 'url' && textOf(records[0]) === link;

    // ----- What a page can ask for -----

    function write(link, sink, options) {
        if (!isTagLink(link)) return send(sink, 'failed', 'invalid');
        if (!facts().canUse) return send(sink, 'failed', 'unavailable');
        const replace = options?.replace === true;

        start(sink, '', async (session, records) => {
            if (session.state === 'checking') return end(session, holds(records, link) ? 'ready' : 'mismatch');
            // One read is delivered while a write is under way: it is not the check.
            if (session.state === 'writing') return;
            if (holds(records, link)) return end(session, 'ready');
            if (!isBlank(records) && !replace) return end(session, 'occupied');

            step(session, 'writing');
            try {
                await session.reader.write({ records: [{ recordType: 'url', data: link }] }, { signal: session.abort.signal });
            } catch (error) {
                return fail(session, error);
            }
            if (current === session) step(session, 'checking');
        });
    }

    function lock(link, sink) {
        if (!isTagLink(link)) return send(sink, 'failed', 'invalid');
        if (!facts().canLock) return send(sink, 'failed', 'unavailable');

        start(sink, 'lock', async (session, records) => {
            if (session.state === 'locking') return;
            // The browser locks whichever tag is there, for good, so it must be the one that was written.
            if (!holds(records, link)) return end(session, 'failed', 'different');

            step(session, 'locking');
            try {
                await session.reader.makeReadOnly({ signal: session.abort.signal });
            } catch (error) {
                return fail(session, error);
            }
            end(session, 'locked');
        });
    }

    function read(sink) {
        if (!facts().canUse) return send(sink, 'failed', 'unavailable');
        start(sink, '', (session, records) => {
            const record = records.find(r => r.recordType === 'url' || r.recordType === 'text');
            end(session, 'content', record ? textOf(record).slice(0, MAX_TEXT) : '');
        });
    }

    function cancel() {
        if (current) end(current, 'stopped');
    }

    // DigiPay's pages run on the server, too far from the tap for Chrome, so the button starts the work itself.
    function bind(button, sink) {
        if (!button) return;
        unbind(button);
        const onClick = () => {
            const link = button.getAttribute('data-nfc-url');
            switch (button.getAttribute('data-nfc-action')) {
                case 'write': write(link, sink, { replace: button.getAttribute('data-nfc-replace') === 'true' }); break;
                case 'lock': lock(link, sink); break;
                case 'read': read(sink); break;
            }
        };
        bound.set(button, onClick);
        button.addEventListener('click', onClick);
    }

    function unbind(button) {
        const onClick = button && bound.get(button);
        if (!onClick) return;
        button.removeEventListener('click', onClick);
        bound.delete(button);
    }

    // Chrome stops NFC on a hidden page without saying so.
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') cancel(); });

    window.digiNfc = { facts, write, lock, read, bind, unbind, cancel };
})();

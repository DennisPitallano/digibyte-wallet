# Contract: shared tag script

`src/DigiByte.UI/wwwroot/js/nfc.js`, available as `window.digiNfc`. The only code that uses `NDEFReader`.

## Calls

| Call | Result |
|---|---|
| `facts()` | `{ canUse, canLock }`, without asking for permission |
| `write(url, sink, { replace })` | Starts a write and check session |
| `lock(url, sink)` | Waits for a tag, reads it, compares it with `url`, then locks. Any other content: `failed` with `different`, and nothing is locked |
| `read(sink)` | Reads until one tag is accepted or the session stops |
| `bind(button, sink)` | Runs the call named in the button's `data-nfc-action`, with `data-nfc-url` and `data-nfc-replace`, inside the browser's own click event |
| `unbind(button)` / `cancel()` | Removes the listener / stops any session; safe to call at any time |

`sink` is a .NET object reference with `OnNfcState(state, detail)`.

## Rules

- `canUse` needs `NDEFReader`, a secure page and a top-level window. It does not promise that the phone has NFC.
- `write` and `lock` accept only `https://` links, plus `http://localhost` (any port) so the site can be tested on a
  developer's computer. Anything else, including a host that only starts with `localhost`, is refused with `invalid`
  before touching the reader.
- Starting a session cancels the one before it. A late event from an old session is ignored.
- The session stops when the page is hidden, after 60 seconds without a tag, or on `cancel()`.
- `ready` is sent only after a read, made after the write, that holds exactly one record equal to `url`.
- Tag content is never logged.

## States sent to the page

`waiting`, `writing`, `checking`, `retry`, `ready`, `occupied`, `mismatch`, `locking`, `locked`, `stopped`, `failed`, and for
`read`: `content` with the text of the first link or text record, at most 4,096 characters.

| `failed` detail | Meaning | Typical browser cause |
|---|---|---|
| `denied` | Permission refused | `NotAllowedError` with the permission not granted |
| `unavailable` | No NFC, or it is switched off | `NotSupportedError`, `NotReadableError` |
| `moved` | The transfer broke off | `NetworkError` |
| `unreadable` | Three reads in a row failed. The browser doesn't say whether the tag type can't be used or contact was lost | `readingerror` event |
| `different` | `lock` only: the tag does not hold `url`. Nothing was locked | Own check |
| `invalid` | Not a link this script writes | Own check |
| `unknown` | Anything else, including a full or locked tag the browser does not name | Any other error |

`retry` means one read failed and the reader goes on with what it was doing. A good read starts the count of three again.

Detail for `waiting` is `lock` during a lock, otherwise empty. Detail for `occupied` is empty: a stranger's tag
content is not shown.

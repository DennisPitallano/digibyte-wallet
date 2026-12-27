// Opening hours of a listing: { mon: ["09:00-12:00", "13:00-18:00"], ... } in its own time zone (specs/048 data-model).
export const DAYS = ['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'];

const minutes = time => +time.slice(0, 2) * 60 + +time.slice(3, 5);

// Working out the time in a time zone is slow, and thousands of places share a few of them: kept for the minute.
let keptFor = NaN;
const kept = new Map();

/** Weekday (0 = Monday) and minute of the day in a time zone; null for one the browser doesn't know. */
function localTime(timeZone, now) {
    const minute = Math.floor(now / 60_000);
    if (minute !== keptFor) { kept.clear(); keptFor = minute; }
    if (!kept.has(timeZone)) kept.set(timeZone, workOut(timeZone, now));
    return kept.get(timeZone);
}

function workOut(timeZone, now) {
    let parts;
    try { parts = new Intl.DateTimeFormat('en-GB', { timeZone, weekday: 'short', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).formatToParts(now); } catch { return null; }
    const get = type => parts.find(p => p.type === type).value;
    return { day: DAYS.indexOf(get('weekday').toLowerCase()), minute: +get('hour') * 60 + +get('minute') };
}

/** Whether it is open now; null when that isn't known. */
export function isOpen(hours, timeZone, now = new Date()) {
    if (!hours || !timeZone) return null;
    const local = localTime(timeZone, now);
    if (!local) return null;
    const spans = day => (hours[DAYS[(day + 7) % 7]] ?? []).map(span => span.split('-').map(minutes));
    // An end at or before the start is on the next day.
    return spans(local.day).some(([start, end]) => local.minute >= start && (end <= start || local.minute < end))
        || spans(local.day - 1).some(([start, end]) => end <= start && local.minute < end);
}

// Opening hours of a listing: { mon: ["09:00-12:00", "13:00-18:00"], ... } in its own time zone (specs/048 data-model).
export const DAYS = ['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'];

const minutes = time => +time.slice(0, 2) * 60 + +time.slice(3, 5);

/** Weekday (0 = Monday) and minute of the day in a time zone. */
function localTime(timeZone, now) {
    const parts = new Intl.DateTimeFormat('en-GB', { timeZone, weekday: 'short', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).formatToParts(now);
    const get = type => parts.find(p => p.type === type).value;
    return { day: DAYS.indexOf(get('weekday').toLowerCase()), minute: +get('hour') * 60 + +get('minute') };
}

/** Whether it is open now; null when that isn't known. */
export function isOpen(hours, timeZone, now = new Date()) {
    if (!hours || !timeZone) return null;
    let local;
    try { local = localTime(timeZone, now); } catch { return null; }
    const spans = day => (hours[DAYS[(day + 7) % 7]] ?? []).map(span => span.split('-').map(minutes));
    // An end at or before the start is on the next day.
    return spans(local.day).some(([start, end]) => local.minute >= start && (end <= start || local.minute < end))
        || spans(local.day - 1).some(([start, end]) => end <= start && local.minute < end);
}

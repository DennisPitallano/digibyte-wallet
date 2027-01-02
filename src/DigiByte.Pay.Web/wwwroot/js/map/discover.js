// Something to discover on the merchant map (specs/048 US6): the globe that turns until someone does something, "Surprise me",
// and groups and town names that fade towards the edge of the globe, where they would crowd together or hang over it.
import { reducedMotion } from './base-map.js';

/** Degrees a second. */
const SPEED = 3;
/** From here on the edge of the globe is out of sight. */
export const FLAT_ZOOM = 5;
const RADIANS = Math.PI / 180;

/** Any of the places but the last one, unless there is no other. Null when there are none. */
export function surprise(places, last, random = Math.random) {
    const others = places.filter(p => p.id !== last), from = others.length ? others : places;
    return from[Math.floor(random() * from.length)] ?? null;
}

/**
 * Watches for the first touch, scroll, key or typing anywhere on the page, also before there is a map to turn.
 * @param options.except a part of the page where it doesn't count: the button that starts and stops the globe
 * @param options.onStop called once, when it happens
 * Not for `scroll` events: a page also scrolls by itself, and a visitor's scrolling starts with one of these.
 */
export function stillness(target, signal, { except, onStop } = {}) {
    let still = true;
    const end = new AbortController();
    const stop = () => {
        if (!still) return;
        still = false;
        end.abort();
        onStop?.();
    };
    // Of the keys only those that press the button: it keeps the focus afterwards, and any other key still counts.
    const pressing = e => e.type !== 'keydown' || e.key === 'Enter' || e.key === ' ';
    const touched = e => { if (!except?.contains(e.target) || !pressing(e)) stop(); };
    for (const type of ['pointerdown', 'touchstart', 'wheel', 'keydown', 'input', 'click'])
        target.addEventListener(type, touched, { capture: true, passive: true, signal: AbortSignal.any([signal, end.signal]) });
    signal.addEventListener('abort', stop, { once: true });
    return { get still() { return still; }, stop };
}

/**
 * Turns the globe slowly until `rest` is over, at most once around to spare the battery. Frames don't come in a hidden tab, so it
 * pauses there. Its moves carry `turning`, so that they aren't taken for the visitor's.
 */
export function turn(map, rest, { frame = requestAnimationFrame, reduced = reducedMotion } = {}) {
    let before = null, turned = 0;
    const step = now => {
        if (!rest.still) return;
        if (reduced() || turned >= 360) { rest.stop(); return; }
        // After a pause it goes on from where it was.
        const degrees = before === null ? 0 : Math.min(now - before, 100) / 1000 * SPEED;
        before = now;
        turned += degrees;
        const { lng, lat } = map.getCenter();
        map.jumpTo({ center: [lng + degrees, lat] }, { turning: true });
        frame(step);
    };
    frame(step);
}

/**
 * How clearly to show a group: 1, or less close to the edge of the globe, in steps of a tenth.
 * @param centre { lat, lon } in the middle of the globe
 * @param height of the map in pixels: the globe is seen from one and a half times as far away
 */
export function clearness(centre, spot, zoom, height) {
    if (zoom >= FLAT_ZOOM) return 1;
    const { edge, cosine } = seen(centre, spot, zoom, height);
    return Math.round(Math.min(1, Math.max(0.2, (cosine - edge) / (1 - edge) / 0.2)) * 10) / 10;
}

/** The cosine of the angle between a point and the middle of the globe, and that of the edge of what can be seen. */
function seen(centre, spot, zoom, height) {
    const radius = 512 * 2 ** zoom / (2 * Math.PI) / Math.cos(centre.lat * RADIANS);
    const edge = radius / (radius + 1.5 * height);
    const cosine = Math.sin(centre.lat * RADIANS) * Math.sin(spot.lat * RADIANS)
        + Math.cos(centre.lat * RADIANS) * Math.cos(spot.lat * RADIANS) * Math.cos((spot.lon - centre.lon) * RADIANS);
    return { edge, cosine };
}

const groupsOf = (map, source) => map.querySourceFeatures(source, { filter: ['has', 'point_count'] })
    .map(({ properties, geometry: { coordinates: [lon, lat] } }) => ({ id: properties.cluster_id, lat, lon }));

/** The same for a name, which is wider than its place: gone before it would hang over the edge. */
export function nameClearness(centre, spot, zoom, height) {
    if (zoom >= FLAT_ZOOM) return 1;
    const { edge, cosine } = seen(centre, spot, zoom, height);
    if (cosine <= edge) return 0;
    // How far from the middle it is on the screen, as a share of the globe's radius there.
    const out = Math.sqrt(1 - cosine ** 2) / (1 / edge - cosine) * Math.sqrt(1 / edge ** 2 - 1);
    return Math.round(Math.min(1, Math.max(0, (0.92 - out) / 0.1)) * 10) / 10;
}

/**
 * Keeps the groups of a source, or other points, faded near the edge. The layers read it from the feature state `clear`.
 * @param options.spots gives the points in question at a zoom, as [{ id, lat, lon }]
 */
export function fadeAtEdge(map, source, { spots = () => groupsOf(map, source), clearAt = clearness } = {}) {
    const known = new Map();
    let waiting = null;
    const update = () => {
        waiting = null;
        // The flat view has no edge.
        const { lng: lon, lat } = map.getCenter(), zoom = map.getZoom(), { clientHeight } = map.getContainer();
        const set = (id, clear) => {
            if ((known.get(id) ?? 1) === clear) return;
            known.set(id, clear);
            map.setFeatureState({ source, id }, { clear });
        };
        if (zoom >= FLAT_ZOOM || map.getProjection()?.type === 'mercator') for (const id of known.keys()) set(id, 1);
        else for (const spot of spots(zoom)) set(spot.id, clearAt({ lat, lon }, spot, zoom, clientHeight));
    };
    // A few times a second is enough, also while it turns.
    const soon = () => { waiting ??= setTimeout(update, 120); };
    map.on('move', soon);
    map.on('sourcedata', e => { if (e.sourceId === source && e.isSourceLoaded) soon(); });
    map.on('remove', () => clearTimeout(waiting));
}

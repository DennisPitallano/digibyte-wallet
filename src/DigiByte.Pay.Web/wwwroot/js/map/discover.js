// Something to discover on the merchant map (specs/048 US6): the globe that turns until someone does something, "Surprise me",
// and groups that fade towards the edge of the globe, where they would crowd together.
import { reducedMotion } from './base-map.js';

/** Degrees a second. */
const SPEED = 3;
/** From here on the edge of the globe is out of sight. */
const FLAT_ZOOM = 5;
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
    const radius = 512 * 2 ** zoom / (2 * Math.PI) / Math.cos(centre.lat * RADIANS);
    const edge = radius / (radius + 1.5 * height);
    const cosine = Math.sin(centre.lat * RADIANS) * Math.sin(spot.lat * RADIANS)
        + Math.cos(centre.lat * RADIANS) * Math.cos(spot.lat * RADIANS) * Math.cos((spot.lon - centre.lon) * RADIANS);
    return Math.round(Math.min(1, Math.max(0.2, (cosine - edge) / (1 - edge) / 0.2)) * 10) / 10;
}

/** Keeps the groups of a source faded near the edge. The layers read it from the feature state `clear`. */
export function fadeAtEdge(map, source) {
    const known = new Map();
    let waiting = null;
    const update = () => {
        waiting = null;
        // The flat view has no edge.
        const flat = map.getProjection()?.type === 'mercator';
        const { lng: lon, lat } = map.getCenter(), zoom = map.getZoom(), { clientHeight } = map.getContainer();
        for (const { properties, geometry } of map.querySourceFeatures(source, { filter: ['has', 'point_count'] })) {
            const [groupLon, groupLat] = geometry.coordinates, id = properties.cluster_id;
            const clear = flat ? 1 : clearness({ lat, lon }, { lat: groupLat, lon: groupLon }, zoom, clientHeight);
            if ((known.get(id) ?? 1) === clear) continue;
            known.set(id, clear);
            map.setFeatureState({ source, id }, { clear });
        }
    };
    // A few times a second is enough, also while it turns.
    const soon = () => { waiting ??= setTimeout(update, 120); };
    map.on('move', soon);
    map.on('sourcedata', e => { if (e.sourceId === source && e.isSourceLoaded) soon(); });
    map.on('remove', () => clearTimeout(waiting));
}

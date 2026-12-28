// Placing the pin of a listing, and showing where a listing is (specs/048 contracts/ui.md).
import { addArea, createMap, goTo, recolourArea } from './base-map.js';
export { locate } from './here.js';

const PIN = 'M16 1C8 1 2 7 2 15c0 10 14 24 14 24s14-14 14-24C30 7 24 1 16 1z';

function pinElement(movable) {
    const element = document.createElement(movable ? 'button' : 'span');
    if (movable) {
        element.type = 'button';
        element.setAttribute('aria-label', 'Pin. Move it with the arrow keys, with Shift for bigger steps.');
    }
    element.className = 'map-pin';
    element.innerHTML = `<svg viewBox="0 0 32 40" width="32" height="40" aria-hidden="true"><path d="${PIN}"/><circle cx="16" cy="15" r="5"/></svg>`;
    return element;
}

const NOT_DRAWN = { drawn: () => false, show() {}, placeInMiddle() {}, area() {}, dispose() {} };

/** Longitude between 180 west and 180 east, however far the map was turned. */
export const wrap = lon => ((lon + 180) % 360 + 360) % 360 - 180;

/** How far one press of an arrow key moves the pin on the screen, or null for other keys. */
export function step(key, shift) {
    const pixels = shift ? 40 : 4;
    return { ArrowUp: [0, -pixels], ArrowDown: [0, pixels], ArrowLeft: [-pixels, 0], ArrowRight: [pixels, 0] }[key] ?? null;
}

/**
 * The map with a pin that can be moved. Calls `OnPinMoved(lat, lon)` on `owner` when it comes to rest, and `OnMapPartial()` if
 * some of the background couldn't load. `drawn()` is false when this browser can't show the map; the rest then does nothing.
 */
export async function mount(container, owner, { lat = null, lon = null, approx = false } = {}) {
    const placed = lat !== null && lon !== null;
    let destroyed = false;
    const base = await createMap(container, {
        center: placed ? [lon, lat] : undefined, zoom: placed ? (approx ? 14 : 16) : undefined, label: 'Map for placing the pin', streets: true,
        onPartial: () => { if (!destroyed) owner.invokeMethodAsync('OnMapPartial').catch(() => {}); },
        onTheme: () => recolourArea(base.map),
    });
    if (!base) return NOT_DRAWN;
    const { map, library } = base;
    const showArea = addArea(map);
    const element = pinElement(true);
    const marker = new library.Marker({ element, anchor: 'bottom', draggable: true });

    let timer;
    const report = (delay = 0) => {
        clearTimeout(timer);
        timer = setTimeout(() => {
            const at = marker.getLngLat();
            owner.invokeMethodAsync('OnPinMoved', at.lat, wrap(at.lng)).catch(() => {});
        }, delay);
    };
    let shown = false;
    const put = (atLat, atLon) => {
        marker.setLngLat([atLon, atLat]);
        if (!shown) marker.addTo(map);
        shown = true;
    };
    if (placed) put(lat, lon);

    marker.on('dragend', () => report());
    map.on('click', e => { put(e.lngLat.lat, e.lngLat.lng); report(); });
    // The pin's own clicks and keys must not reach the map, which would move the pin or itself.
    element.addEventListener('click', e => e.stopPropagation());
    element.addEventListener('keydown', e => {
        const move = step(e.key, e.shiftKey);
        if (!move) return;
        e.preventDefault();
        e.stopPropagation();
        const point = map.project(marker.getLngLat());
        const next = map.unproject([point.x + move[0], point.y + move[1]]);
        put(Math.max(-85, Math.min(85, next.lat)), next.lng);
        const now = map.project(marker.getLngLat()), size = map.getContainer();
        if (now.x < 20 || now.y < 45 || now.x > size.clientWidth - 20 || now.y > size.clientHeight - 10) map.jumpTo({ center: marker.getLngLat() });
        report(400);
    });

    return {
        drawn: () => true,
        /** Shows a place that was found: moves the map, and the pin too when it is exact enough to be one. */
        show(atLat, atLon, zoom, withPin) {
            if (withPin) put(atLat, atLon);
            goTo(map, atLat, atLon, zoom);
        },
        placeInMiddle() {
            const middle = map.getCenter();
            put(middle.lat, middle.lng);
            report();
            element.focus();
        },
        area(atLat, atLon) { showArea(atLat === null ? null : { lat: atLat, lon: atLon }); },
        dispose() {
            destroyed = true;
            clearTimeout(timer);
            base.dispose();
        },
    };
}

/** A small map that only shows a place: a pin, or the circle of an approximate one. */
export async function mountSpot(container, { lat, lon, approx }) {
    const base = await createMap(container, { center: [lon, lat], zoom: approx ? 13 : 16, label: 'Where this place is', streets: true, onTheme: () => recolourArea(base.map) });
    if (!base) return NOT_DRAWN;
    if (approx) addArea(base.map)({ lat, lon });
    else new base.library.Marker({ element: pinElement(false), anchor: 'bottom' }).setLngLat([lon, lat]).addTo(base.map);
    return { ...NOT_DRAWN, drawn: () => true, dispose: base.dispose };
}

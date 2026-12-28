// The small preview at a pin of the merchant map (specs/048 contracts/ui.md, "Pins"), for a mouse. A finger opens the card at once, and
// the list has the same facts for keyboards and screen readers, so this is hidden from those.
import { buildPreview } from './card.js';

/** Above a pin, or beside or below it where there is no room. */
const OFFSET = {
    center: [0, 0], bottom: [0, -53], 'bottom-left': [0, -53], 'bottom-right': [0, -53], top: [0, 8], 'top-left': [0, 8], 'top-right': [0, 8], left: [22, -26], right: [-22, -26],
};
const AREA_OFFSET = 16;

export function pinPreview(map, library, signal) {
    const hover = window.matchMedia('(hover: hover)');
    let popup = null, shown = '';
    const hide = () => {
        popup?.remove();
        popup = null;
        shown = '';
    };
    map.on('mouseout', hide);
    map.on('click', hide);
    map.on('movestart', e => { if (!e.turning) hide(); });
    window.addEventListener('keydown', e => { if (e.key === 'Escape') hide(); }, { signal });
    return {
        hide,
        /** @param places those at the pointer; none hides it */
        show(places) {
            const key = places.map(p => p.id).join();
            if (key === shown) return;
            hide();
            if (!places.length || !hover.matches) return;
            shown = key;
            const [{ lat, lon, approx }] = places, content = buildPreview(places);
            content.setAttribute('aria-hidden', 'true');
            popup = new library.Popup({ closeButton: false, closeOnClick: false, focusAfterOpen: false, className: 'map-preview', maxWidth: '17rem', offset: approx ? AREA_OFFSET : OFFSET })
                .setLngLat([lon, lat]).setDOMContent(content).addTo(map);
        },
    };
}

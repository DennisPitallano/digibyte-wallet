// The merchant map page (specs/048 contracts/ui.md): ties the map, the list, the search and the card together. Everything a visitor
// does here stays in the browser, except the text of a town search and the place whose card they open.
import { createMap, goTo, addArea, recolourArea, reducedMotion } from './base-map.js';
import { buildCard, countryName, CATEGORIES } from './card.js';
import { isOpen } from './hours.js';
import { addPins, LAST_GROUPED_ZOOM } from './pins.js';
import { searchBox } from './search.js';
import { box, byName, directions, distanceText, linkedId, nearest, rows, searchNames } from './view.js';

const DATA = '/map/data';
const PAGE_OF_ROWS = 50;
/** Further out than this the whole world counts as in view. */
const WORLD_ZOOM = 3;
const SIZES = ['peek', 'half', 'full'];
/** The sheet's height at "peek", as in digipay-map.css (11rem). */
const PEEK = 176;

function make(tag, className, text) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
}

function button(className, text, onClick) {
    const element = make('button', className, text);
    element.type = 'button';
    element.addEventListener('click', onClick);
    return element;
}

export async function mount(root) {
    const part = name => root.querySelector(`[data-map-${name}]`);
    const life = new AbortController(), { signal } = life;
    const on = (target, type, handler) => target.addEventListener(type, handler, { signal });
    const panel = part('panel'), list = part('list'), cardBox = part('card'), input = part('search');

    let places = [], byId = new Map();
    let token = null;      // an operator's, while the map is closed
    let base = null, pins = null, showArea = null;
    let from = null;       // { lat, lon, name }: distances are from here
    let picked = null;     // the places of a group that zooming can't separate
    let limit = PAGE_OF_ROWS;
    let opened = null, me = null;

    const phone = () => window.matchMedia('(max-width: 767px)').matches;
    const say = (text, quiet = false) => {
        const message = part('message');
        message.textContent = text;
        message.classList.toggle('sr-only', quiet);
    };

    async function read(path, options = {}) {
        const headers = { ...options.headers, ...(token && { Authorization: `Bearer ${token}` }) };
        const response = await fetch(DATA + path, { ...options, headers, signal: options.signal ?? signal });
        if (!response.ok) throw Object.assign(new Error(`${response.status}`), { status: response.status });
        return response.json();
    }

    // ----- The sheet on phones -----

    const size = () => panel.dataset.size;
    const handle = part('handle');
    /** How much of the map the sheet covers, in pixels. At "full" the map can't be seen and keeps its place. */
    const covered = () => !phone() ? 0 : size() === 'peek' ? PEEK : panel.parentElement.offsetHeight / 2;
    /** The middle of the map is the middle of what can be seen of it. */
    const makeRoom = () => { if (base && base.map.getPadding().bottom !== covered()) base.map.setPadding({ top: 0, left: 0, right: 0, bottom: covered() }); };
    function resize(to) {
        panel.dataset.size = to;
        if (to !== 'full') makeRoom();
        handle.setAttribute('aria-label', to === 'full' ? 'Make the list smaller' : 'Make the list bigger');
    }
    let drag = null, dragged = false;
    on(handle, 'click', () => {
        if (dragged) { dragged = false; return; }
        resize(SIZES[(SIZES.indexOf(size()) + 1) % SIZES.length]);
    });
    on(handle, 'pointerdown', e => {
        drag = { y: e.clientY, height: panel.offsetHeight };
        dragged = false;
        handle.setPointerCapture(e.pointerId);
    });
    on(handle, 'pointermove', e => {
        if (!drag || Math.abs(e.clientY - drag.y) < 6 && !dragged) return;
        dragged = true;
        panel.style.height = `${drag.height + drag.y - e.clientY}px`;
    });
    for (const type of ['pointerup', 'pointercancel']) on(handle, type, () => {
        if (dragged) {
            const share = panel.offsetHeight / panel.parentElement.offsetHeight;
            resize(share < 0.36 ? 'peek' : share < 0.72 ? 'half' : 'full');
        }
        panel.style.height = '';
        drag = null;
    });

    // ----- The map -----

    /** Shows some points together, no closer than `zoom`. */
    function fit(points, zoom) {
        if (!base) return;
        if (points.length === 1) { goTo(base.map, points[0].lat, points[0].lon, zoom); return; }
        base.map.fitBounds(box(points), {
            maxZoom: zoom, padding: { top: 60, right: 50, bottom: 40, left: 50 }, ...(reducedMotion() ? { duration: 0 } : { maxDuration: 2500 }),
        });
    }

    function bounds() {
        if (!base || base.map.getZoom() < WORLD_ZOOM) return null;
        const b = base.map.getBounds(), { clientWidth, clientHeight } = base.map.getContainer();
        const south = covered() ? base.map.unproject([clientWidth / 2, clientHeight - covered()]).lat : b.getSouth();
        return { west: b.getWest(), south, east: b.getEast(), north: b.getNorth() };
    }

    async function startMap() {
        part('undrawn').hidden = true;
        const made = await createMap(part('canvas'), {
            label: 'Map of places that take DigiByte. The list has the same places.', zoom: phone() ? 0.6 : 1.4,
            onPartial: () => { part('partial').hidden = false; },
            onTheme: () => { pins?.recolour(); if (base) recolourArea(base.map); },
        }).catch(() => null);
        if (signal.aborted) { made?.dispose(); return; }
        if (!made) { part('undrawn').hidden = false; return; }
        const area = addArea(made.map), drawn = await addPins(made.map);
        if (signal.aborted) { made.dispose(); return; }
        [base, pins, showArea] = [made, drawn, area];
        pins.set(places);
        const { map } = base;
        makeRoom();
        on(window, 'resize', makeRoom);
        map.on('moveend', () => { if (!picked && !opened) drawList(); });
        map.on('dragstart', () => { if (picked) { picked = null; drawList(); } });
        map.on('click', async e => {
            const hit = pins.at(e.point);
            if (hit?.ids) choose(hit.ids);
            else if (hit) {
                const { zoom, ids } = await pins.open(hit.group);
                const [lon, lat] = hit.group.geometry.coordinates;
                goTo(map, lat, lon, Math.min(zoom, LAST_GROUPED_ZOOM + 1));
                if (zoom > LAST_GROUPED_ZOOM) choose(ids);
            }
        });
        map.on('mousemove', e => { map.getCanvas().style.cursor = pins.at(e.point) ? 'pointer' : ''; });
        drawList();
    }
    on(part('reload'), 'click', () => { part('partial').hidden = true; base?.load(); });

    // ----- The list -----

    function choose(ids) {
        if (ids.length === 1) { openCard(ids[0]); return; }
        picked = ids.map(id => byId.get(id)).filter(Boolean);
        closeCard(false);
        if (phone() && size() === 'peek') resize('half');
        drawList();
        part('rows').querySelector('button')?.focus({ preventScroll: true });
    }

    function row({ place, km }) {
        const item = make('li'), open = isOpen(place.hours, place.tz);
        const go = button('map-row', undefined, () => openCard(place.id));
        go.dataset.id = place.id;
        const facts = [CATEGORIES[place.cat] ?? CATEGORIES.other, countryName(place.cc), open === null ? '' : open ? 'Open now' : 'Closed now', place.approx ? 'Area only' : ''];
        go.append(make('strong', '', place.name), make('span', '', facts.filter(Boolean).join(' · ')));
        if (km !== undefined) go.append(make('span', 'map-row-far', distanceText(km, place.approx)));
        item.append(go);
        return item;
    }

    const rowOf = id => [...part('rows').querySelectorAll('button')].find(b => b.dataset.id === id);

    function drawList() {
        // The map may be ready, or move, while there is no list to show: a message stands there then.
        if (root.dataset.mapState !== 'ready') return;
        const shown = picked ? rows(picked, null, from) : rows(places, bounds(), from);
        const title = part('title'), hint = part('hint'), count = shown.length.toLocaleString('en');
        const many = shown.length === 1 ? 'place' : 'places';
        const text = !places.length ? 'No places are on the map yet'
            : picked ? `${count} ${many} here`
            : !shown.length ? 'No places in this part of the map'
            : shown.length === places.length ? `All ${count} ${many}` : `${count} ${many} in this part of the map`;
        // Only when it changes, so it isn't read out again.
        const heading = from && shown.length ? `${text}, closest to ${from.name} first` : text;
        if (title.textContent !== heading) title.textContent = heading;

        hint.replaceChildren();
        if (!places.length) {
            const link = make('a', 'btn-primary', 'Put your store on the map');
            link.href = '/merchant/map';
            hint.append(make('p', '', 'Do you take DigiByte? Be the first.'), link);
        } else if (picked) {
            hint.append(button('btn-ghost btn-sm', 'Show the other places too', () => { picked = null; drawList(); title.focus(); }));
        } else if (!shown.length) {
            const middle = base.map.getCenter();
            const [closest] = nearest(places, from ?? { lat: middle.lat, lon: middle.lng });
            hint.append(button('btn-secondary', `Go to the closest: ${closest.place.name}, ${distanceText(closest.km, closest.place.approx)} away`, () => openCard(closest.place.id)));
        }
        const more = shown.length > limit
            ? [make('li')] : [];
        more[0]?.append(button('btn-ghost map-more', `Show ${Math.min(PAGE_OF_ROWS, shown.length - limit)} more`, () => {
            const next = limit;
            limit += PAGE_OF_ROWS;
            drawList();
            part('rows').children[next]?.querySelector('button')?.focus();
        }));
        // The map may come to rest while someone is on a row: they stay there.
        const focused = part('rows').contains(document.activeElement) ? document.activeElement.dataset.id : null;
        part('rows').replaceChildren(...shown.slice(0, limit).map(row), ...more);
        if (focused) (rowOf(focused) ?? title).focus({ preventScroll: true });
    }

    // ----- The card -----

    function drawCard(place, note) {
        const card = buildCard(place);
        const go = make('section', 'map-card-go');
        go.append(make('h4', '', 'Directions'));
        const links = make('ul');
        for (const { name, href } of directions(place)) {
            const link = make('a', 'btn-secondary btn-sm', name);
            Object.assign(link, { href, target: '_blank', rel: 'noopener noreferrer' });
            link.append(make('span', 'sr-only', ' (opens in a new tab)'));
            const item = make('li');
            item.append(link);
            links.append(item);
        }
        go.append(links);
        if (place.approx) go.append(make('p', 'map-card-muted', 'Goes to the area, not the exact address.'));
        if (place.payUrl) {
            const pay = make('a', 'btn-primary', 'Pay this store');
            pay.href = place.payUrl;
            go.append(pay);
        }
        if (note) go.append(make('p', 'map-card-muted', note));
        card.querySelector('.map-card-note').before(go);
        cardBox.querySelector('.map-card')?.remove();
        cardBox.append(card);
    }

    async function openCard(id) {
        const place = byId.get(id);
        if (!place) return;
        opened = id;
        list.hidden = true;
        cardBox.hidden = false;
        const back = button('btn-ghost btn-sm', 'Back to the list', () => closeCard());
        back.dataset.mapBack = '';
        cardBox.replaceChildren(back);
        drawCard(place);
        if (phone() && size() !== 'half') resize('half');
        part('body').scrollTop = 0;
        back.focus({ preventScroll: true });
        if (base) {
            pins.choose(place);
            showArea(place.approx ? place : null);
            goTo(base.map, place.lat, place.lon, Math.max(base.map.getZoom(), 12));
        }
        try {
            const whole = await read(`/listings/${encodeURIComponent(id)}`);
            if (opened === id) drawCard(whole);
        } catch (e) {
            if (opened !== id || signal.aborted) return;
            if (e.status === 404) { closeCard(); say('This place is no longer on the map.'); }
            else drawCard(place, "The address and details couldn't be loaded. Go back and open it again to retry.");
        }
    }

    function closeCard(focus = true) {
        if (!opened) return;
        const id = opened;
        opened = null;
        cardBox.hidden = true;
        cardBox.replaceChildren();
        list.hidden = false;
        pins?.choose(null);
        showArea?.(null);
        drawList();
        if (!focus) return;
        (rowOf(id) ?? part('title')).focus();
    }
    on(cardBox, 'keydown', e => { if (e.key === 'Escape') closeCard(); });

    // ----- Going somewhere -----

    /** Distances from a point, and a view of it with what is close by. */
    function goNear(spot, { zoom = 11, within = 50, atLeast = 0 } = {}) {
        from = spot;
        picked = null;
        limit = PAGE_OF_ROWS;
        closeCard(false);
        const close = nearest(places, spot).filter((p, i) => i < atLeast || (i < 5 && p.km <= within)).map(p => p.place);
        if (phone() && size() !== 'half') resize('half');
        fit([spot, ...close], zoom);
        drawList();
    }

    searchBox(input, part('options'), {
        signal, say,
        names: text => searchNames(places, text),
        towns: (q, abort) => read('/places', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ q }), signal: abort }),
        cleared: () => { if (from && !from.me) { from = null; drawList(); } },
        choose({ place, town }) {
            say('');
            if (place) { picked = null; openCard(place.id); }
            // A country is shown as a whole, a town with the places around it.
            else goNear({ lat: town.lat, lon: town.lon, name: town.name }, town.tz ? {} : { zoom: 4, within: 0 });
        },
    });
    on(input, 'focus', () => { if (phone()) resize('full'); });

    // The position is used here and sent nowhere (FR-003).
    on(part('near'), 'click', () => {
        const failed = () => {
            say("Your location isn't available. Search for a town instead.");
            input.focus();
        };
        if (!navigator.geolocation) { failed(); return; }
        say('Finding where you are…');
        navigator.geolocation.getCurrentPosition(({ coords }) => {
            if (signal.aborted) return;
            say('');
            me = { lat: coords.latitude, lon: coords.longitude };
            pins?.me(me);
            goNear({ ...me, name: 'you', me: true }, { atLeast: 3 });
        }, () => { if (!signal.aborted) failed(); }, { maximumAge: 60_000, timeout: 15_000 });
    });

    // ----- Starting -----

    const state = value => { root.dataset.mapState = value; };
    const openLinked = () => {
        const id = linkedId(location.hash);
        if (!id) return;
        if (byId.has(id)) openCard(id);
        else say('This place is no longer on the map.');
    };

    async function load() {
        const data = await read('/listings');
        places = byName(data.items);
        byId = new Map(places.map(p => [p.id, p]));
        part('counts').textContent = !places.length ? ''
            : `${data.stores.toLocaleString('en')} ${data.stores === 1 ? 'place' : 'places'} in ${data.countries.toLocaleString('en')} ${data.countries === 1 ? 'country' : 'countries'}`;
        pins?.set(places);
        if (me) pins?.me(me);
        state('ready');
        drawList();
        openLinked();
    }

    async function start() {
        const drawing = base ? null : startMap();
        try {
            await load();
        } catch (e) {
            if (signal.aborted) return;
            if (e.status === 404) { await closed(); return; }
            state('failed');
            part('title').textContent = "The places couldn't be loaded";
            const retry = button('btn-primary', 'Try again', () => { state('loading'); part('title').textContent = 'Loading places'; part('hint').replaceChildren(); start(); });
            part('hint').replaceChildren(make('p', '', 'Check your connection and try again.'), retry);
            part('rows').replaceChildren();
        }
        await drawing;
        if (opened && base) {
            const place = byId.get(opened);
            pins.choose(place);
            showArea(place.approx ? place : null);
            goTo(base.map, place.lat, place.lon, 12);
        }
    }

    /** The map is closed. Someone signed in may be an operator, who can see it; the API decides (research R3). */
    async function closed() {
        part('shell').hidden = true;
        part('closed').hidden = false;
        state('closed');
        const stored = token ? null : localStorage.getItem('digipay-token');
        token = null;
        if (!stored) return;
        const allowed = await fetch(`${DATA}/listings`, { headers: { Authorization: `Bearer ${stored}` }, signal }).then(r => r.ok, () => false);
        if (!allowed || signal.aborted) return;
        token = stored;
        part('closed').hidden = true;
        part('shell').hidden = false;
        part('operator').hidden = false;
        state('loading');
        await start();
    }

    on(window, 'hashchange', openLinked);
    if (root.dataset.mapState === 'closed') closed();
    else {
        part('title').textContent = 'Loading places';
        start();
    }
    return {
        dispose() {
            life.abort();
            base?.dispose();
        },
    };
}

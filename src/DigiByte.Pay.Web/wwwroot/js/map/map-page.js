// The merchant map page (specs/048 contracts/ui.md): ties the map, the list, the search and the card together. Everything a visitor
// does here stays in the browser, except the text of a town search and the place whose card they open.
import { createMap, goTo, addArea, recolourArea, reducedMotion } from './base-map.js';
import { addCallouts, countries, facing } from './callouts.js';
import { buildCard, countryName, flag, inCountry, CATEGORIES, coins, tile } from './card.js';
import { zoomFor } from './earth.js';
import { stillness, surprise, turn } from './discover.js';
import { FILTERS, idOf, isView, matching, offered, readAt, readLink, writeAt, writeLink } from './filters.js';
import { COUNTRIES_UNTIL, legend } from './flat.js';
import { isOpen } from './hours.js';
import { addPins, LAST_GROUPED_ZOOM } from './pins.js';
import { STREETS_FROM } from './streets.js';
import { pinPreview } from './preview.js';
import { reportDialog } from './report-dialog.js';
import { searchBox } from './search.js';
import { suggestDialog } from './suggest-dialog.js';
import { box, byName, directions, distanceText, highlights, nearest, rows, searchNames, streetView } from './view.js';

const DATA = '/map/data';
const PAGE_OF_ROWS = 50;
/** With more places than this, the list of the whole world opens with a few of them and the countries. */
const SHORT_LIST = 12;
/** With fewer places "Surprise me" is no surprise. */
const SURPRISE_FROM = 4;
/** Further out than this the whole world counts as in view. */
const WORLD_ZOOM = 3;
const SIZES = ['peek', 'half', 'full'];
/** The sheet's height at "peek", as in digipay-map.css (11rem). */
const PEEK = 176;
/** Where the globe opens, unless there is nothing to see from there. */
const OPENING = { lat: 25, lon: 10 };
/** How long the map takes to fade when the view changes, in milliseconds, as in digipay-map.css. */
const FADE = 180;
/** How long "Surprise me" flies, in milliseconds. */
const FLIGHT = 3500;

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
    let filters = new Set(), shown = places;   // what is on, and the places that fit
    let token = null;      // an operator's, while the map is closed
    let base = null, pins = null, showArea = null, callouts = null;
    let from = null;       // { lat, lon, name }: distances are from here
    let picked = null;     // the places of a group that zooming can't separate, or of a country (then with its `name`)
    let starters = [];     // the few places the list of the whole world opens with
    let brief = false, whole = false;   // whether it shows only those, and whether someone asked for all of them
    let front = OPENING;   // where the globe opens with the places there are
    let pointed = null;    // the place someone points at in the list
    let limit = PAGE_OF_ROWS;
    let opened = null, me = null;
    // Where the map is, for a link; null while it is where it started, or where "Near me" put it (FR-009).
    let at = null, atMe = false, moved = false;
    // While the view is the one "Near me" chose, streets would tell another company where the visitor is.
    let aroundMe = false;
    const WHY_NO_STREETS = 'Move the map to see streets. Until then your position stays in this browser.';
    const play = part('play');
    let rest = stillness(window, signal, { except: play, onStop: () => showPlay() });
    let turning = false;
    let flat = false;      // the flat view of whole countries instead of the globe
    let surprised = null;  // the last one "Surprise me" went to

    const narrow = window.matchMedia('(max-width: 767px)'), phone = () => narrow.matches;
    const json = (body, signal) => ({ method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal });
    const towns = (q, abort) => read('/places', json({ q }, abort));
    const say = (text, quiet = false) => {
        const message = part('message');
        message.textContent = text;
        message.classList.toggle('sr-only', quiet);
        part('offer').hidden = true;
    };
    /** Something to do about the message above it. */
    function offer(text, go) {
        part('offer').replaceChildren(button('btn-secondary btn-sm', text, go));
        part('offer').hidden = false;
        if (phone() && size() === 'peek') resize('half');
    }

    async function read(path, options = {}) {
        const headers = { ...options.headers, ...(token && { Authorization: `Bearer ${token}` }) };
        const response = await fetch(DATA + path, { ...options, headers, signal: options.signal ?? signal });
        if (!response.ok) throw Object.assign(new Error(`${response.status}`), { status: response.status, body: await response.json().catch(() => null) });
        return response.status === 201 ? null : response.json();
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

    function holdStreets() {
        base?.streets.hold(aroundMe);
        if (aroundMe && base?.map.getZoom() >= STREETS_FROM) say(WHY_NO_STREETS);
        else if (part('message').textContent === WHY_NO_STREETS) say('');
    }

    /** Shows some points together, no closer than `zoom`. */
    function fit(points, zoom) {
        if (!base) return;
        if (points.length === 1) { goTo(base.map, points[0].lat, points[0].lon, zoom); return; }
        base.map.fitBounds(box(points), { ...AROUND, maxZoom: zoom, ...(reducedMotion() ? { duration: 0 } : { maxDuration: 2500 }) });
    }
    const AROUND = { padding: { top: 60, right: 50, bottom: 40, left: 50 } };
    /** Whether the map still counts as showing the whole world when it shows these together, as with a large country on a phone. */
    const staysFar = points => points.length > 1 && (base.map.cameraForBounds(box(points), AROUND)?.zoom ?? 0) < WORLD_ZOOM;

    function bounds() {
        if (!base || base.map.getZoom() < WORLD_ZOOM) return null;
        const b = base.map.getBounds(), { clientWidth, clientHeight } = base.map.getContainer();
        const south = covered() ? base.map.unproject([clientWidth / 2, clientHeight - covered()]).lat : b.getSouth();
        return { west: b.getWest(), south, east: b.getEast(), north: b.getNorth() };
    }

    /** The zoom at which the whole globe fits in what can be seen of the map, with its ring around it. */
    function wholeGlobe(lat = front.lat) {
        const { clientWidth, clientHeight } = part('canvas');
        return Math.min(2.4, Math.max(0.5, zoomFor(0.37 * Math.min(clientWidth, clientHeight - covered()), lat, clientHeight)));
    }

    /** The zoom at which the flat view shows the whole world from west to east; a phone shows half of it. */
    const wholeWorld = () => Math.max(0.5, Math.min(WORLD_ZOOM - 0.2, Math.log2(part('canvas').clientWidth / 512)));

    /** The middle of the flat view of the world. Only a phone, which shows half of it, goes to where the places are. */
    const flatMiddle = () => [phone() ? front.lon : OPENING.lon, OPENING.lat];
    const opening = () => flat ? { center: flatMiddle(), zoom: wholeWorld() } : { center: [front.lon, front.lat], zoom: wholeGlobe() };

    const showPlaces = () => {
        pins?.set(shown);
        const found = countries(shown);
        drawCountries(found);
        if (!base) return;
        callouts?.set(found);
        base.countries.count(new Map(found.map(c => [c.cc, c.count])));
    };

    /** Goes to the places of a country. The list follows the map, or shows them itself when the map can't. */
    function showCountry(members) {
        [moved, atMe, aroundMe] = [true, false, false];
        picked = base && !staysFar(members) ? null : Object.assign([...members], { name: countryName(members[0].cc) });
        closeCard(false);
        say('');
        if (base) { holdStreets(); fit(members, 11); }
        drawList();
    }

    /** The same countries as the cards on the map, for everyone: by keyboard, by screen reader and without a map. */
    function drawCountries(found) {
        const all = part('countries'), open = found.length > 1;
        all.hidden = !open;
        all.querySelector('summary').textContent = `Countries (${found.length})`;
        const focused = all.contains(document.activeElement) ? document.activeElement.dataset.cc : null;
        all.querySelector('ul').replaceChildren(...found.map(({ cc, count, members }) => {
            const item = make('li'), go = button('map-country', undefined, () => { all.open = false; showCountry(members); part('title').focus(); });
            go.dataset.cc = cc;
            go.append(flag(cc), make('span', '', countryName(cc)), make('span', 'map-country-count', `${count.toLocaleString('en')} ${count === 1 ? 'place' : 'places'}`));
            item.append(go);
            return item;
        }));
        if (focused) (all.querySelector(`[data-cc="${focused}"]`) ?? part('title')).focus({ preventScroll: true });
    }

    /** The button that stops the globe and lets it turn again; only while there is a whole globe. */
    function showPlay() {
        turning &&= rest.still;
        play.hidden = !base || flat || base.map.getZoom() >= WORLD_ZOOM;
        const label = turning ? 'Stop the globe' : 'Turn the globe';
        if (play.getAttribute('aria-label') === label) return;
        play.setAttribute('aria-label', label);
        play.title = label;
        play.dataset.turning = turning;
    }
    /** @param asked whether the visitor pressed the button, which goes before the device's setting for less motion */
    function startTurning(asked) {
        turning = true;
        if (asked) {
            rest.stop();
            turning = true;
            rest = stillness(window, signal, { except: play, onStop: () => showPlay() });
        }
        turn(base.map, rest, asked ? { reduced: () => false } : {});
        showPlay();
    }
    on(play, 'click', () => { if (turning) rest.stop(); else startTurning(true); });

    const views = part('views');
    /** Shows the globe or the flat view. From further out than one country, all of the world again. */
    function setFlat(value, whole = true) {
        flat = value;
        markView(flat);
        showPlay();
        part('legend').hidden = !flat || !base;
        if (!base) return;
        const there = base.setFlat(flat), { map } = base;
        if (whole && map.getZoom() < WORLD_ZOOM) {
            // Back to the globe where the flat view was moved to, or as it opens.
            const middle = map.getCenter().wrap(), [lon, lat] = flatMiddle();
            const untouched = Math.abs(middle.lng - lon) < 1 && Math.abs(middle.lat - lat) < 1;
            map.jumpTo(flat || untouched ? opening() : { center: middle, zoom: wholeGlobe(middle.lat) });
        }
        // So that what hangs on the map's moves follows, also when it didn't.
        map.fire('move');
        showLegend();
        return there;
    }
    const markView = wanted => { for (const choice of views.children) choice.setAttribute('aria-pressed', String((choice.dataset.view === 'flat') === wanted)); };
    const wait = time => new Promise(done => setTimeout(done, time));
    let change = 0;
    /** Changes the view behind a short fade, which also hides that the countries still have to arrive. */
    async function fadeTo(value) {
        const mine = ++change, canvas = part('canvas');
        markView(value);
        if (base && !reducedMotion()) {
            canvas.classList.add('is-changing');
            await wait(FADE);
            // Pressed again meanwhile, or gone.
            if (mine !== change || signal.aborted) return;
        }
        const there = value === flat ? null : setFlat(value);
        keep();
        await Promise.race([there, wait(800)]);
        if (mine === change) canvas.classList.remove('is-changing');
    }
    /** The colours are only there while the whole world is. */
    const showLegend = () => { part('legend').hidden = !flat || base.map.getZoom() >= COUNTRIES_UNTIL; };
    part('legend').append(...legend().map((text, i) => {
        const item = make('li', '', text);
        item.dataset.step = i;
        return item;
    }));
    on(views, 'click', e => {
        const choice = e.target.closest('[data-view]');
        if (!choice) return;
        rest.stop();
        say('');
        fadeTo(choice.dataset.view === 'flat');
    });

    async function startMap() {
        part('undrawn').hidden = true;
        const first = front, start = opening();
        const made = await createMap(part('canvas'), {
            label: 'Map of places that take DigiByte. The list has the same places.', zoom: at?.zoom ?? start.zoom, center: at ? [at.lon, at.lat] : start.center,
            streets: true, photo: true,
            onPartial: () => { part('partial').hidden = false; },
            onTheme: () => { pins?.recolour(); if (base) recolourArea(base.map); },
        }).catch(() => null);
        if (signal.aborted) { made?.dispose(); return; }
        if (!made) { part('undrawn').hidden = false; return; }
        const area = addArea(made.map), drawn = addPins(made.map, made.tint);
        [base, pins, showArea] = [made, drawn, area];
        const { map } = base;
        makeRoom();
        callouts = addCallouts(map, {
            flat: () => flat,
            // Clear of the buttons on the map. A phone has room for one card, and in the flat view for the legend only.
            room: () => phone() ? flat ? null : { one: true, top: 64, right: 8, bottom: map.getPadding().bottom + 8, left: 8 } : { top: 64, right: 16, bottom: flat ? 64 : 40, left: 16 },
            onPoint: () => rest.stop(),
            onChoose: showCountry,
        });
        setFlat(flat, false);
        // The places arrived while the map was being made.
        if (front !== first && !moved && !opened) map.jumpTo(opening());
        map.on('zoom', () => { showLegend(); showPlay(); });
        showPlaces();
        on(window, 'resize', makeRoom);
        base.streets.hold(aroundMe);
        map.on('moveend', e => {
            if (e.turning) return;
            holdStreets();
            if (e.originalEvent) moved = true;
            if (moved && !atMe) {
                const { lng: lon, lat } = map.getCenter().wrap();
                at = { lat, lon, zoom: map.getZoom() };
                keep();
            }
            // Someone moves on from a country.
            if (picked?.name && e.originalEvent) picked = null;
            if (!picked && !opened) drawList();
        });
        // Zooming in on where "Near me" put the map would still give away where that is; moving away from it is a choice.
        const away = () => { moved = true; atMe = aroundMe = false; holdStreets(); };
        map.on('dragstart', () => { away(); if (picked) { picked = null; drawList(); } });
        on(map.getCanvas(), 'keydown', e => { if (e.key.startsWith('Arrow')) away(); });
        map.on('click', async e => {
            const hit = pins.at(e.point);
            if (hit?.ids) choose(hit.ids);
            else if (hit) {
                const { zoom, ids } = await pins.open(hit.group);
                const [lon, lat] = hit.group.geometry.coordinates;
                [moved, aroundMe] = [true, false];
                goTo(map, lat, lon, Math.min(zoom, LAST_GROUPED_ZOOM + 1));
                if (zoom > LAST_GROUPED_ZOOM) choose(ids);
            } else {
                const cc = base.countries.at(e.point);
                if (!cc) return;
                say('');
                const members = shown.filter(p => p.cc === cc);
                if (members.length) showCountry(members);
                else {
                    say(`No ${filters.size ? 'matching ' : ''}places ${inCountry(cc)} yet.`);
                    if (!filters.size) offer('Be the first to add one', () => { say(''); suggest.open(cc); });
                }
            }
        });
        const preview = pinPreview(map, base.library, signal);
        map.on('mousemove', e => {
            const hit = pins.at(e.point);
            map.getCanvas().style.cursor = hit || base.countries.at(e.point) ? 'pointer' : '';
            // Not for the one whose card is open.
            const here = map.isMoving() ? [] : (hit?.ids ?? []).filter(id => id !== opened).map(id => byId.get(id)).filter(Boolean);
            // Someone looks at this one, so it mustn't turn away.
            if (here.length) rest.stop();
            preview.show(here);
            markRows(here);
        });
        map.on('mouseout', () => markRows([]));
        drawList();
        // Only the opening view turns, not one that a link or a reload asked for.
        if (!moved && !opened && !flat && rest.still && !reducedMotion()) startTurning(false);
        else showPlay();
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

    /** @param under the heading it stands under, which needn't be said again */
    function row({ place, km }, under) {
        const item = make('li'), open = isOpen(place.hours, place.tz);
        const go = button('map-row', undefined, () => openCard(place.id));
        go.dataset.id = place.id;
        const facts = [place.new && under !== 'New' ? make('b', 'is-new', 'New') : '', place.kind === 'place' ? 'Community place' : '', CATEGORIES[place.cat] ?? CATEGORIES.other, countryName(place.cc), open === null ? '' : open ? make('b', 'is-open', 'Open now') : 'Closed now', place.approx ? 'Area only' : ''];
        const words = make('span', 'map-row-facts');
        words.append(...facts.filter(Boolean).flatMap((fact, i) => i ? [' · ', fact] : [fact]));
        // Spaces, so that the parts aren't read out as one word.
        go.append(tile(place), make('strong', '', place.name), ' ', words, ' ', coins(place));
        if (km !== undefined) go.append(' ', make('span', 'map-row-far', distanceText(km, place.approx)));
        item.append(go);
        return item;
    }

    const rowOf = id => [...list.querySelectorAll('.map-row')].find(b => b.dataset.id === id);

    /** Shows on the map which place someone points at in the list. */
    function point(id) {
        if (id === pointed) return;
        pointed = id;
        pins?.point(byId.get(id) ?? null);
    }
    const idAt = target => target.closest?.('.map-row')?.dataset.id ?? null;
    // A finger opens the place at once.
    on(list, 'pointerover', e => { if (e.pointerType !== 'touch') point(idAt(e.target)); });
    on(list, 'pointerleave', () => point(idAt(document.activeElement)));
    on(list, 'focusin', e => point(e.target.matches(':focus-visible') ? idAt(e.target) : null));
    on(list, 'focusout', () => point(null));

    /** And the other way round: the rows of the places someone points at on the map. */
    let marked = '';
    function markRows(here) {
        const key = here.map(p => p.id).join();
        if (key === marked) return;
        marked = key;
        list.querySelectorAll('.map-row.is-pointed').forEach(r => r.classList.remove('is-pointed'));
        const found = here.map(p => rowOf(p.id)).filter(Boolean);
        for (const one of found) one.classList.add('is-pointed');
        found[0]?.scrollIntoView({ block: 'nearest', behavior: reducedMotion() ? 'auto' : 'smooth' });
    }

    /** The start of a long list of the whole world: a few places, then the countries. */
    function drawStarters() {
        part('starters').replaceChildren(...!brief ? [] : starters.map(({ title, places: some }) => {
            const group = make('section'), ul = make('ul', 'map-list');
            ul.append(...some.map(place => row({ place }, title)));
            group.append(make('h3', 'map-list-part', title), ul);
            return group;
        }));
    }

    function drawList() {
        // The map may be ready, or move, while there is no list to show: a message stands there then.
        if (root.dataset.mapState !== 'ready') return;
        const all = part('countries'), area = bounds();
        const far = !picked && !area && !from && !filters.size && shown.length > SHORT_LIST && !all.hidden;
        whole &&= far;
        if (brief !== (far && !whole)) {
            brief = !brief;
            all.open = brief;
        }
        const listed = picked ? rows(picked, null, from) : rows(shown, area, from);
        const title = part('title'), hint = part('hint'), count = listed.length.toLocaleString('en');
        const many = `${filters.size && !picked ? 'matching ' : ''}${listed.length === 1 ? 'place' : 'places'}`;
        const text = !places.length ? 'No places are on the map yet'
            : picked?.name ? `${picked.name}: ${count} ${many}`
            : picked ? `${count} ${many} here`
            : !shown.length ? 'No places match'
            : !listed.length ? `No ${filters.size ? 'matching ' : ''}places in this part of the map`
            : listed.length === shown.length ? `${listed.length === 1 ? '' : 'All '}${count} ${many}` : `${count} ${many} in this part of the map`;
        // Only when it changes, so it isn't read out again.
        const heading = from && listed.length ? `${text}, closest to ${from.name} first` : text;
        if (title.textContent !== heading) title.textContent = heading;

        hint.replaceChildren();
        if (!places.length) {
            const link = make('a', 'btn-primary', 'Put your store on the map');
            link.href = '/merchant/map';
            hint.append(make('p', '', 'Do you take DigiByte? Be the first.'), link);
        } else if (picked) {
            hint.append(button('btn-ghost btn-sm', 'Show the other places too', () => { picked = null; drawList(); title.focus(); }));
        } else if (shown.length && !listed.length) {
            const middle = base.map.getCenter();
            const [closest] = nearest(shown, from ?? { lat: middle.lat, lon: middle.lng });
            hint.append(button('btn-secondary', `Go to the closest: ${closest.place.name}, ${distanceText(closest.km, closest.place.approx)} away`, () => openCard(closest.place.id)));
        }
        if (places.length && !listed.length && filters.size) hint.append(button('btn-secondary', 'Clear the filters', () => clearFilters()));
        const more = brief || listed.length > limit ? [make('li')] : [];
        if (brief) more[0].append(button('btn-secondary map-more', `Show all ${count} places`, () => {
            whole = true;
            drawList();
            part('rows').querySelector('button')?.focus();
        }));
        else more[0]?.append(button('btn-ghost map-more', `Show ${Math.min(PAGE_OF_ROWS, listed.length - limit)} more`, () => {
            const next = limit;
            limit += PAGE_OF_ROWS;
            drawList();
            part('rows').children[next]?.querySelector('button')?.focus();
        }));
        // The map may come to rest while someone is on a row: they stay there.
        const focused = list.contains(document.activeElement) ? idAt(document.activeElement) : null;
        point(null);
        marked = '';
        drawStarters();
        part('rows').replaceChildren(...brief ? [] : listed.slice(0, limit).map(one => row(one)), ...more);
        if (focused) (rowOf(focused) ?? title).focus({ preventScroll: true });
    }

    /** While the map is nearly empty, adding a place is what it needs most. Without any place the list itself asks for the first. */
    function drawInvite() {
        const big = places.length > 0 && places.length <= SHORT_LIST, box = part('invite');
        box.classList.toggle('is-big', big);
        box.querySelector('.map-invite-title').textContent = big ? 'Know a place that takes DigiByte?' : 'Missing a place?';
        part('suggest-open').className = big ? 'btn-primary' : 'btn-ghost btn-sm';
        box.querySelector('a').className = big ? 'btn-secondary' : 'btn-ghost btn-sm';
    }

    // ----- Filters -----

    const chips = part('filters');
    function drawFilters() {
        const wanted = new Set(offered(places, filters).map(idOf));
        if (!chips.children.length) {
            chips.append(...FILTERS.map(filter => {
                const chip = button('map-chip', filter.label, () => {
                    const next = new Set(filters);
                    if (!next.delete(idOf(filter))) next.add(idOf(filter));
                    setFilters(next);
                    // What is on comes first when they are in one row to swipe.
                    if (next.has(idOf(filter))) chips.scrollLeft = 0;
                });
                chip.dataset.filter = idOf(filter);
                return chip;
            }), button('map-chip map-chip-clear', 'Clear all', () => clearFilters()));
        }
        for (const chip of chips.children) {
            const id = chip.dataset.filter;
            chip.hidden = id ? !wanted.has(id) : !filters.size;
            if (id) chip.setAttribute('aria-pressed', String(filters.has(id)));
        }
        chips.hidden = !wanted.size;
    }

    /** Works out which places fit and shows them on the map and in the list. */
    function filter() {
        const before = shown;
        shown = matching(places, filters);
        if (shown.length !== before.length || shown.some((p, i) => p !== before[i])) showPlaces();
    }

    function setFilters(next) {
        filters = next;
        picked = null;
        limit = PAGE_OF_ROWS;
        say('');
        filter();
        drawFilters();
        drawList();
        keep();
    }

    function clearFilters() {
        setFilters(new Set());
        // The button is gone now.
        part('title').focus();
    }

    // Places open and close while the page is on screen.
    const clock = setInterval(() => {
        if (root.dataset.mapState !== 'ready' || opened || picked) return;
        if (filters.has('open=1')) filter();
        drawList();
    }, 60_000);
    signal.addEventListener('abort', () => clearInterval(clock));

    // ----- The link to a view -----

    /** What was searched for, unless the list has since gone to "you". */
    const searched = () => from?.me ? '' : input.value.trim();

    /**
     * Keeps the view in the address, so it survives a reload. The position isn't put there: blazor.web.js may send the
     * address to DigiPay. It is kept with the browser's history entry instead.
     */
    function keep() {
        // The map may still move while another page is on its way.
        if (root.dataset.mapState !== 'ready' || !root.isConnected || !/^\/map\/?$/i.test(location.pathname)) return;
        const link = writeLink({ q: searched(), on: filters, flat, id: opened });
        // Some browsers refuse too many changes in a short time.
        try { history.replaceState({ ...history.state, digipayMapAt: at ? writeAt(at) : undefined }, '', location.pathname + link); } catch { /* the next one will do */ }
    }

    async function share(link, title, note = '') {
        const url = `${location.origin}/map${link}`;
        // Phones have a good menu for this; elsewhere copying is quicker.
        if (navigator.share && window.matchMedia('(pointer: coarse)').matches) {
            try { await window.digipayShareLink({ title, url }); return; } catch (e) { if (e.name === 'AbortError') return; }
        }
        say(await window.digipayClipboard.copy(url) ? `Link copied.${note}` : `Copy this link: ${url}`);
    }
    on(part('share'), 'click', () => share(writeLink({ q: searched(), on: filters, flat, at }), 'Places that take DigiByte', atMe ? " It doesn't say where you are." : ''));

    /** Shows the view a link asks for. */
    function showView({ q, on: wanted, flat: wantsFlat, at: spot, id }) {
        if (wantsFlat !== flat) setFlat(wantsFlat, !spot && !id);
        if (spot) rest.stop();
        closeCard(false);
        from = picked = null;
        input.value = q;
        at = spot;
        // Without a position the map stays where it is, which may be where "Near me" put it.
        if (spot) [moved, atMe, aroundMe] = [true, false, false];
        if (base && spot) goTo(base.map, spot.lat, spot.lon, spot.zoom);
        setFilters(wanted);
        if (!id) return;
        if (byId.has(id)) openCard(id, !spot);
        else say('This place is no longer on the map.');
    }

    /** The view asked for by the address: link.js took it out, or it came with a link inside DigiPay. */
    function linkedView() {
        const hash = window.digipayMapView ?? location.hash;
        delete window.digipayMapView;
        if (!isView(hash)) return null;
        const view = readLink(hash);
        return { ...view, at: view.at ?? readAt(history.state?.digipayMapAt) };
    }

    // ----- The card -----

    const report = reportDialog(part('report'), {
        signal,
        send: (body, abort) => read('/reports', json(body, abort)),
        done: () => say('Thanks for your report. DigiPay will look at it.'),
        // The card may have been drawn again while the dialog was open, so the button that opened it is looked up.
        closed: () => cardBox.querySelector('[data-map-report-open]')?.focus({ preventScroll: true }),
    });

    function drawCard(place, note) {
        const card = buildCard(place);
        const outside = (className, text, more, href) => {
            const link = make('a', className, text);
            Object.assign(link, { href, target: '_blank', rel: 'noopener noreferrer' });
            link.append(make('span', 'sr-only', ` (${more}opens in a new tab)`));
            return link;
        };
        // What people come for, first and in reach: paying and getting there, with the maps their device most likely has.
        const main = make('div', 'map-card-main'), maps = directions(place);
        const [own] = maps.splice(maps.findIndex(m => m.name === (/Mac|iPhone|iPad/.test(navigator.userAgent) ? 'Apple Maps' : 'Google Maps')), 1);
        if (place.payUrl) {
            const pay = make('a', 'btn-primary', 'Pay this store');
            pay.href = place.payUrl;
            main.append(pay);
        }
        main.append(outside(place.payUrl ? 'btn-secondary' : 'btn-primary', 'Directions', `${own.name}, `, own.href));
        (card.querySelector('.map-card-marks') ?? card.querySelector('.map-card-address')).after(main);
        if (place.approx) main.after(make('p', 'map-card-muted', 'Goes to the area, not the exact address.'));

        const go = make('section', 'map-card-go');
        go.append(make('h4', '', place.approx ? 'Other maps' : 'Other maps and street photos'));
        const links = make('ul');
        // Street View shows one spot, so never for an area.
        if (!place.approx) maps.push({ name: 'Street View', href: streetView(place) });
        for (const { name, href } of maps) {
            const item = make('li');
            item.append(outside('btn-secondary btn-sm', name, '', href));
            links.append(item);
        }
        go.append(links);
        const send = button('btn-ghost btn-sm', 'Share', () => share(writeLink({ id: place.id }), place.name));
        send.append(make('span', 'sr-only', ` ${place.name}`));
        const wrong = button('btn-ghost btn-sm', 'Report', () => { say(''); report.open(place); });
        wrong.dataset.mapReportOpen = '';
        wrong.append(make('span', 'sr-only', ` a problem with ${place.name}`));
        const actions = make('div', 'map-card-go-actions');
        actions.append(send, wrong);
        go.append(actions);
        if (note) go.append(make('p', 'map-card-muted', note));
        card.querySelector('.map-card-note').before(go);
        // The card is drawn a second time once its details have arrived. Someone may already be on one of its buttons by
        // then, so the focus goes to the same one in the new card.
        const old = cardBox.querySelector('.map-card');
        const was = old?.contains(document.activeElement) ? document.activeElement.textContent : null;
        old?.remove();
        cardBox.append(card);
        if (was !== null) ([...card.querySelectorAll('a, button, summary')].find(e => e.textContent === was) ?? cardBox.querySelector('[data-map-back]'))?.focus({ preventScroll: true });
    }

    async function openCard(id, go = true, flight) {
        const place = byId.get(id);
        if (!place) return;
        rest.stop();
        opened = id;
        point(null);
        say('');
        keep();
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
            moved = true;
            // The map goes to the place, away from the visitor; streets follow when it is there.
            if (go) { aroundMe = false; goTo(base.map, place.lat, place.lon, Math.max(base.map.getZoom(), place.approx ? 13 : 15), flight); }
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
        report.close();
        say('');
        keep();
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

    // ----- Suggesting a place -----

    const suggest = suggestDialog(part('suggest'), {
        signal, towns,
        send: (body, abort) => read('/suggestions', json(body, abort)),
        done: () => {
            say('Thanks for your suggestion. DigiPay checks it before it appears on the map.');
            offer('Share the map', () => {
                // The button goes as soon as there is something else to say.
                part('title').focus({ preventScroll: true });
                share('', 'Places that take DigiByte');
            });
        },
        // It may have been added since this list was loaded.
        show: id => { if (byId.has(id)) openCard(id); else location.assign(`/map${writeLink({ id })}`); },
        closed: () => part('suggest-open').focus({ preventScroll: true }),
    });
    on(part('suggest-open'), 'click', () => { say(''); suggest.open(); });

    // ----- Going somewhere -----

    /** Distances from a point, and a view of it with what is close by. */
    function goNear(spot, { zoom = 11, within = 50, atLeast = 0 } = {}) {
        from = spot;
        picked = null;
        [moved, atMe, at] = [true, !!spot.me, null];
        aroundMe = atMe;
        // At once when it starts; when it ends, only after the map has left.
        if (aroundMe) base?.streets.hold(true);
        limit = PAGE_OF_ROWS;
        closeCard(false);
        const close = nearest(shown, spot).filter((p, i) => i < atLeast || (i < 5 && p.km <= within)).map(p => p.place);
        if (phone() && size() !== 'half') resize('half');
        fit([spot, ...close], zoom);
        drawList();
        keep();
    }

    searchBox(input, part('options'), {
        signal, say,
        names: text => searchNames(places, text),
        towns,
        cleared: () => { if (from && !from.me) { from = null; drawList(); } keep(); },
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

    on(part('surprise'), 'click', () => {
        const place = surprise(shown, surprised);
        if (!place) { say('No places match the filters, so there is nothing to surprise you with. Clear them and try again.'); return; }
        surprised = place.id;
        picked = null;
        openCard(place.id, true, FLIGHT);
    });

    // ----- Starting -----

    const state = value => { root.dataset.mapState = value; };
    let view = linkedView();
    // Without a link: a reload, or Back, to where the map was.
    setFlat(!!view?.flat);
    at = view ? view.at : readAt(history.state?.digipayMapAt);
    moved = !!at;

    async function load() {
        const data = await read('/listings');
        places = byName(data.items);
        byId = new Map(places.map(p => [p.id, p]));
        starters = highlights(places);
        part('counts').textContent = !places.length ? ''
            : `${data.stores.toLocaleString('en')} ${data.stores === 1 ? 'place' : 'places'} in ${data.countries.toLocaleString('en')} ${data.countries === 1 ? 'country' : 'countries'}`;
        shown = matching(places, filters);
        const before = front;
        front = facing(countries(places), OPENING);
        // The map was there first. Not when someone has already touched it.
        if (base && front !== before && !moved && !opened && rest.still) base.map.jumpTo(opening());
        showPlaces();
        if (me) pins?.me(me);
        state('ready');
        part('share').hidden = !places.length;
        part('surprise').hidden = places.length < SURPRISE_FROM;
        drawInvite();
        drawFilters();
        drawList();
        if (view) { showView(view); view = null; }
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
            if (!at) goTo(base.map, place.lat, place.lon, place.approx ? 13 : 15);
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

    on(window, 'digipay-map-view', () => {
        view = linkedView();
        if (view && root.dataset.mapState === 'ready') { showView(view); view = null; }
    });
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

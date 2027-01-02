/*!
 * Keeps the map position in a link such as /map#at=52.5,13.4,11 away from DigiPay (specs/048 FR-009). Browsers never send what is
 * after "#", but blazor.web.js does: it tells the server the whole address when it connects and on Back and Forward. So this
 * runs before it, takes the view out of the address and hands it to js/map/map-page.js.
 */
(function () {
    'use strict';
    var VIEW = /[#&](q|cat|cur|open|paid|dp|view|at|id)=/;

    var left = null;   // the map the visitor has gone away from; it stays on screen until the next page arrives

    function onMap() { return location.pathname.replace(/\/+$/, '').toLowerCase() === '/map'; }
    function shown() { return document.querySelector('[data-map-state]'); }
    function note() { if (!onMap()) left = shown(); }

    function take() {
        if (!onMap() || !VIEW.test(location.hash)) return false;
        window.digipayMapView = location.hash;
        history.replaceState(history.state, '', location.pathname + location.search);
        return true;
    }

    take();
    // Blazor changes the address with this when a link is followed, before it has the page.
    var push = history.pushState;
    history.pushState = function () {
        push.apply(history, arguments);
        note();
    };
    window.addEventListener('popstate', function (e) {
        note();
        var map = take() && shown();
        // Back before the next page arrived: that page still takes this map away, so Blazor must hear that the map is wanted again.
        if (!map || map === left) return;
        // Another view of the map that is already here: nothing for Blazor to do.
        e.stopImmediatePropagation();
        window.dispatchEvent(new Event('digipay-map-view'));
    });
})();

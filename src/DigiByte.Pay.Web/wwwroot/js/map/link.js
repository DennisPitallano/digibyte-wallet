/*!
 * Keeps the map position in a link such as /map#at=52.5,13.4,11 away from DigiPay (specs/048 FR-009). Browsers never send what is
 * after "#", but blazor.web.js does: it tells the server the whole address when it connects and on Back and Forward. So this
 * runs before it, takes the view out of the address and hands it to js/map/map-page.js.
 */
(function () {
    'use strict';
    var VIEW = /[#&](q|cat|cur|open|paid|dp|at|id)=/;

    function take() {
        if (location.pathname.replace(/\/+$/, '').toLowerCase() !== '/map' || !VIEW.test(location.hash)) return false;
        window.digipayMapView = location.hash;
        history.replaceState(history.state, '', location.pathname + location.search);
        return true;
    }

    take();
    window.addEventListener('popstate', function (e) {
        if (!take() || !document.querySelector('[data-map-state]')) return;
        // Another view of the map that is already here: nothing for Blazor to do.
        e.stopImmediatePropagation();
        window.dispatchEvent(new Event('digipay-map-view'));
    });
})();

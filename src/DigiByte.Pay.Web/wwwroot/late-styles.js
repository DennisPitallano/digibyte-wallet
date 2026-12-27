/*
 * Keeps the stylesheets that load late switched on (App.razor marks them data-late-style).
 *
 * They arrive as media="print" and their load event sets media="all". A link clicked before the live connection
 * is up makes Blazor fetch the next page and copy its tags onto this one, media="print" included. The stylesheet
 * is already there, so no load event follows and the page would stay without it until a refresh.
 * An observer runs before the browser draws again, so nothing flashes.
 */
(function () {
    new MutationObserver(function (changes) {
        changes.forEach(function (change) {
            var link = change.target;
            if (link.matches('link[data-late-style]') && link.media === 'print' && link.sheet) link.media = 'all';
        });
    }).observe(document.head, { subtree: true, attributes: true, attributeFilter: ['media'] });
})();

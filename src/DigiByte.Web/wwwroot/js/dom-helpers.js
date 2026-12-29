// DOM helper functions called from Blazor via JS interop
// Replaces inline eval() calls that violate CSP
window.domHelpers = {
    // The browser's first preferred language (for example "es-MX"), used once on a first visit to pick the wallet's language.
    getPreferredLanguage: function () {
        try { return navigator.language || ''; } catch { return ''; }
    },
    // The page's lang attribute, so screen readers pronounce the text in the wallet's language (spec 028, FR-012).
    setDocumentLanguage: function (code) {
        if (typeof code === 'string' && /^[a-z]{2}(-[A-Za-z0-9]+)?$/.test(code)) document.documentElement.lang = code;
    },
    focusElement: function (id) {
        document.getElementById(id)?.focus();
    },
    selectElement: function (id) {
        document.getElementById(id)?.select();
    },
    // Where the page is scrolled to, and putting it back there: used so Back returns to the same place in a list.
    getMainScroll: function () {
        return document.getElementById('main-content')?.scrollTop ?? 0;
    },
    setMainScroll: function (top) {
        var main = document.getElementById('main-content');
        if (!main) return;
        // Not animated: the person is returning to where they were, not being taken somewhere.
        var previous = main.style.scrollBehavior;
        main.style.scrollBehavior = 'auto';
        main.scrollTop = top;
        main.style.scrollBehavior = previous;
    },
    // Bring an element into view, for links that point at a section of the same page (for example /identity#recover-funds).
    scrollToElement: function (id) {
        document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    },
    autoSizeTxList: function () {
        var main = document.querySelector('main');
        var el = document.getElementById('tx-list');
        // The page itself stops scrolling only while the transaction list is there to scroll instead. With no list (an
        // empty wallet's address and QR code, the loading rows, a failed load) the page must scroll, or its lower part
        // cannot be reached on a small screen.
        if (main) main.style.overflow = el ? 'hidden' : '';
        if (!el) return;
        var rect = el.getBoundingClientRect();
        var navHeight = 64;
        var padding = 16;
        var available = window.innerHeight - rect.top - navHeight - padding;
        if (available > 100) el.style.maxHeight = available + 'px';
    },
    restoreScroll: function () {
        var m = document.querySelector('main');
        if (m) m.style.overflow = '';
    },
    getScrollPage: function (el) {
        if (!el || !el.scrollWidth) return 0;
        var halfWidth = el.scrollWidth / 2;
        return el.scrollLeft >= halfWidth * 0.5 ? 1 : 0;
    },
    // Keep Tab / Shift+Tab inside a modal dialog (accessibility: focus trap). Returns nothing; call releaseFocus on close.
    trapFocus: function (id) {
        var root = document.getElementById(id);
        if (!root) return;
        var selector = 'a[href], button:not([disabled]), textarea, input, select, [tabindex]:not([tabindex="-1"])';
        var handler = function (e) {
            // A dialog removed without releaseFocus must not go on swallowing Tab.
            if (!root.isConnected) { document.removeEventListener('keydown', handler, true); return; }
            if (e.key !== 'Tab') return;
            var items = Array.prototype.slice.call(root.querySelectorAll(selector)).filter(function (el) { return el.offsetParent !== null; });
            if (items.length === 0) { e.preventDefault(); return; }
            var first = items[0], last = items[items.length - 1];
            if (e.shiftKey && (document.activeElement === first || document.activeElement === root)) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
            else if (!root.contains(document.activeElement)) { e.preventDefault(); first.focus(); }
        };
        root.__trap = handler;
        document.addEventListener('keydown', handler, true);
        var autofocus = root.querySelector('[data-autofocus]');
        if (autofocus) autofocus.focus();
    },
    releaseFocus: function (id) {
        var root = document.getElementById(id);
        if (root && root.__trap) {
            document.removeEventListener('keydown', root.__trap, true);
            root.__trap = null;
        }
    },
    // Open dialogs, oldest first, with what had the focus before each one.
    dialogs: [],
    // Moves the focus into a dialog and keeps it there. returnTo is the id that gets the focus back when the opener is gone.
    openDialog: function (id, returnTo) {
        var root = document.getElementById(id);
        if (!root) return;
        var opener = document.activeElement;
        this.dialogs = this.dialogs.filter(function (d) { return d.id !== id; });
        this.dialogs.push({ id: id, opener: opener && opener !== document.body && !root.contains(opener) ? opener : null, returnTo: returnTo });
        this.trapFocus(id);
        if (!root.contains(document.activeElement)) root.focus();
    },
    // Ends the trap and gives the focus back, unless another dialog has it by now.
    closeDialog: function (id) {
        this.releaseFocus(id);
        var entry = this.dialogs.filter(function (d) { return d.id === id; })[0];
        if (!entry) return;
        this.dialogs = this.dialogs.filter(function (d) { return d !== entry && document.getElementById(d.id); });
        var top = this.dialogs[this.dialogs.length - 1];
        var usable = function (el) { return el && el.isConnected && !el.disabled && el.offsetParent !== null; };
        var target = usable(entry.opener) ? entry.opener : entry.returnTo ? document.getElementById(entry.returnTo) : null;
        if (!usable(target) || (top && !document.getElementById(top.id).contains(target))) return;
        target.focus();
    },
    // True when the page's scroll area is at the very top (pull-to-refresh only arms there).
    isScrolledToTop: function () {
        var main = document.querySelector('main');
        return !main || main.scrollTop <= 0;
    },
    // Short vibration where the device supports it (Android browsers; a no-op elsewhere).
    haptic: function (pattern) {
        try { if (navigator.vibrate) navigator.vibrate(pattern || 10); } catch (e) { }
    },
    // PIN boxes: move to the next box in the same tick as the keystroke (a round trip through .NET is too slow for
    // fast typing), and spread a pasted or auto-filled code across the boxes.
    initPinGroup: function (id) {
        var root = document.getElementById(id);
        if (!root || root.__pin) return;
        root.__pin = true;
        var boxes = function () { return Array.prototype.slice.call(root.querySelectorAll('input')); };
        var fill = function (start, text) {
            var list = boxes();
            var digits = (text || '').replace(/\D/g, '').split('');
            var i = start;
            digits.forEach(function (d) {
                if (i >= list.length) return;
                list[i].value = d;
                list[i].dispatchEvent(new Event('input', { bubbles: true }));
                i++;
            });
            var last = list[Math.min(i, list.length - 1)];
            if (last) last.focus();
        };
        root.addEventListener('paste', function (e) {
            var text = (e.clipboardData || window.clipboardData).getData('text');
            if (!text) return;
            e.preventDefault();
            var list = boxes();
            var at = list.indexOf(e.target);
            // A full code replaces everything; a partial one continues from the focused box.
            fill(text.replace(/\D/g, '').length >= list.length || at < 0 ? 0 : at, text);
        });
        // Several characters arriving at once (password managers, autofill, some keyboards): each box holds one digit,
        // so spread them out instead of letting the box keep only the first.
        root.addEventListener('beforeinput', function (e) {
            if (!e.data || e.data.length < 2) return;
            e.preventDefault();
            var at = boxes().indexOf(e.target);
            fill(at < 0 ? 0 : at, e.data);
        });
        root.addEventListener('input', function (e) {
            var list = boxes();
            var at = list.indexOf(e.target);
            if (at < 0 || !e.isTrusted) return;
            if (/^\d$/.test(e.target.value) && at < list.length - 1) list[at + 1].focus();
        });
    },
    // True when the user asked the OS for less motion; count-up animations are skipped.
    prefersReducedMotion: function () {
        return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    },
    // True when the tab is backgrounded (minimized, switched away, screen off).
    // Used by Home page poller to pause network refreshes while hidden.
    isHidden: function () {
        return typeof document !== 'undefined' && document.hidden === true;
    },
    // The vault page's big door (DdVaultDoor Interactive): it tilts toward a mouse or pen, and a tap tries the handle
    // (app.css .is-try: a locked handle rattles, a ready one spins). Nothing moves under reduced motion. Decoration only.
    vaultDoor: function (el) {
        if (!el || el.dataset.ddDoor) return;
        el.dataset.ddDoor = '1';
        var still = function () { return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches; };
        var reset = function () { el.style.setProperty('--tilt-x', '0deg'); el.style.setProperty('--tilt-y', '0deg'); };
        el.addEventListener('pointermove', function (e) {
            if (e.pointerType === 'touch' || still()) return;
            var r = el.getBoundingClientRect();
            var x = (e.clientX - r.left) / r.width - 0.5, y = (e.clientY - r.top) / r.height - 0.5;
            el.style.setProperty('--tilt-x', (x * 16).toFixed(1) + 'deg');
            el.style.setProperty('--tilt-y', (-y * 16).toFixed(1) + 'deg');
        });
        el.addEventListener('pointerleave', reset);
        el.addEventListener('click', function () {
            // A short buzz where the device can: one tap for a locked handle, two for a ready one.
            if (navigator.vibrate) {
                if (el.classList.contains('is-locked')) navigator.vibrate(30);
                else if (el.classList.contains('is-ready')) navigator.vibrate([15, 40, 15]);
            }
            if (still()) return;
            el.classList.remove('is-try');
            void el.offsetWidth; // restart the animation on a second tap
            el.classList.add('is-try');
        });
        el.addEventListener('animationend', function (e) {
            if (e.animationName === 'dd-rattle' || e.animationName === 'dd-spin-free') el.classList.remove('is-try');
        });
    },
    // Redeem done: count a figure up from 0 to its value (ease-out, 1.4 s), formatted for the wallet's language. The element
    // already holds the final text, so with reduced motion, or if this never runs, it simply shows the result.
    countUp: function (el, to, decimals, locale, suffix) {
        if (!el || !(to > 0)) return;
        if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
        var fmt;
        try { fmt = new Intl.NumberFormat(locale, { minimumFractionDigits: 0, maximumFractionDigits: decimals }); }
        catch (e) { fmt = new Intl.NumberFormat('en-US', { maximumFractionDigits: decimals }); }
        var start = performance.now(), ms = 1400, final = el.textContent;
        var step = function (t) {
            var p = Math.min(1, (t - start) / ms), eased = 1 - Math.pow(1 - p, 3);
            el.textContent = p < 1 ? fmt.format(to * eased) + (suffix || '') : final;
            if (p < 1) requestAnimationFrame(step);
        };
        requestAnimationFrame(step);
    },
    // The DigiDollar guide (spec 040): only the chapter on screen animates. Marks the visible .dd-guide-chapter with .is-playing
    // (app.css pauses every animation elsewhere) and tells the page which chapter that is, for the chapter bar.
    guideObserve: function (root, dotnetRef) {
        if (!root || root._ddGuideObserver || !('IntersectionObserver' in window)) return;
        var current = null;
        // Any chapter on screen animates.
        var obs = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) { e.target.classList.toggle('is-playing', e.isIntersecting); });
        }, { threshold: 0 });
        // The chapter bar follows the chapter crossing a line a quarter of the way down the screen (below the sticky bar).
        var line = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) {
                if (!e.isIntersecting || e.target.id === current) return;
                current = e.target.id;
                dotnetRef.invokeMethodAsync('OnChapterVisible', current).catch(function () { });
            });
        }, { rootMargin: '-25% 0px -74% 0px', threshold: 0 });
        root.querySelectorAll('.dd-guide-chapter').forEach(function (el) { obs.observe(el); line.observe(el); });
        root._ddGuideObserver = obs;
        root._ddGuideLine = line;
    },
    // Touching, scrolling or wheeling over a demonstration's caption pauses it (FR-007a): once per gesture.
    guideCaptionPause: function (el, dotnetRef) {
        if (!el || el._ddGuidePause) return;
        var armed = true;
        var fire = function () {
            if (!armed) return;
            armed = false;
            dotnetRef.invokeMethodAsync('OnCaptionInteract').catch(function () { });
            setTimeout(function () { armed = true; }, 600);
        };
        var opts = { passive: true };
        el.addEventListener('pointerdown', fire, opts);
        el.addEventListener('wheel', fire, opts);
        el.addEventListener('scroll', fire, opts);
        el._ddGuidePause = { fire: fire, opts: opts };
    },
    guideDispose: function (root) {
        if (!root) return;
        if (root._ddGuideObserver) { root._ddGuideObserver.disconnect(); delete root._ddGuideObserver; }
        if (root._ddGuideLine) { root._ddGuideLine.disconnect(); delete root._ddGuideLine; }
        root.querySelectorAll('.dd-guide-caption').forEach(function (el) {
            var p = el._ddGuidePause;
            if (!p) return;
            el.removeEventListener('pointerdown', p.fire, p.opts);
            el.removeEventListener('wheel', p.fire, p.opts);
            el.removeEventListener('scroll', p.fire, p.opts);
            delete el._ddGuidePause;
        });
    },
    // The guide's calculator: count a result line up to its new value (countUp, by element id).
    guideCountUp: function (id, to, decimals, locale, suffix) {
        window.domHelpers.countUp(document.getElementById(id), to, decimals, locale, suffix);
    },
    // Scroll a guide chapter (or a part of one) into view and move focus to its heading, for the chapter bar and deep links.
    // The guide's chapter bar: wheel, drag and edge arrows scroll it sideways on desktop; the edges fade (and their arrow shows)
    // only while there is more that way.
    guideBar: function (nav) {
        if (!nav || nav._ddBar) return;
        var list = nav.querySelector('ol');
        if (!list) return;
        var still = function () { return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches; };
        var update = function () {
            var max = list.scrollWidth - list.clientWidth;
            nav.classList.toggle('can-prev', list.scrollLeft > 2);
            nav.classList.toggle('can-next', list.scrollLeft < max - 2);
        };
        var wheel = function (e) {
            if (list.scrollWidth <= list.clientWidth) return;
            var d = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY;
            if (!d) return;
            var max = list.scrollWidth - list.clientWidth;
            if ((d < 0 && list.scrollLeft <= 0) || (d > 0 && list.scrollLeft >= max)) return; // at the end: let the page scroll
            e.preventDefault();
            list.scrollLeft += d;
        };
        // Drag with a mouse; a short press is still a click.
        var drag = null;
        var down = function (e) {
            if (e.pointerType !== 'mouse' || e.button !== 0) return;
            drag = { x: e.clientX, left: list.scrollLeft, moved: false, id: e.pointerId };
        };
        var move = function (e) {
            if (!drag || e.pointerId !== drag.id) return;
            var dx = e.clientX - drag.x;
            if (!drag.moved && Math.abs(dx) < 5) return;
            if (!drag.moved) { drag.moved = true; try { list.setPointerCapture(drag.id); } catch (x) { } list.classList.add('is-dragging'); }
            list.scrollLeft = drag.left - dx;
        };
        var up = function () {
            if (!drag) return;
            if (drag.moved) {
                list.classList.remove('is-dragging');
                // Swallow the click that ends a drag, so it doesn't jump to a chapter.
                list.addEventListener('click', function stop(ev) { ev.stopPropagation(); ev.preventDefault(); }, { capture: true, once: true });
            }
            drag = null;
        };
        var arrow = function (e) {
            var b = e.target.closest('.dd-guide-bar-arrow');
            if (!b) return;
            list.scrollBy({ left: Number(b.getAttribute('data-dir')) * list.clientWidth * 0.7, behavior: still() ? 'auto' : 'smooth' });
        };
        list.addEventListener('scroll', update, { passive: true });
        list.addEventListener('wheel', wheel, { passive: false });
        list.addEventListener('pointerdown', down);
        list.addEventListener('pointermove', move);
        list.addEventListener('pointerup', up);
        list.addEventListener('pointercancel', up);
        nav.addEventListener('click', arrow);
        var ro = 'ResizeObserver' in window ? new ResizeObserver(update) : null;
        if (ro) ro.observe(list); else window.addEventListener('resize', update);
        nav._ddBar = { list: list, update: update, wheel: wheel, down: down, move: move, up: up, arrow: arrow, ro: ro };
        update();
    },
    // Keep the current chapter's tab in view (centred when it can be).
    guideBarReveal: function (nav) {
        var s = nav && nav._ddBar;
        if (!s) return;
        var tab = s.list.querySelector('[aria-current="true"]');
        if (!tab) { s.update(); return; }
        var still = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        var left = tab.offsetLeft - (s.list.clientWidth - tab.offsetWidth) / 2;
        s.list.scrollTo({ left: Math.max(0, left), behavior: still ? 'auto' : 'smooth' });
    },
    guideBarDispose: function (nav) {
        var s = nav && nav._ddBar;
        if (!s) return;
        s.list.removeEventListener('scroll', s.update);
        s.list.removeEventListener('wheel', s.wheel);
        s.list.removeEventListener('pointerdown', s.down);
        s.list.removeEventListener('pointermove', s.move);
        s.list.removeEventListener('pointerup', s.up);
        s.list.removeEventListener('pointercancel', s.up);
        nav.removeEventListener('click', s.arrow);
        if (s.ro) s.ro.disconnect(); else window.removeEventListener('resize', s.update);
        delete nav._ddBar;
    },
    guideGoTo: function (id, focusId, smooth) {
        var el = document.getElementById(id);
        if (!el) return;
        var still = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        // Scroll the page's own scroller so the target sits just below the sticky chapter bar (scroll-margin alone left the
        // heading tucked under it).
        var scroller = document.getElementById('main-content');
        var bar = document.querySelector('.dd-guide-bar');
        if (scroller && scroller.contains(el)) {
            var target = function () {
                var below = bar ? bar.getBoundingClientRect().bottom : scroller.getBoundingClientRect().top;
                return Math.max(0, scroller.scrollTop + el.getBoundingClientRect().top - below - 12);
            };
            scroller.scrollTo({ top: target(), behavior: smooth && !still ? 'smooth' : 'auto' });
            // Chapters above may still be growing (demos render after the first paint): check the landing spot again, unless
            // the person has started scrolling themselves.
            var moved = false;
            var mine = function () { moved = true; };
            ['wheel', 'touchstart', 'keydown', 'pointerdown'].forEach(function (n) { scroller.addEventListener(n, mine, { once: true, passive: true }); });
            [900, 1800].forEach(function (ms) {
                setTimeout(function () {
                    if (moved) return;
                    var want = target();
                    if (Math.abs(want - scroller.scrollTop) > 24) scroller.scrollTo({ top: want, behavior: 'auto' });
                }, ms);
            });
            setTimeout(function () { ['wheel', 'touchstart', 'keydown', 'pointerdown'].forEach(function (n) { scroller.removeEventListener(n, mine); }); }, 2000);
        } else {
            el.scrollIntoView({ behavior: smooth && !still ? 'smooth' : 'auto', block: 'start' });
        }
        var f = document.getElementById(focusId || id);
        if (f) f.focus({ preventScroll: true });
    },
    // Slide to confirm: keep the drag on the thumb even when the pointer leaves it (pointer capture),
    // and return how far the thumb can travel in px (track width minus the thumb and its 4px insets).
    beginSlide: function (thumb, pointerId) {
        if (!thumb || !thumb.parentElement) return 0;
        try { thumb.setPointerCapture(pointerId); } catch (e) { }
        return thumb.parentElement.clientWidth - thumb.offsetWidth - 8;
    },
    // Returns true if history.back() would stay within this app.
    // Used by pages like /help that can be deep-linked: if the user arrived
    // directly (no same-origin referrer and short history), fall back to the home page.
    canGoBackInApp: function () {
        try {
            if (window.history.length <= 1) return false;
            var ref = document.referrer || '';
            if (!ref) return false;
            var refOrigin = new URL(ref).origin;
            return refOrigin === window.location.origin;
        } catch (e) {
            return false;
        }
    },
    // "Return to {host}" after a payment or Digi-ID sign-in a site opened (SiteReturnButton.razor). The address was
    // checked in C# (SiteReturnUrl); only http(s) is followed here as a second guard.
    // When a script opened this tab (window.opener is set), the site's tab is still open behind it and already shows
    // the result, so try to close this one. Browsers only allow closing a tab a script opened and may still refuse;
    // if the tab is still open a moment later, or there was no opener, go to the return address instead.
    // Returns what it did: 'browser' (opened in the browser from the installed app), 'closing' (asked to close this
    // tab, going to the site if that is refused), 'navigated', or 'refused' (not an http(s) address).
    returnToSite: function (url) {
        var target;
        try { target = new URL(url); } catch (e) { return 'refused'; }
        if (target.protocol !== 'https:' && target.protocol !== 'http:') return 'refused';
        // In the installed app (home screen or desktop app window) going to the site would open it inside the wallet's
        // own window. Open it in the browser instead, where the site's tab is, and leave the wallet where it is.
        if (this.isInstalledApp()) {
            window.open(target.href, '_blank', 'noopener,noreferrer');
            return 'browser';
        }
        var go = function () { window.location.assign(target.href); };
        if (window.opener) {
            try { window.close(); } catch (e) { /* blocked */ }
            setTimeout(function () { if (!window.closed) go(); }, 300);
            return 'closing';
        }
        go();
        return 'navigated';
    },

    // True when the wallet runs as an installed app rather than in a browser tab (as pwa-install.js checks it).
    isInstalledApp: function () {
        try {
            if (window.navigator && window.navigator.standalone === true) return true; // iOS home screen
            if (typeof window.matchMedia !== 'function') return false;
            return ['standalone', 'fullscreen', 'minimal-ui', 'window-controls-overlay'].some(function (mode) {
                return window.matchMedia('(display-mode: ' + mode + ')').matches;
            });
        } catch (e) { return false; }
    }
};

// The Blazor error bar (#blazor-error-ui in index.html) is static HTML, shown before or without the app's
// translations. Relabel it in the wallet's language (spec 028): the saved choice, else the browser's language.
(function () {
    var text = { es: { message: 'Se produjo un error inesperado.', reload: 'Recargar', dismiss: 'Cerrar' } };
    var lang = null;
    try { lang = localStorage.getItem('dgb-locale'); } catch (e) { /* storage blocked */ }
    if (!lang) { try { lang = (navigator.language || '').split('-')[0].toLowerCase(); } catch (e) { lang = ''; } }
    var t = text[lang];
    var bar = document.getElementById('blazor-error-ui');
    if (!t || !bar) return;
    var reload = bar.querySelector('.reload');
    var dismiss = bar.querySelector('.dismiss');
    if (bar.firstChild && bar.firstChild.nodeType === Node.TEXT_NODE) bar.firstChild.textContent = '\n        ' + t.message + '\n        ';
    if (reload) reload.textContent = t.reload;
    if (dismiss) dismiss.setAttribute('aria-label', t.dismiss);
})();

// Theme management: light, dark, or follow the device ("system"), kept in localStorage.
// No saved choice means dark, as before.
window.themeManager = {
    KEY: 'dgb-theme',
    COLORS: { dark: '#002352', light: '#f8fafc' },

    getMode() {
        var saved = null;
        try { saved = localStorage.getItem(this.KEY); } catch (e) { }
        return saved === 'light' || saved === 'system' ? saved : 'dark';
    },

    _systemDark() {
        return !!(window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches);
    },

    // Applies the current mode to <html> and the browser chrome colour. Returns true when dark.
    _apply() {
        var mode = this.getMode();
        var dark = mode === 'system' ? this._systemDark() : mode === 'dark';
        document.documentElement.classList.toggle('dark', dark);
        var meta = document.querySelector('meta[name="theme-color"]');
        if (meta) meta.setAttribute('content', dark ? this.COLORS.dark : this.COLORS.light);
        return dark;
    },

    init() {
        return this._apply();
    },

    setMode(mode) {
        if (mode !== 'light' && mode !== 'system') mode = 'dark';
        try { localStorage.setItem(this.KEY, mode); } catch (e) { }
        return this._apply();
    },

    setDark(isDark) {
        this.setMode(isDark ? 'dark' : 'light');
    },

    isDark() {
        return document.documentElement.classList.contains('dark');
    }
};

// Initialize theme immediately to prevent flash
window.themeManager.init();

// Follow the device while in "system" mode.
if (window.matchMedia) {
    var themeQuery = window.matchMedia('(prefers-color-scheme: dark)');
    var onSystemThemeChange = function () {
        if (window.themeManager.getMode() === 'system') window.themeManager._apply();
    };
    if (themeQuery.addEventListener) themeQuery.addEventListener('change', onSystemThemeChange);
    else if (themeQuery.addListener) themeQuery.addListener(onSystemThemeChange);
}

// Seasonal themes (spec 037, contracts/season-runtime.md). The C# SeasonalThemeService decides the season; this only
// sets the attributes on <html> that seasons.css keys off, so removing them always restores the everyday look.
window.seasonManager = {
    LAST_KEY: 'dgb-season-last',
    PREF_KEY: 'dgb-seasonal',
    _calmCount: 0,
    _midnightTimer: 0,
    _ref: null,

    apply(id) {
        var root = document.documentElement;
        if (id) root.setAttribute('data-season', id);
        else root.removeAttribute('data-season');
        try { localStorage.setItem(this.LAST_KEY, id || ''); } catch (e) { }
    },

    // Reference-counted: each CalmScreen on screen adds one, so nested calm screens never re-enable the motion early.
    calm(on) {
        this._calmCount = Math.max(0, this._calmCount + (on ? 1 : -1));
        document.documentElement.toggleAttribute('data-season-calm', this._calmCount > 0);
    },

    // A moment overlay takes focus while it shows and gives it back where it was (FR-019).
    _savedFocus: null,
    focusMoment(el) {
        this._savedFocus = document.activeElement;
        if (el) el.focus({ preventScroll: true });
    },
    restoreFocus() {
        var el = this._savedFocus;
        this._savedFocus = null;
        if (el && document.contains(el) && el.focus) el.focus({ preventScroll: true });
    },

    reducedMotion() {
        return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    },

    _setPaused() {
        document.documentElement.toggleAttribute('data-season-paused', document.visibilityState === 'hidden');
    },

    _armTimer() {
        clearTimeout(this._midnightTimer);
        var now = new Date();
        var next = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1, 0, 0, 1);
        var self = this;
        this._midnightTimer = setTimeout(function () {
            if (self._ref) self._ref.invokeMethodAsync('OnMidnight').catch(function () { });
            self._armTimer();
        }, Math.max(1000, next - now));
    },

    // Called once by the service with a DotNetObjectReference: re-resolves at local midnight and on return to the app.
    armMidnight(dotnetRef) {
        this._ref = dotnetRef;
        this._armTimer();
        if (this._visBound) return;
        this._visBound = true;
        var self = this;
        document.addEventListener('visibilitychange', function () {
            self._setPaused();
            if (document.visibilityState === 'visible') {
                self._armTimer(); // timers drift or stop while hidden
                if (self._ref) self._ref.invokeMethodAsync('OnVisible').catch(function () { });
            }
        });
    },

    // Before Blazor starts: re-apply the last season so the first paint already wears it, and pick the still version
    // on low-power devices.
    boot() {
        var root = document.documentElement;
        try {
            if (localStorage.getItem(this.PREF_KEY) !== 'off') {
                var last = localStorage.getItem(this.LAST_KEY);
                if (last) root.setAttribute('data-season', last);
            }
        } catch (e) { }
        var cores = navigator.hardwareConcurrency || 8;
        var memory = navigator.deviceMemory || 8;
        if (cores <= 4 && memory <= 2) root.setAttribute('data-season-still', '');
        this._setPaused();
        document.addEventListener('pointerdown', this._onTap.bind(this), { passive: true, capture: true });
    },

    // Winter touches (spec 037): a tap on a dressed button shakes snow off it; a tap on a Christmas light that is not
    // on a control swings that bulb and runs a flash down the string. Purely visual: never prevents or changes the tap,
    // and does nothing under reduced motion, on a low-power device or on a calm screen.
    _onTap(e) {
        var root = document.documentElement;
        if (root.getAttribute('data-season') !== 'winter') return;
        if (root.hasAttribute('data-season-calm') || root.hasAttribute('data-season-still') || this.reducedMotion()) return;
        var target = e.target;
        if (!target || !target.closest) return;
        var cta = target.closest('.btn-primary, .nav-float-scan');
        if (cta) {
            if (cta.matches(':disabled, [aria-disabled="true"], .is-loading, [aria-busy="true"]')) return;
            var box = (cta.querySelector('.nav-float-scan-disc') || cta).getBoundingClientRect();
            this._puff(Math.min(Math.max(e.clientX, box.left + 12), box.right - 12), box.top + 2);
            return;
        }
        if (target.closest('a, button, input, textarea, select, label, summary, [role="button"], [contenteditable]')) return;
        this._flashBulbAt(e.clientX, e.clientY);
    },

    _puff(x, y) {
        var puff = document.createElement('span');
        puff.className = 'season-puff';
        puff.setAttribute('aria-hidden', 'true');
        puff.style.left = x + 'px';
        puff.style.top = y + 'px';
        for (var i = 0; i < 6; i++) {
            var flake = document.createElement('i');
            flake.style.setProperty('--dx', Math.round((i - 2.5) * 7 + (Math.random() * 6 - 3)) + 'px');
            flake.style.setProperty('--dy', Math.round(8 + Math.random() * 12) + 'px');
            flake.style.animationDelay = (i * 15) + 'ms';
            puff.appendChild(flake);
        }
        document.body.appendChild(puff);
        setTimeout(function () { puff.remove(); }, 900);
    },

    _flashBulbAt(x, y) {
        var bulbs = document.querySelectorAll('.xmas-bulb');
        var hit = -1, best = 16;
        for (var i = 0; i < bulbs.length; i++) {
            var r = bulbs[i].getBoundingClientRect();
            var d = Math.hypot(x - (r.left + r.width / 2), y - (r.top + r.height / 2));
            if (d < best) { best = d; hit = i; }
        }
        if (hit < 0) return;
        bulbs[hit].classList.remove('is-swing');
        void bulbs[hit].offsetWidth; // restart the swing on a second tap
        bulbs[hit].classList.add('is-swing');
        for (var j = Math.max(0, hit - 4); j <= Math.min(bulbs.length - 1, hit + 4); j++) {
            bulbs[j].style.setProperty('--chase', (Math.abs(j - hit) * 80) + 'ms');
            bulbs[j].classList.add('is-flash');
        }
        clearTimeout(this._flashTimer);
        this._flashTimer = setTimeout(function () {
            for (var k = 0; k < bulbs.length; k++) bulbs[k].classList.remove('is-flash', 'is-swing');
        }, 1100);
    }
};

window.seasonManager.boot();

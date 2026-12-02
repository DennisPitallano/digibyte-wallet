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
        var season = window.seasonManager && window.seasonManager.barColor(dark);
        if (meta) meta.setAttribute('content', season || (dark ? this.COLORS.dark : this.COLORS.light));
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
    _lowPowerDevice: false,
    _lowBattery: false,

    // The top of each season's sky [light, dark], so an installed app's title bar matches the page under it.
    BAR: {
        winter: ['#e8f1fc', '#041a3d'],
        newyear: ['#eef2fb', '#080d2b'],
        birthday: ['#e6f0ff', '#03205a'],
        lunar: ['#fdecec', '#2a0a10'],
        valentine: ['#fde8ef', '#2a0a22'],
        easter: ['#f3eefe', '#1f1838'],
        halloween: ['#f3ecfb', '#1b0c30'],
        diwali: ['#fff4e0', '#140f2e'],
        thanksgiving: ['#fdf1e2', '#1c1009']
    },

    barColor(dark) {
        var colors = this.BAR[document.documentElement.getAttribute('data-season')];
        return colors ? colors[dark ? 1 : 0] : null;
    },

    apply(id) {
        var root = document.documentElement;
        if (id) root.setAttribute('data-season', id);
        else root.removeAttribute('data-season');
        try { localStorage.setItem(this.LAST_KEY, id || ''); } catch (e) { }
        window.themeManager._apply(); // the title bar follows the season
    },

    // The still version (frozen scenery): on a low-power device, or while the battery is low and not charging.
    _setStill() {
        document.documentElement.toggleAttribute('data-season-still', this._lowPowerDevice || this._lowBattery);
    },

    _watchBattery() {
        if (!navigator.getBattery) return;
        var self = this;
        navigator.getBattery().then(function (battery) {
            var update = function () {
                self._lowBattery = !battery.charging && battery.level <= 0.2;
                self._setStill();
            };
            update();
            battery.addEventListener('levelchange', update);
            battery.addEventListener('chargingchange', update);
        }).catch(function () { });
    },

    // Reference-counted: each CalmScreen on screen adds one, so nested calm screens never re-enable the motion early.
    calm(on) {
        this._calmCount = Math.max(0, this._calmCount + (on ? 1 : -1));
        document.documentElement.toggleAttribute('data-season-calm', this._calmCount > 0);
    },

    isCalm() {
        return this._calmCount > 0;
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
        this._lowPowerDevice = cores <= 4 && memory <= 2;
        this._setStill();
        this._watchBattery();
        window.themeManager._apply(); // the title bar wears the season from the first paint
        this._setPaused();
        document.addEventListener('pointerdown', this._onTap.bind(this), { passive: true, capture: true });
    },

    // Tap touches (spec 037). Winter: a tap on a dressed button shakes snow off it, and a tap on a Christmas light swings
    // it and runs a flash down the string. Halloween: a tapped bat darts off. Valentine's: a tapped heart pops into
    // sparkles. Lunar New Year: a tapped lantern swings on its cord. Scenery taps count only where there is no control.
    // Purely visual: never prevents or changes the tap, and does nothing under reduced motion, on a low-power device or
    // on a calm screen.
    _onTap(e) {
        var root = document.documentElement;
        var season = root.getAttribute('data-season');
        if (!season) return;
        if (root.hasAttribute('data-season-calm') || root.hasAttribute('data-season-still') || this.reducedMotion()) return;
        var target = e.target;
        if (!target || !target.closest) return;
        if (season !== 'winter') {
            if (target.closest('a, button, input, textarea, select, label, summary, [role="button"], [contenteditable]')) return;
            if (season === 'halloween') this._startleBat(e.clientX, e.clientY);
            else if (season === 'valentine') this._popHeart(e.clientX, e.clientY);
            else if (season === 'lunar') this._swingLantern(e.clientX, e.clientY);
            return;
        }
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

    // The backdrop piece nearest the tap, if one is within reach (its own size, at least 26 px).
    _nearest(selector, x, y) {
        var items = document.querySelectorAll(selector), hit = null, best = Infinity;
        for (var i = 0; i < items.length; i++) {
            var r = items[i].getBoundingClientRect();
            var d = Math.hypot(x - (r.left + r.width / 2), y - (r.top + r.height / 2));
            if (d < Math.max(26, r.width * 0.8) && d < best) { best = d; hit = items[i]; }
        }
        return hit;
    },

    _startleBat(x, y) {
        var bat = this._nearest('.bat', x, y);
        if (!bat || !bat.animate) return;
        var svg = bat.querySelector('svg');
        var wings = bat.querySelectorAll('.bat-wing');
        var o = parseFloat(getComputedStyle(svg).opacity) || 1; // far bats are fainter: come back as faint as before
        for (var i = 0; i < wings.length; i++) wings[i].style.animationDuration = '70ms';
        svg.animate([
            { translate: '0 0', scale: '1', opacity: o },
            { translate: '70px -80px', scale: '0.45', opacity: 0, offset: 0.45 },
            { translate: '0 0', scale: '0.45', opacity: 0, offset: 0.5 },
            { translate: '0 0', scale: '1', opacity: o }
        ], { duration: 1800, easing: 'ease-in' }).onfinish = function () {
            for (var j = 0; j < wings.length; j++) wings[j].style.animationDuration = '';
        };
    },

    _popHeart(x, y) {
        var heart = this._nearest('.heart-float', x, y);
        if (!heart || !heart.animate) return;
        var r = heart.getBoundingClientRect();
        heart.querySelector('svg').animate([
            { scale: '1', opacity: 1 },
            { scale: '1.45', opacity: 1, offset: 0.18 },
            { scale: '0.2', opacity: 0, offset: 0.32 },
            { scale: '0.2', opacity: 0, offset: 0.7 },
            { scale: '1', opacity: 1 }
        ], { duration: 2000, easing: 'ease-out' });
        this._puff(r.left + r.width / 2, r.top + r.height / 2, 'is-sparkle');
    },

    _swingLantern(x, y) {
        var lantern = this._nearest('.lantern', x, y);
        if (!lantern || !lantern.animate) return;
        lantern.animate([
            { rotate: '0deg' }, { rotate: '16deg', offset: 0.18 }, { rotate: '-11deg', offset: 0.42 },
            { rotate: '6deg', offset: 0.66 }, { rotate: '-2deg', offset: 0.85 }, { rotate: '0deg' }
        ], { duration: 1800, easing: 'ease-out' });
    },

    _puff(x, y, kind) {
        var puff = document.createElement('span');
        puff.className = 'season-puff' + (kind ? ' ' + kind : '');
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

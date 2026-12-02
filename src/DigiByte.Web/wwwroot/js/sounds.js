// The wallet's two optional chimes (payment received, send confirmed). Off unless the user turns Sounds on in Settings;
// SoundService decides whether to call in here at all. Files are self-hosted under /audio, so the content policy
// (default-src 'self') already covers them.
window.sounds = (function () {
    var files = { receive: 'audio/receive.mp3', send: 'audio/send.mp3' };
    var players = null;
    var unlocked = false;
    var ctx = null;

    // Spec 037: a short seasonal flourish after the receive chime, synthesised (no extra files), quiet and under a
    // second. Notes are [frequency Hz, start s, length s]; each season picks a wave shape and a level.
    var FLOURISHES = {
        gift:     { wave: 'triangle', level: 0.05, notes: [[2637, 0, 0.18], [2093, 0.06, 0.18], [2637, 0.12, 0.18], [2349, 0.18, 0.18], [2637, 0.24, 0.2], [2093, 0.3, 0.3]] }, // sleigh bells
        glitter:  { wave: 'sine', level: 0.06, notes: [[1047, 0, 0.16], [1319, 0.07, 0.16], [1568, 0.14, 0.16], [2093, 0.21, 0.4]] },   // a rising sparkle
        envelope: { wave: 'sine', level: 0.09, notes: [[196, 0, 1.1], [294, 0, 0.9], [392, 0.02, 0.6]] },                                // a soft gong
        hearts:   { wave: 'sine', level: 0.07, notes: [[659, 0, 0.28], [880, 0.2, 0.42]] },                                              // two warm notes
        treat:    { wave: 'triangle', level: 0.06, notes: [[523, 0, 0.18], [494, 0.16, 0.18], [415, 0.32, 0.36]] }                     // a playful spooky slide
    };

    function audio() {
        if (ctx) return ctx;
        var AC = window.AudioContext || window.webkitAudioContext;
        if (!AC) return null;
        try { ctx = new AC(); } catch (e) { ctx = null; }
        return ctx;
    }

    function flourish(name) {
        var f = FLOURISHES[name];
        var c = f && audio();
        if (!c || c.state !== 'running') return;
        var t0 = c.currentTime + 0.35; // just after the receive chime begins
        f.notes.forEach(function (n) {
            var osc = c.createOscillator();
            var gain = c.createGain();
            osc.type = f.wave;
            osc.frequency.value = n[0];
            gain.gain.setValueAtTime(0.0001, t0 + n[1]);
            gain.gain.exponentialRampToValueAtTime(f.level, t0 + n[1] + 0.012);
            gain.gain.exponentialRampToValueAtTime(0.0001, t0 + n[1] + n[2]);
            osc.connect(gain);
            gain.connect(c.destination);
            osc.start(t0 + n[1]);
            osc.stop(t0 + n[1] + n[2] + 0.05);
        });
    }

    // Browsers only let a page play audio after the user has touched it, and some (iOS Safari) grant that per audio
    // element. A silent play inside a tap is what earns it, so a chime for a payment that arrives later can be heard.
    function unlock() {
        if (unlocked || !players) return;
        unlocked = true;
        try { var c = audio(); if (c && c.state === 'suspended') c.resume(); } catch (e) { }
        Object.keys(players).forEach(function (name) {
            var a = players[name];
            try {
                a.muted = true;
                var p = a.play();
                // A real chime may be asked for in the same tap (the send overlay opens on a button press): leave that
                // one playing instead of cutting it off.
                var reset = function () {
                    if (a.__wanted) { a.muted = false; return; }
                    a.pause(); a.currentTime = 0; a.muted = false;
                };
                if (p && p.then) p.then(reset, function () { a.muted = false; unlocked = false; });
                else reset();
            } catch (e) { a.muted = false; unlocked = false; }
        });
    }

    function onGesture() {
        unlock();
        if (unlocked) {
            document.removeEventListener('pointerdown', onGesture, true);
            document.removeEventListener('keydown', onGesture, true);
        }
    }

    return {
        // Loads the files and waits for the first tap or key press. Safe to call more than once.
        arm: function () {
            if (players) return;
            try {
                players = {};
                Object.keys(files).forEach(function (name) {
                    var a = new Audio(files[name]);
                    a.preload = 'auto';
                    a.addEventListener('ended', function () { a.__wanted = false; });
                    players[name] = a;
                });
                document.addEventListener('pointerdown', onGesture, true);
                document.addEventListener('keydown', onGesture, true);
            } catch (e) { players = null; }
        },
        // Plays one chime, then the season's flourish when one is named. Best effort: a browser that refuses (no tap
        // yet, no audio device) is ignored.
        play: function (name, season) {
            try {
                this.arm();
                var a = players && players[name];
                if (!a) return;
                a.__wanted = true;
                a.muted = false;
                a.currentTime = 0;
                var p = a.play();
                if (p && p.catch) p.catch(function () { a.__wanted = false; });
                if (season) flourish(season);
            } catch (e) { }
        }
    };
})();

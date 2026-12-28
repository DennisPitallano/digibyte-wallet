// Where this device is, for a pin (specs/048 FR-043). Only on a button press; the browser asks for permission itself.

/** @returns {{ lat, lon, metres }} `metres` is how far off it may be; or null when it isn't allowed or not known */
export const locate = () => new Promise(done => {
    if (!navigator.geolocation) { done(null); return; }
    navigator.geolocation.getCurrentPosition(
        ({ coords }) => done({ lat: coords.latitude, lon: coords.longitude, metres: Math.round(coords.accuracy ?? 0) }),
        () => done(null), { enableHighAccuracy: true, maximumAge: 0, timeout: 20_000 });
});

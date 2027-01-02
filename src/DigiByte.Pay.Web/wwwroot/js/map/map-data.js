// Reads the merchant map's background files (built by scripts/map/build-map-data.mjs) into GeoJSON for MapLibre.

function points(flat, scale) {
    const result = [];
    let x = 0, y = 0;
    for (let i = 0; i < flat.length; i += 2) result.push([(x += flat[i]) / scale, (y += flat[i + 1]) / scale]);
    return result;
}

const feature = (type, coordinates) => ({ type: 'Feature', properties: {}, geometry: { type, coordinates } });

/** Where the land was cut at the date line or closed around the pole. Not a coast. */
const isCut = (a, b) => (Math.abs(a[0]) === 180 && a[0] === b[0]) || (a[1] === -90 && b[1] === -90);

function coast(ring) {
    const lines = [];
    let line = [ring[0]];
    for (let i = 1; i < ring.length; i++) {
        if (isCut(ring[i - 1], ring[i])) {
            if (line.length > 1) lines.push(line);
            line = [];
        }
        line.push(ring[i]);
    }
    if (line.length > 1) lines.push(line);
    return lines;
}

/** @returns {{ land: object, lines: object }} land areas to fill, and coasts and country borders to draw */
export function readBorders({ scale, land, borders }) {
    const polygons = land.map(rings => rings.map(flat => {
        const ring = points(flat, scale);
        return [...ring, ring[0]];
    }));
    return {
        land: feature('MultiPolygon', polygons),
        lines: feature('MultiLineString', [...polygons.flat().flatMap(coast), ...borders.map(flat => points(flat, scale))]),
    };
}

/** The land of each country, with its two-letter code as `cc`. */
export function readCountries({ scale, countries }) {
    return {
        type: 'FeatureCollection',
        features: Object.entries(countries).map(([cc, land]) => ({ ...feature('MultiPolygon', land.map(rings => rings.map(flat => {
            const ring = points(flat, scale);
            return [...ring, ring[0]];
        }))), properties: { cc } })),
    };
}

/** Town labels, most important first; `size` runs from 1 (largest) to 6. */
export function readTowns({ scale, names, lon, lat, size }) {
    return {
        type: 'FeatureCollection',
        features: names.map((name, i) => ({
            type: 'Feature',
            id: i,
            properties: { name, size: +size[i], order: i },
            geometry: { type: 'Point', coordinates: [lon[i] / scale, lat[i] / scale] },
        })),
    };
}

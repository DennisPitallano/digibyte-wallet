// Reads the country shapes of world-atlas and cuts them at the date line, for the merchant map's files (scripts/map/README.md).

export const SCALE = 250; // steps per degree: about 450 m, finer than the source data

export function arcsOf(topology) {
    const { scale, translate } = topology.transform;
    return topology.arcs.map(arc => {
        let x = 0, y = 0;
        return arc.map(([dx, dy]) => [(x += dx) * scale[0] + translate[0], (y += dy) * scale[1] + translate[1]]);
    });
}

const arcPoints = (arcs, i) => (i < 0 ? [...arcs[~i]].reverse() : arcs[i]);
export const ringPoints = (arcs, ring) => ring.flatMap((i, n) => arcPoints(arcs, i).slice(n ? 1 : 0));
export const polygonsOf = g => (g.type === 'Polygon' ? [g.arcs] : g.type === 'MultiPolygon' ? g.arcs : (g.geometries ?? []).flatMap(polygonsOf));

/** Longitudes that keep counting past 180 instead of jumping to the other side. */
function unwrap(points) {
    let add = 0;
    return points.map(([x, y], i) => {
        if (i) {
            const d = x - points[i - 1][0];
            if (d > 180) add -= 360; else if (d < -180) add += 360;
        }
        return [x + add, y];
    });
}

function clip(points, edge, keepBelow) {
    const inside = p => (keepBelow ? p[0] <= edge : p[0] >= edge);
    const result = [];
    points.forEach((p, i) => {
        const q = points[(i + 1) % points.length];
        if (inside(p)) result.push(p);
        if (inside(p) !== inside(q)) result.push([edge, p[1] + (q[1] - p[1]) * (edge - p[0]) / (q[0] - p[0])]);
    });
    return result;
}

const windows = points => {
    const xs = points.map(p => p[0]);
    const first = Math.floor((Math.min(...xs) + 180 - 1e-9) / 360), last = Math.ceil((Math.max(...xs) + 180 + 1e-9) / 360) - 1;
    return Array.from({ length: Math.max(1, last - first + 1) }, (_, i) => (first + i) * 360);
};

const area = ring => Math.abs(ring.reduce((sum, [x, y], i) => {
    const [nx, ny] = ring[(i + 1) % ring.length];
    return sum + x * ny - nx * y;
}, 0)) / 2;

/** A ring as one or more rings that stay between 180 west and 180 east. */
export function splitRing(ring) {
    let points = unwrap(ring);
    const turn = points.at(-1)[0] - points[0][0];
    if (Math.abs(turn) > 180) points = [...points, [points.at(-1)[0], -90], [points[0][0], -90]]; // around the South Pole
    else points = points.slice(0, -1);
    return windows(points).map(shift => clip(clip(points, shift - 180, false), shift + 180, true).map(([x, y]) => [x - shift, y]))
        .filter(r => r.length > 2 && area(r) > 1e-3); // the source has empty slivers at the South Pole
}

export const inRing = ([x, y], ring) => ring.reduce((inside, a, i) => {
    const b = ring[(i + 1) % ring.length];
    return (a[1] > y) !== (b[1] > y) && x < a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) ? !inside : inside;
}, false);

/** A line as one or more lines that don't cross the date line. */
export function splitLine(line) {
    const points = unwrap(line), result = [];
    for (const shift of windows(points)) {
        let part = [];
        const flush = () => { if (part.length > 1) result.push(part); part = []; };
        points.forEach((p, i) => {
            const inside = p[0] >= shift - 180 && p[0] <= shift + 180;
            const prev = points[i - 1];
            if (prev && inside !== (prev[0] >= shift - 180 && prev[0] <= shift + 180)) {
                const edge = Math.max(p[0], prev[0]) > shift + 180 ? shift + 180 : shift - 180;
                const cut = [edge - shift, prev[1] + (p[1] - prev[1]) * (edge - prev[0]) / (p[0] - prev[0])];
                part.push(cut);
                if (!inside) flush();
            }
            if (inside) part.push([p[0] - shift, p[1]]);
        });
        flush();
    }
    return result;
}

/** Whole steps, `scale` to a degree, each as the difference from the point before; repeated points are dropped. */
export function encode(points, scale = SCALE) {
    let px = 0, py = 0;
    const flat = [];
    points.forEach(([lon, lat], i) => {
        const x = Math.round(lon * scale), y = Math.round(lat * scale);
        if (i && x === px && y === py) return;
        flat.push(x - px, y - py);
        [px, py] = [x, y];
    });
    return flat;
}

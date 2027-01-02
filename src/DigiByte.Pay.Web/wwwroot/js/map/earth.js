// The globe as it looks from space (specs/048 US6): photos of Earth by day and by night, drawn over the simple world map while the
// whole globe is in view, with a glow and a ring of marks around it. Zooming in fades to the simple map. All from this site.

const PICTURES = ['/data/map/earth-day.webp', '/data/map/earth-night.webp'];
/** The photos are sharp up to the first and gone from the second. */
export const PHOTO_UNTIL = 3.2, DRAWN_FROM = 4.4;
const ID = 'earth';
const COLUMNS = 192, ROWS = 96;
const RADIANS = Math.PI / 180;
const FADE_IN = 700;

/** A value for the photo, turning into the one for the simple map while zooming in. */
export const between = (photo, drawn) => ['interpolate', ['linear'], ['zoom'], PHOTO_UNTIL, photo, DRAWN_FROM, drawn];

/** The same at once, halfway. For text: text and its edge would both be grey on the way. */
export const either = (photo, drawn) => ['step', ['zoom'], photo, (PHOTO_UNTIL + DRAWN_FROM) / 2, drawn];

/** The globe's radius on the screen in pixels. The map library looks at it from one and a half times the map's height away. */
export function radiusOnScreen(lat, zoom, height) {
    const radius = 512 * 2 ** zoom / (2 * Math.PI) / Math.cos(lat * RADIANS), eye = 1.5 * height;
    return eye * radius / Math.sqrt((radius + eye) ** 2 - radius ** 2);
}

/** The zoom at which the globe has this radius on the screen. */
export function zoomFor(pixels, lat, height) {
    const eye = 1.5 * height, radius = (pixels ** 2 + pixels * Math.sqrt(pixels ** 2 + eye ** 2)) / eye;
    return Math.log2(radius * Math.cos(lat * RADIANS) * 2 * Math.PI / 512);
}

const VERTEX = `#version 300 es
in vec2 a_uv;
uniform mat4 u_matrix;
out vec2 v_uv;
out vec3 v_normal;
void main() {
    float lon = (a_uv.x * 2.0 - 1.0) * ${Math.PI}, lat = (0.5 - a_uv.y) * ${Math.PI};
    v_normal = vec3(sin(lon) * cos(lat), sin(lat), cos(lon) * cos(lat));
    v_uv = a_uv;
    gl_Position = u_matrix * vec4(v_normal, 1.0);
}`;

const FRAGMENT = `#version 300 es
precision highp float;
in vec2 v_uv;
in vec3 v_normal;
uniform sampler2D u_day, u_night;
uniform vec3 u_eye, u_sun;
uniform float u_opacity, u_shade;
out vec4 colour;
void main() {
    vec3 normal = normalize(v_normal);
    float over = dot(normal, u_eye) - 1.0;        // above the horizon when positive
    float edge = clamp(over / max(fwidth(over), 1e-5), 0.0, 1.0);
    if (edge <= 0.0) discard;
    vec3 day = texture(u_day, v_uv).rgb;
    float lights = texture(u_night, v_uv).r;
    vec3 view = normalize(u_eye - normal);
    float sun = dot(normal, u_sun);
    float lit = mix(1.0, smoothstep(-0.12, 0.42, sun), u_shade);
    // The night keeps enough of the land to recognise it.
    vec3 night = day * vec3(0.13, 0.17, 0.28) + vec3(1.0, 0.78, 0.45) * lights * 1.3;
    vec3 seen = mix(night, day * (0.9 + 0.22 * max(sun, 0.0)), lit);
    // Water shines a little where the sun would mirror in it.
    float water = smoothstep(0.05, 0.25, day.b - max(day.r, day.g) * 0.85);
    seen += vec3(0.5, 0.65, 0.8) * water * lit * u_shade * 0.35 * pow(max(dot(reflect(-u_sun, normal), view), 0.0), 18.0);
    // Air: thicker towards the edge.
    float air = pow(1.0 - max(dot(normal, view), 0.0), 3.2);
    seen = mix(seen, vec3(0.30, 0.68, 1.0), air * mix(0.3, 0.85, lit) * u_shade);
    float alpha = edge * u_opacity;
    colour = vec4(seen * alpha, alpha);
}`;

function shader(gl, type, source) {
    const made = gl.createShader(type);
    gl.shaderSource(made, source);
    gl.compileShader(made);
    return made;
}

async function picture(url) {
    const response = await fetch(url);
    if (!response.ok) throw new Error(`${url}: ${response.status}`);
    // Away from the page's own thread, which would otherwise stand still while it is unpacked.
    return createImageBitmap(await response.blob(), { colorSpaceConversion: 'none' });
}

const normal = ([x, y, z]) => { const l = Math.hypot(x, y, z); return [x / l, y / l, z / l]; };

/** Where the light comes from: always over the visitor's left shoulder, so the side with the glow stays where it is. */
export function sunFor(lat, lon) {
    const [a, o] = [lat * RADIANS, lon * RADIANS];
    const up = [Math.sin(o) * Math.cos(a), Math.sin(a), Math.cos(o) * Math.cos(a)];
    const east = [Math.cos(o), 0, -Math.sin(o)];
    const north = [-Math.sin(o) * Math.sin(a), Math.cos(a), -Math.cos(o) * Math.sin(a)];
    return normal(up.map((u, i) => 0.5 * u - 0.74 * east[i] + 0.38 * north[i]));
}

/** The layer itself: a ball with the photos on it. */
function ball(pictures, fadeIn) {
    let map, program, array, buffers, textures, at, since = null;
    return {
        id: ID, type: 'custom', renderingMode: '2d',
        onAdd(owner, gl) {
            map = owner;
            program = gl.createProgram();
            gl.attachShader(program, shader(gl, gl.VERTEX_SHADER, VERTEX));
            gl.attachShader(program, shader(gl, gl.FRAGMENT_SHADER, FRAGMENT));
            gl.linkProgram(program);
            if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(`earth: ${gl.getProgramInfoLog(program)}`);
            at = Object.fromEntries(['matrix', 'day', 'night', 'eye', 'sun', 'opacity', 'shade'].map(n => [n, gl.getUniformLocation(program, `u_${n}`)]));

            const points = new Float32Array((COLUMNS + 1) * (ROWS + 1) * 2), corners = new Uint16Array(COLUMNS * ROWS * 6);
            let p = 0, c = 0;
            for (let y = 0; y <= ROWS; y++) for (let x = 0; x <= COLUMNS; x++) { points[p++] = x / COLUMNS; points[p++] = y / ROWS; }
            for (let y = 0; y < ROWS; y++) for (let x = 0; x < COLUMNS; x++) {
                const i = y * (COLUMNS + 1) + x, below = i + COLUMNS + 1;
                corners.set([i, below, i + 1, i + 1, below, below + 1], c);
                c += 6;
            }
            array = gl.createVertexArray();
            gl.bindVertexArray(array);
            buffers = [gl.createBuffer(), gl.createBuffer()];
            gl.bindBuffer(gl.ARRAY_BUFFER, buffers[0]);
            gl.bufferData(gl.ARRAY_BUFFER, points, gl.STATIC_DRAW);
            gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, buffers[1]);
            gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, corners, gl.STATIC_DRAW);
            const uv = gl.getAttribLocation(program, 'a_uv');
            gl.enableVertexAttribArray(uv);
            gl.vertexAttribPointer(uv, 2, gl.FLOAT, false, 0, 0);
            gl.bindVertexArray(null);

            const fine = gl.getExtension('EXT_texture_filter_anisotropic');
            gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
            gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
            textures = pictures.map(image => {
                const texture = gl.createTexture();
                gl.bindTexture(gl.TEXTURE_2D, texture);
                gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image);
                gl.generateMipmap(gl.TEXTURE_2D);
                gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
                gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
                gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
                // Towards the edge the photo is seen from the side.
                if (fine) gl.texParameteri(gl.TEXTURE_2D, fine.TEXTURE_MAX_ANISOTROPY_EXT, 4);
                return texture;
            });
        },
        render(gl, { defaultProjectionData: { mainMatrix, clippingPlane: [x, y, z, w] } }) {
            const zoom = map.getZoom();
            if (zoom >= DRAWN_FROM) return;
            since ??= performance.now();
            const shown = fadeIn ? Math.min(1, (performance.now() - since) / FADE_IN) : 1;
            const { lng, lat } = map.getCenter();
            gl.useProgram(program);
            gl.bindVertexArray(array);
            gl.disable(gl.DEPTH_TEST);
            gl.disable(gl.CULL_FACE);
            for (const [i, texture] of textures.entries()) {
                gl.activeTexture(gl.TEXTURE0 + i);
                gl.bindTexture(gl.TEXTURE_2D, texture);
            }
            gl.uniform1i(at.day, 0);
            gl.uniform1i(at.night, 1);
            gl.uniformMatrix4fv(at.matrix, false, mainMatrix);
            // The plane through the horizon also says where the eye is.
            gl.uniform3f(at.eye, x / -w, y / -w, z / -w);
            gl.uniform3fv(at.sun, sunFor(lat, lng));
            gl.uniform1f(at.opacity, shown * Math.min(1, (DRAWN_FROM - zoom) / (DRAWN_FROM - PHOTO_UNTIL)));
            // Someone who comes closer wants to see the land, not its shadow.
            gl.uniform1f(at.shade, Math.min(1, Math.max(0, PHOTO_UNTIL - zoom)));
            gl.drawElements(gl.TRIANGLES, COLUMNS * ROWS * 6, gl.UNSIGNED_SHORT, 0);
            gl.bindVertexArray(null);
            if (shown < 1) map.triggerRepaint();
        },
        onRemove(_, gl) {
            gl.deleteProgram(program);
            gl.deleteVertexArray(array);
            buffers.forEach(b => gl.deleteBuffer(b));
            textures.forEach(t => gl.deleteTexture(t));
        },
    };
}

const SVG = 'http://www.w3.org/2000/svg';

/** The glow and the ring of marks, behind the map: outside the globe the map is see-through. */
function surround(map, hidden) {
    const ring = document.createElementNS(SVG, 'svg');
    ring.setAttribute('class', 'map-ring');
    ring.setAttribute('viewBox', '-120 -120 240 240');
    ring.setAttribute('aria-hidden', 'true');
    const marks = every => Array.from({ length: 120 }, (_, i) => i).filter(i => (i % 10 === 0) === (every === 10)).map(i => {
        const angle = i * 3 * RADIANS, [from, to] = every === 10 ? [110, 114.5] : [110, 112];
        return `M${(from * Math.sin(angle)).toFixed(2)} ${(-from * Math.cos(angle)).toFixed(2)}L${(to * Math.sin(angle)).toFixed(2)} ${(-to * Math.cos(angle)).toFixed(2)}`;
    }).join('');
    for (const [name, d] of [['map-ring-line', 'M0 -110A110 110 0 1 1 -0.01 -110'], ['map-ring-marks', marks(1)], ['map-ring-tens', marks(10)]]) {
        const path = document.createElementNS(SVG, 'path');
        path.setAttribute('class', name);
        path.setAttribute('d', d);
        ring.append(path);
    }
    const glow = document.createElement('div');
    glow.className = 'map-glow';
    map.getContainer().prepend(glow, ring);
    let height;
    const measure = () => { height = map.getContainer().clientHeight; };
    const place = () => {
        const zoom = map.getZoom(), centre = map.getCenter();
        const r = radiusOnScreen(centre.lat, zoom, height), { x, y } = map.project(centre);
        for (const element of [glow, ring]) {
            element.style.transform = `translate(${x}px, ${y}px) scale(${r / 100})`;
            element.style.opacity = hidden() ? 0 : Math.min(1, Math.max(0, PHOTO_UNTIL - zoom));
        }
    };
    // Turning by itself changes neither its size nor its place.
    map.on('move', e => { if (!e.turning) place(); });
    map.on('resize', () => { measure(); place(); });
    measure();
    place();
}

/**
 * Loads the photos and puts them on the globe, under the layer `above`. Without them, or when the visitor's browser asks to save data,
 * the simple map stays.
 * @param hidden tells whether the flat view is on, which has no glow around it
 * @param onReady called when they are there, also again after the browser took the drawing memory away and gave it back
 */
export async function addEarth(map, above, { still, hidden, onReady }) {
    surround(map, hidden);
    if (navigator.connection?.saveData) return;
    let gone = false;
    map.on('remove', () => { gone = true; });
    let pictures;
    try { pictures = await Promise.all(PICTURES.map(picture)); } catch { return; }
    const add = fadeIn => {
        if (gone || map.getLayer(ID)) return;
        map.addLayer(ball(pictures, fadeIn), above);
        onReady(fadeIn ? FADE_IN : 0);
    };
    // The library puts back its own layers by itself, but not this one.
    map.on('webglcontextrestored', () => { if (map.isStyleLoaded()) add(false); else map.once('idle', () => add(false)); });
    add(!still);
}

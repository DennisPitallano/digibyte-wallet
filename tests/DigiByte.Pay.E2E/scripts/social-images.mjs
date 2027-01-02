// Draws the pictures shown when a DigiPay link is shared (Components/Shared/SocialTags.razor), 1200 x 630.
// Run from tests/DigiByte.Pay.E2E: node scripts/social-images.mjs [one of their names]   (PW_CHANNEL=msedge uses the installed Edge)
// The map shows no pins but DigiPay's own mark: places on it must never be invented.
import { chromium } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const web = resolve(root, 'src/DigiByte.Pay.Web/wwwroot');
const logo = (await readFile(resolve(web, 'digipay-logo.svg'), 'utf8')).replace(/^<\?xml.*?\?>/, '');
const font = (await readFile(resolve(root, 'src/DigiByte.UI/wwwroot/fonts/inter-latin-wght-normal.woff2'))).toString('base64');
const photo = async name => `data:image/webp;base64,${(await readFile(resolve(web, `data/map/earth-${name}.webp`))).toString('base64')}`;
const photos = [await photo('day'), await photo('night')];

/** In the browser: the globe of js/map/earth.js from straight above 15° east, 25° north, with the same light. */
async function drawGlobe([day, night]) {
    const pixels = async src => {
        const image = new Image();
        image.src = src;
        await image.decode();
        const c = Object.assign(document.createElement('canvas'), { width: image.width, height: image.height }).getContext('2d');
        c.drawImage(image, 0, 0);
        return c.getImageData(0, 0, image.width, image.height);
    };
    const [light, dark] = [await pixels(day), await pixels(night)];
    const canvas = document.querySelector('.globe'), c = canvas.getContext('2d'), size = canvas.width, R = size * 0.42, out = c.createImageData(size, size);
    const [LON, LAT] = [15 * Math.PI / 180, 25 * Math.PI / 180], step = (from, to, v) => { const t = Math.min(1, Math.max(0, (v - from) / (to - from))); return t * t * (3 - 2 * t); };
    const sun = [-0.74, 0.38, 0.5].map(v => v / Math.hypot(0.74, 0.38, 0.5));
    for (let py = 0; py < size; py++) for (let px = 0; px < size; px++) {
        const x = (px + 0.5 - size / 2) / R, y = (size / 2 - py - 0.5) / R, far = Math.hypot(x, y), at = (py * size + px) * 4;
        if (far >= 1) continue;
        const z = Math.sqrt(1 - far * far), lat = Math.asin(y * Math.cos(LAT) + z * Math.sin(LAT)), lon = LON + Math.atan2(x, z * Math.cos(LAT) - y * Math.sin(LAT));
        const u = ((lon / (2 * Math.PI) + 0.5) % 1 + 1) % 1, v = 0.5 - lat / Math.PI;
        const from = (Math.min(light.height - 1, Math.floor(v * light.height)) * light.width + Math.floor(u * light.width)) * 4;
        const lit = step(-0.12, 0.42, x * sun[0] + y * sun[1] + z * sun[2]), air = (1 - z) ** 3.2 * (0.3 + 0.55 * lit), lamp = dark.data[from] / 255 * 1.3;
        [[0.13, 1, 0.3], [0.17, 0.78, 0.68], [0.28, 0.45, 1]].forEach(([dim, glow, sky], i) => {
            const value = light.data[from + i] / 255, seen = (value * dim + lamp * glow) * (1 - lit) + value * 1.05 * lit;
            out.data[at + i] = (seen * (1 - air) + sky * air) * 255;
        });
        out.data[at + 3] = Math.min(1, (1 - far) * R) * 255;
    }
    c.putImageData(out, 0, 0);
}
const globe = '<div class="glow"></div><canvas class="globe" width="1200" height="1200"></canvas>';

const page = (title, text, picture) => `<!doctype html><style>
    @font-face { font-family: Inter; src: url(data:font/woff2;base64,${font}); font-weight: 100 900; }
    * { box-sizing: border-box; margin: 0; }
    body { width: 1200px; height: 630px; overflow: hidden; position: relative; font-family: Inter; color: #fff; background: linear-gradient(135deg, #0052a3, #001529 75%); }
    main { position: absolute; left: 72px; top: 64px; bottom: 64px; width: 640px; display: flex; flex-direction: column; justify-content: space-between; }
    .brand { display: flex; align-items: center; gap: 20px; font-size: 40px; font-weight: 700; } .brand svg { width: 72px; height: 72px; }
    h1 { font-size: 76px; line-height: 1.08; letter-spacing: -2px; font-weight: 800; } p { font-size: 32px; line-height: 1.35; color: #dbe7f3; }
    .globe { position: absolute; width: 680px; height: 680px; right: -150px; top: 0; }
    .glow { position: absolute; width: 760px; height: 760px; right: -190px; top: -40px; background: radial-gradient(circle closest-side, rgba(64, 156, 255, 0.95) 74%, rgba(64, 156, 255, 0.35) 80%, transparent); } .big svg { position: absolute; width: 330px; height: 330px; right: 90px; top: 150px; }
    </style><main><div class="brand">${logo}DigiPay</div><h1>${title}</h1><p>${text}</p></main>${picture}`;

const browser = await chromium.launch({ channel: process.env.PW_CHANNEL });
const tab = await browser.newPage({ viewport: { width: 1200, height: 630 } });
for (const [name, html] of [
    ['share-map', page('Places that take DigiByte', 'Find shops, cafes and services on the world map.', globe)],
    ['share-digipay', page('Accept DigiByte', 'Online, at the counter or by invoice. Paid straight to your own wallet.', `<div class="big">${logo.replaceAll('digipayBg', 'big')}</div>`)],
]) {
    if (process.argv[2] && process.argv[2] !== name) continue;
    await tab.setContent(html);
    await tab.evaluate(() => document.fonts.ready);
    if (html.includes(globe)) await tab.evaluate(drawGlobe, photos);
    // A photo is half the size as a JPEG; what shares links knows both.
    await tab.screenshot({ path: resolve(web, 'images', `${name}.jpg`), type: 'jpeg', quality: 86 });
}
await browser.close();

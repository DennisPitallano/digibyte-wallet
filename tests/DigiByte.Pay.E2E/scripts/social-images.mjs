// Draws the pictures shown when a DigiPay link is shared (Components/Shared/SocialTags.razor), 1200 x 630.
// Run from tests/DigiByte.Pay.E2E: node scripts/social-images.mjs   (PW_CHANNEL=msedge uses the installed Edge)
// The map shows no pins but DigiPay's own mark: places on it must never be invented.
import { chromium } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const web = resolve(root, 'src/DigiByte.Pay.Web/wwwroot');
const logo = (await readFile(resolve(web, 'digipay-logo.svg'), 'utf8')).replace(/^<\?xml.*?\?>/, '');
const font = (await readFile(resolve(root, 'src/DigiByte.UI/wwwroot/fonts/inter-latin-wght-normal.woff2'))).toString('base64');
const { scale, land } = JSON.parse(await readFile(resolve(web, 'data/map/borders-small.json'), 'utf8'));

// The globe seen from above 15° east, 25° north.
const [LON, LAT, R] = [15 * Math.PI / 180, 25 * Math.PI / 180, 290];
function project(lon, lat) {
    const [l, p] = [lon * Math.PI / 180 - LON, lat * Math.PI / 180];
    const x = Math.cos(p) * Math.sin(l);
    const y = Math.cos(LAT) * Math.sin(p) - Math.sin(LAT) * Math.cos(p) * Math.cos(l);
    const z = Math.sin(LAT) * Math.sin(p) + Math.cos(LAT) * Math.cos(p) * Math.cos(l);
    if (z >= 0) return [x * R, -y * R];
    const d = Math.hypot(x, y) || 1; // behind the globe: onto its edge
    return [x / d * R, -y / d * R];
}
function path(ring) {
    let [x, y] = [0, 0];
    const points = [];
    for (let i = 0; i < ring.length; i += 2) {
        x += ring[i]; y += ring[i + 1];
        points.push(project(x / scale, y / scale).map(n => n.toFixed(1)).join(' '));
    }
    return `M${points.join('L')}Z`;
}
const globe = `<svg class="globe" viewBox="-300 -300 600 600"><circle r="${R}" fill="#0b3b78"/>
    <path d="${land.flat().map(path).join('')}" fill="#dbe7f3" fill-rule="evenodd"/><circle r="${R}" fill="none" stroke="#80b3ff" stroke-width="3"/></svg>`;

const page = (title, text, picture) => `<!doctype html><style>
    @font-face { font-family: Inter; src: url(data:font/woff2;base64,${font}); font-weight: 100 900; }
    * { box-sizing: border-box; margin: 0; }
    body { width: 1200px; height: 630px; overflow: hidden; position: relative; font-family: Inter; color: #fff; background: linear-gradient(135deg, #0052a3, #001529 75%); }
    main { position: absolute; left: 72px; top: 64px; bottom: 64px; width: 640px; display: flex; flex-direction: column; justify-content: space-between; }
    .brand { display: flex; align-items: center; gap: 20px; font-size: 40px; font-weight: 700; } .brand svg { width: 72px; height: 72px; }
    h1 { font-size: 76px; line-height: 1.08; letter-spacing: -2px; font-weight: 800; } p { font-size: 32px; line-height: 1.35; color: #dbe7f3; }
    .globe { position: absolute; width: 600px; height: 600px; right: -110px; top: 40px; } .big svg { position: absolute; width: 330px; height: 330px; right: 90px; top: 150px; }
    </style><main><div class="brand">${logo}DigiPay</div><h1>${title}</h1><p>${text}</p></main>${picture}`;

const browser = await chromium.launch({ channel: process.env.PW_CHANNEL });
const tab = await browser.newPage({ viewport: { width: 1200, height: 630 } });
for (const [name, html] of [
    ['share-map', page('Places that take DigiByte', 'Find shops, cafes and services on the world map.', globe)],
    ['share-digipay', page('Accept DigiByte', 'Online, at the counter or by invoice. Paid straight to your own wallet.', `<div class="big">${logo.replaceAll('digipayBg', 'big')}</div>`)],
]) {
    await tab.setContent(html);
    await tab.evaluate(() => document.fonts.ready);
    await tab.screenshot({ path: resolve(web, 'images', `${name}.png`) });
}
await browser.close();

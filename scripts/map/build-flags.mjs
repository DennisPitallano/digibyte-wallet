// Makes the small flags of the merchant map: node scripts/map/build-flags.mjs <unpacked flag-icons package>
// From https://github.com/lipis/flag-icons (MIT). Needs the browser of tests/DigiByte.Pay.E2E; PW_CHANNEL=msedge uses the installed Edge.
import { copyFileSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join } from 'node:path';

const { chromium } = createRequire(new URL('../../tests/DigiByte.Pay.E2E/package.json', import.meta.url))('@playwright/test');
const from = process.argv[2], out = new URL('../../src/DigiByte.Pay.Web/wwwroot/images/flags/', import.meta.url);
const flags = readdirSync(join(from, 'flags/4x3')).filter(f => /^[a-z]{2}\.svg$/.test(f) && f !== 'xx.svg')
    .map(f => [f.slice(0, 2), `data:image/svg+xml;base64,${readFileSync(join(from, 'flags/4x3', f)).toString('base64')}`]);
const browser = await chromium.launch({ channel: process.env.PW_CHANNEL });
const page = await browser.newPage();
mkdirSync(out, { recursive: true });
// Nothing in these files may ask for anything.
await page.route(/^https?:/, r => r.abort());
const made = await page.evaluate(all => Promise.all(all.map(async ([cc, src]) => {
    const image = new Image(), canvas = Object.assign(document.createElement('canvas'), { width: 80, height: 60 });
    image.src = src;
    await image.decode();
    canvas.getContext('2d').drawImage(image, 0, 0, 80, 60);
    return [cc, canvas.toDataURL('image/webp', 0.82).split(',')[1]];
})), flags);
await browser.close();
let total = 0;
for (const [cc, data] of made) {
    const bytes = Buffer.from(data, 'base64');
    total += bytes.length;
    writeFileSync(new URL(`${cc}.webp`, out), bytes);
}
copyFileSync(join(from, 'LICENSE'), new URL('LICENSE.txt', out));
console.log(`${made.length} flags, ${(total / 1024).toFixed(0)} KB`);

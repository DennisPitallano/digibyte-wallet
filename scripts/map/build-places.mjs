// Builds the place list Pay.Api searches: node scripts/map/build-places.mjs [folder with downloads]
// Tab-separated, compressed, largest first: name, other spellings (|), region, country code, latitude, longitude, time zone,
// population. Rows without a region and time zone are countries. Data: GeoNames, CC BY 4.0.
import { writeFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { places, source } from './sources.mjs';

const lines = text => text.toString('utf8').split('\n').filter(l => l && !l.startsWith('#')).map(l => l.trimEnd().split('\t'));
const regions = new Map(lines(await source('admin1CodesASCII.txt')).map(c => [c[0], c[1]]));
const list = (await places('cities5000.zip')).filter(p => p.feature !== 'PPLX' && p.timeZone);

const plain = s => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
function spellings(p) {
    const seen = new Set([plain(p.name)]);
    return p.alternates.filter(a => {
        const key = plain(a);
        // Three capitals are airport codes.
        if (a.length < 2 || a.length > 40 || /^[A-Z]{3}$/.test(a) || /[|\t]/.test(a) || seen.has(key)) return false;
        seen.add(key);
        return true;
    });
}

/** The middle of a country's towns, weighted by people, worked out on the globe so the date line doesn't matter. */
function middle(towns) {
    let x = 0, y = 0, z = 0;
    for (const t of towns) {
        const lat = t.lat * Math.PI / 180, lon = t.lon * Math.PI / 180, w = Math.max(1, t.population);
        x += w * Math.cos(lat) * Math.cos(lon); y += w * Math.cos(lat) * Math.sin(lon); z += w * Math.sin(lat);
    }
    return [Math.atan2(z, Math.hypot(x, y)) * 180 / Math.PI, Math.atan2(y, x) * 180 / Math.PI];
}

const byCountry = Map.groupBy(list, p => p.country);
const rows = [
    ...lines(await source('countryInfo.txt')).filter(c => byCountry.has(c[0])).map(c => {
        const [lat, lon] = middle(byCountry.get(c[0]));
        return [c[4], '', '', c[0], lat.toFixed(3), lon.toFixed(3), '', c[7]];
    }),
    ...list.map(p => [p.name, spellings(p).join('|'), regions.get(`${p.country}.${p.admin1}`) ?? '', p.country,
        p.lat.toFixed(4), p.lon.toFixed(4), p.timeZone, p.population]),
];
const text = rows.map(r => r.join('\t')).join('\n') + '\n';
const packed = gzipSync(text, { level: 9 });
writeFileSync(new URL('../../src/DigiByte.Pay.Api/Resources/places.tsv.gz', import.meta.url), packed);
console.log(`${rows.length} places, ${(Buffer.byteLength(text) / 1024 / 1024).toFixed(1)} MB, ${(packed.length / 1024 / 1024).toFixed(1)} MB compressed`);

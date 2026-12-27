// Downloads and reads the public data behind the merchant map (specs/048-merchant-map). Files are kept in a folder outside the
// repository and only fetched when missing: scripts/map/README.md.
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { inflateRawSync } from 'node:zlib';

const urls = {
    'countries-110m.json': 'https://cdn.jsdelivr.net/npm/world-atlas@2.0.2/countries-110m.json',
    'countries-50m.json': 'https://cdn.jsdelivr.net/npm/world-atlas@2.0.2/countries-50m.json',
    'cities15000.zip': 'https://download.geonames.org/export/dump/cities15000.zip',
    'cities5000.zip': 'https://download.geonames.org/export/dump/cities5000.zip',
    'countryInfo.txt': 'https://download.geonames.org/export/dump/countryInfo.txt',
    'admin1CodesASCII.txt': 'https://download.geonames.org/export/dump/admin1CodesASCII.txt',
};

export async function source(name, folder = process.argv[2] ?? join(tmpdir(), 'digipay-map-sources')) {
    const file = join(folder, name);
    if (!existsSync(file)) {
        mkdirSync(folder, { recursive: true });
        const response = await fetch(urls[name], { signal: AbortSignal.timeout(60_000) });
        if (!response.ok) throw new Error(`${urls[name]} answered ${response.status}`);
        writeFileSync(file, Buffer.from(await response.arrayBuffer()));
    }
    return readFileSync(file);
}

/** The first file inside a zip, as text. */
export function unzipText(zip) {
    let end = zip.length - 22;
    while (end >= 0 && zip.readUInt32LE(end) !== 0x06054b50) end--;
    if (end < 0) throw new Error('not a zip file');
    const entry = zip.readUInt32LE(end + 16);
    const method = zip.readUInt16LE(entry + 10), size = zip.readUInt32LE(entry + 20), local = zip.readUInt32LE(entry + 42);
    const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
    const data = zip.subarray(start, start + size);
    return (method === 0 ? data : inflateRawSync(data)).toString('utf8');
}

/** GeoNames places, largest first (columns: https://download.geonames.org/export/dump/readme.txt). */
export async function places(name) {
    return unzipText(await source(name)).split('\n').filter(Boolean).map(line => {
        const c = line.split('\t');
        return {
            name: c[1], alternates: c[3].split(',').filter(Boolean), lat: +c[4], lon: +c[5], feature: c[7],
            country: c[8], admin1: c[10], population: +c[14], timeZone: c[17],
        };
    }).sort((a, b) => b.population - a.population || (a.name < b.name ? -1 : 1));
}

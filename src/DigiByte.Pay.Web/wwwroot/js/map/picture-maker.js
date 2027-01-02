// Makes the picture a merchant picked small enough for the merchant map (specs/048 contracts/ui.md), in the browser. Drawing it again
// also leaves out what a phone hides in a photo, such as where it was taken. The API checks both once more.

/** The sizes the API takes (MapPictureRules). */
export const KINDS = {
    logo: { width: 256, height: 256, most: 40_000 },
    photo: { width: 800, height: 450, most: 120_000 },
};
const LARGEST_FILE = 30_000_000;

/** Where a picture goes: a logo whole, with a little room around it; a photo filling everything, its edges cut off. */
export function placeIn({ width, height }, box, whole) {
    const room = whole ? 0.92 : 1;
    const scale = (whole ? Math.min : Math.max)(box.width * room / width, box.height * room / height);
    const [w, h] = [width * scale, height * scale];
    return { x: (box.width - w) / 2, y: (box.height - h) / 2, width: w, height: h };
}

async function open(file) {
    const url = URL.createObjectURL(file);
    try {
        const picture = new Image();
        picture.src = url;
        await picture.decode();
        // A drawing (SVG) may not say how large it is.
        return { picture, width: picture.naturalWidth || 512, height: picture.naturalHeight || 512 };
    } finally { URL.revokeObjectURL(url); }
}

/** Opens the device's own file window; the button is easier to reach and to read than the browser's file field. */
export const pick = input => input.click();

/** @returns {Promise<Uint8Array>} a JPEG; fails with "too_large" or "unreadable" */
export async function make(input, kind) {
    const file = input.files?.[0], box = KINDS[kind];
    // So that picking the same file again counts as a change.
    const clear = () => { input.value = ''; };
    if (!file) throw new Error('unreadable');
    if (file.size > LARGEST_FILE) { clear(); throw new Error('too_large'); }
    let source;
    try { source = await open(file); } catch { throw new Error('unreadable'); } finally { clear(); }

    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [box.width, box.height];
    const pen = canvas.getContext('2d');
    pen.fillStyle = '#ffffff';
    pen.fillRect(0, 0, box.width, box.height);
    pen.imageSmoothingQuality = 'high';
    const at = placeIn(source, box, kind === 'logo');
    pen.drawImage(source.picture, at.x, at.y, at.width, at.height);
    for (const quality of [0.86, 0.75, 0.6, 0.45, 0.3]) {
        const blob = await new Promise(done => canvas.toBlob(done, 'image/jpeg', quality));
        if (blob && blob.size <= box.most) return new Uint8Array(await blob.arrayBuffer());
    }
    throw new Error('unreadable');
}

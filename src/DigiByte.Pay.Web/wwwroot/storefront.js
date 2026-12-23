// Browser-side helpers for the storefront QR sign and the store pay page (specs/045).
(function () {
    'use strict';

    const LOGO_TYPES = ['image/png', 'image/jpeg', 'image/webp'];
    const LOGO_MAX_BYTES = 5 * 1024 * 1024;
    const LOGO_MAX_SIDE = 600;
    const DPI = 300;
    const FONT = '/_content/DigiByte.UI/fonts/inter-latin-wght-normal.woff2';

    const key = storeId => 'digipay.storefront.' + storeId;

    // Why a chosen file can't be a logo, or null when it can. SVG is refused: it can carry scripts and outside links.
    function logoProblem(file) {
        if (!file) return 'No file was chosen.';
        if (!LOGO_TYPES.includes(file.type)) return 'Choose a PNG, JPEG or WebP image.';
        if (file.size > LOGO_MAX_BYTES) return 'That image is over 5 MB. Choose a smaller one.';
        return null;
    }

    const read = storeId => {
        try { return window.localStorage.getItem(key(storeId)) || ''; } catch { return ''; }
    };

    const save = (storeId, json) => {
        try { window.localStorage.setItem(key(storeId), json); return true; } catch { return false; }
    };

    // The sheet in pixels at 300 dpi.
    const pixelSize = (widthMm, heightMm) => ({
        width: Math.round(widthMm / 25.4 * DPI),
        height: Math.round(heightMm / 25.4 * DPI)
    });

    function fileName(storeName, format) {
        const slug = String(storeName).normalize('NFKD').replace(/[\u0300-\u036f]/g, '')
            .toLowerCase().replace(/[^\p{L}\p{N}]+/gu, '-').replace(/^-+|-+$/g, '').slice(0, 40);
        return `storefront-${slug || 'store'}-${format}.png`;
    }

    // .NET reads these as streams, so a logo isn't limited by the size of one interop message. Return the bytes
    // themselves: Blazor makes the stream reference from what it gets back.
    const stream = text => new TextEncoder().encode(text);

    function imageFrom(url) {
        return new Promise((resolve, reject) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => reject(new Error('image'));
            image.src = url;
        });
    }

    function dataUrlOf(blob) {
        return new Promise((resolve, reject) => {
            const reader = new FileReader();
            reader.onload = () => resolve(reader.result);
            reader.onerror = () => reject(reader.error);
            reader.readAsDataURL(blob);
        });
    }

    async function readLogo(input) {
        const file = input && input.files && input.files[0];
        const problem = logoProblem(file);
        if (input) input.value = '';
        if (problem) return stream(JSON.stringify({ error: problem }));
        const url = URL.createObjectURL(file);
        try {
            const image = await imageFrom(url);
            const scale = Math.min(1, LOGO_MAX_SIDE / Math.max(image.naturalWidth, image.naturalHeight));
            const canvas = document.createElement('canvas');
            canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
            canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
            canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
            // WebP keeps transparency and stays small; a browser that can't write it gives PNG.
            return stream(JSON.stringify({ dataUrl: canvas.toDataURL('image/webp', 0.92) }));
        } catch {
            return stream(JSON.stringify({ error: "That image couldn't be read. Try another file." }));
        } finally {
            URL.revokeObjectURL(url);
        }
    }

    // A canvas can't draw an SVG that points outside itself, so the font and pictures go inside it first.
    async function selfContained(svg) {
        const copy = svg.cloneNode(true);
        const fetched = async path => dataUrlOf(await (await fetch(path)).blob());
        for (const image of copy.querySelectorAll('image')) {
            const href = image.getAttribute('href');
            if (href && !href.startsWith('data:')) image.setAttribute('href', await fetched(href));
        }
        const style = document.createElementNS('http://www.w3.org/2000/svg', 'style');
        style.textContent = `@font-face{font-family:'Inter';font-weight:100 900;src:url(${await fetched(FONT)}) format('woff2');}`;
        copy.insertBefore(style, copy.firstChild);
        return copy;
    }

    async function downloadPng(storeName, format) {
        const svg = document.querySelector('.storefront-sheet svg');
        if (!svg) throw new Error('no sign');
        const box = svg.viewBox.baseVal;
        const size = pixelSize(box.width, box.height);
        const copy = await selfContained(svg);
        copy.setAttribute('width', size.width);
        copy.setAttribute('height', size.height);
        const url = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(copy)], { type: 'image/svg+xml' }));
        try {
            const image = await imageFrom(url);
            const canvas = document.createElement('canvas');
            canvas.width = size.width;
            canvas.height = size.height;
            const context = canvas.getContext('2d');
            context.fillStyle = '#ffffff';
            context.fillRect(0, 0, size.width, size.height);
            context.drawImage(image, 0, 0, size.width, size.height);
            const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
            if (!blob) throw new Error('canvas');
            const link = document.createElement('a');
            link.href = URL.createObjectURL(blob);
            link.download = fileName(storeName, format);
            document.body.appendChild(link);
            link.click();
            setTimeout(() => { link.remove(); URL.revokeObjectURL(link.href); }, 0);
        } finally {
            URL.revokeObjectURL(url);
        }
    }

    window.digipayStorefront = {
        // Whether this tab is on screen; the payments list only asks for new payments while it is.
        visible: () => document.visibilityState === 'visible',
        load: storeId => stream(read(storeId)),
        save,
        readLogo,
        print: () => window.print(),
        downloadPng,
        // For tests (tests/js/storefront.test.mjs).
        read, logoProblem, pixelSize, fileName
    };
})();

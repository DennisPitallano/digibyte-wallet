// Digi-ID: send a signed sign-in straight from this device. Used only when the site's firewall blocked the wallet's server (the proxy
// says "site firewall"): the request then comes from the user's own connection, like a native Digi-ID wallet.
//
// It is a CORS "simple request" (POST, text/plain, no credentials), so the browser sends it without a preflight the site would have to
// answer. The price is an opaque reply: the wallet cannot read whether the site accepted it, only whether it was delivered.
window.digiIdDevice = {
    /** Returns true when the request reached the site (any reply), false when it could not be sent at all. */
    send: async function (callbackUrl, address, uri, signature) {
        try {
            const url = new URL(callbackUrl);
            if (url.protocol !== 'https:') return false;
            await fetch(url.href, {
                method: 'POST',
                mode: 'no-cors',
                credentials: 'omit',
                cache: 'no-store',
                referrerPolicy: 'no-referrer',
                headers: { 'Content-Type': 'text/plain' },
                body: JSON.stringify({ address: address, uri: uri, signature: signature }),
            });
            return true;
        } catch (e) {
            return false;
        }
    },
};

// Browser-side helpers for the storefront QR sign and the store pay page (specs/045).
window.digipayStorefront = {
    // Whether this tab is on screen; the payments list only asks for new payments while it is.
    visible: () => document.visibilityState === 'visible'
};

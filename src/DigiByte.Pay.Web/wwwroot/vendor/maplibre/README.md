# MapLibre GL JS 6.23.1

Unchanged copies from the npm package `maplibre-gl@6.23.1` (BSD-3-Clause, see `LICENSE.txt`), used by the merchant map
(specs/048-merchant-map). `maplibre-gl.mjs` loads `maplibre-gl-worker.mjs` from its own folder, so keep them together.

- Package integrity: `sha512-9vAWeyIugeEHxp64//YDmnQmM7jEBzpxrw6iZVqwYrDo8BSz1/9H5Dy3OzlaizwDVaZEXP5pf3BvNHZOlkMm9Q==`
- To update: `npm pack maplibre-gl@<version>`, copy the same four files, and change the version here.
- This folder is `vendor`, not `lib`: `.dockerignore` leaves `wwwroot/lib` out of the published site.

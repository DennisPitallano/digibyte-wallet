# Map data

Builds the data behind the DigiPay merchant map (specs/048-merchant-map). Needs Node 22; nothing to install.

```powershell
node scripts/map/build-map-data.mjs
```

```powershell
node scripts/map/build-places.mjs
```

The first writes the map background to `src/DigiByte.Pay.Web/wwwroot/data/map/`, the second the place list to
`src/DigiByte.Pay.Api/Resources/places.tsv.gz`. Downloads are kept in `digipay-map-sources` in the temp folder, or in a folder given as
the first argument; delete them to get newer data. GeoNames changes daily, so a rebuild changes the files slightly.

Sources: [Natural Earth](https://www.naturalearthdata.com/) through [world-atlas](https://github.com/topojson/world-atlas) 2.0.2 (public
domain) and [GeoNames](https://www.geonames.org/) (CC BY 4.0, credit required).

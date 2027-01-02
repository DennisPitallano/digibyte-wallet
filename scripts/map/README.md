# Map data

Builds the data behind the DigiPay merchant map (specs/048-merchant-map). Needs Node 22; nothing to install.

```powershell
node scripts/map/build-map-data.mjs
```

```powershell
node scripts/map/build-places.mjs
```

```powershell
node scripts/map/build-countries.mjs
```

The last writes the countries of the flat view, `countries.json`, next to the map background. The first writes the map background to `src/DigiByte.Pay.Web/wwwroot/data/map/`, the second the place list to
`src/DigiByte.Pay.Api/Resources/places.tsv.gz`. Downloads are kept in `digipay-map-sources` in the temp folder, or in a folder given as
the first argument; delete them to get newer data. GeoNames changes daily, so a rebuild changes the files slightly.

The photos of Earth on the globe are built apart, and only when their look should change. This needs Python with Pillow and numpy, and a
folder with two pictures from NASA, saved as `day.jpg` and `night.jpg`:

- [Blue Marble Next Generation, December](https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bmng-topography-bathymetry/december/world.topo.bathy.200412.3x5400x2700.jpg) (2.6 MB)
- [Black Marble 2016](https://assets.science.nasa.gov/content/dam/science/esd/eo/images/imagerecords/144000/144898/BlackMarble_2016_01deg.jpg) (0.8 MB)

```powershell
python scripts/map/build-earth.py <folder>
```

Sources: [Natural Earth](https://www.naturalearthdata.com/) through [world-atlas](https://github.com/topojson/world-atlas) 2.0.2 (public
domain) and [GeoNames](https://www.geonames.org/) (CC BY 4.0, credit required).

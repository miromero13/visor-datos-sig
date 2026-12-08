/* map-osm-helper.js - design assets only.
 * © OpenStreetMap contributors (ODbL) - https://www.openstreetmap.org/copyright
 * Snapshot: 2026-12-08T03:31:31Z */
var OSM_EXTENTS = {
  "ciudad": {west: -63.24, north: -17.72, mx: 105996.9817, my: 110574.0000, viewBox: [0, 0, 14840, 15480]},
  "piloto_plan3000": {west: -63.148, north: -17.812, mx: 105972.0215, my: 110574.0000, viewBox: [0, 0, 4769, 4423]},
};
/* toXY(extent, lon, lat) -> [x, y] in the SVG viewBox units of that extent. */
function toXY(extent, lon, lat) {
  var e = OSM_EXTENTS[extent];
  return [(lon - e.west) * e.mx, (e.north - lat) * e.my];
}
function toXY_ciudad(lon, lat) { return toXY("ciudad", lon, lat); }
function toXY_piloto_plan3000(lon, lat) { return toXY("piloto_plan3000", lon, lat); }

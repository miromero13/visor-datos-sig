#!/usr/bin/env python3
"""Generate inline-ready SVG/JSON map assets from OpenStreetMap Overpass JSON.

DESIGN ASSETS ONLY: this script produces static snapshots for design artboards.
It is not part of the product and is not used in production (production uses the
private tile server described in docs/fair/PLAN_IMPLEMENTACION_FERIA.md).

Usage (stdlib only, run isolated):
    python3 -I build_osm_maps.py OUT_DIR overpass1.json [overpass2.json ...]

Data (c) OpenStreetMap contributors, ODbL - https://www.openstreetmap.org/copyright
"""
import json
import math
import os
import re
import sys
from xml.sax.saxutils import escape

ATTRIBUTION = "© OpenStreetMap contributors (ODbL) - https://www.openstreetmap.org/copyright"
MPD_LAT = 110574.0  # meters per degree of latitude (approx. at -17.8)

EXTENTS = {
    "ciudad": {
        "bbox": {"south": -17.86, "west": -63.24, "north": -17.72, "east": -63.10},
        "tol": 12.0,
        "minor": False,
        "poi_types": {"hospital", "fire_station"},
        "poi_need_name": True,
        "park_min_m2": 40000.0,
        "label_all_groups": set(),
        "label_patterns": [
            "Anillo", "Cristo Redentor", "Banzer", "Grigot", "Santos Dumont",
            "Virgen de Cotoca", "La Guardia", "Cotoca", "Mutualista", "Alemana",
            "Paurito", "Isuto", "Guapilo", "Piraí", "Pirai",
        ],
    },
    "piloto_plan3000": {
        "bbox": {"south": -17.852, "west": -63.148, "north": -17.812, "east": -63.103},
        "tol": 3.0,
        "minor": True,
        "poi_types": {"hospital", "clinic", "fire_station", "police"},
        "poi_need_name": False,
        "park_min_m2": 2000.0,
        "label_all_groups": {"roads-primary", "roads-secondary", "roads-tertiary", "canals"},
        "label_patterns": [
            "Anillo", "Cristo Redentor", "Banzer", "Grigot", "Santos Dumont",
            "Virgen de Cotoca", "La Guardia", "Cotoca", "Paurito", "Isuto",
            "Guapilo", "Canal",
        ],
    },
}

ROAD_CLASS = {
    "motorway": "roads-primary", "trunk": "roads-primary", "primary": "roads-primary",
    "secondary": "roads-secondary", "tertiary": "roads-tertiary",
    "residential": "roads-minor", "unclassified": "roads-minor",
    "living_street": "roads-minor", "pedestrian": "roads-minor",
}
GROUP_ORDER = ["parks", "water", "canals", "roads-minor", "roads-tertiary",
               "roads-secondary", "roads-primary"]
SKIP_LABEL = re.compile(r"^(Rotonda|Semirotonda|Viaducto|Puente)\b", re.I)

DEFAULT_STYLE = (
    ":where(.osm-map) .parks{fill:#e3efd9;stroke:none}"
    ":where(.osm-map) .water{fill:#cfe2f3;stroke:none}"
    ":where(.osm-map) .canals path{fill:none;stroke:#8fbbe0;stroke-width:1}"
    ":where(.osm-map) .canals .river{stroke-width:2}"
    ":where(.osm-map) [class^=roads] path{fill:none;stroke-linecap:round;stroke-linejoin:round}"
    ":where(.osm-map) .roads-minor path{stroke:#d9d9d9;stroke-width:.6}"
    ":where(.osm-map) .roads-tertiary path{stroke:#c4c4c4;stroke-width:1}"
    ":where(.osm-map) .roads-secondary path{stroke:#a8a8a8;stroke-width:1.4}"
    ":where(.osm-map) .roads-primary path{stroke:#7d7d7d;stroke-width:2.2}"
)


# ---------- geometry helpers ----------
class Proj:
    def __init__(self, bbox):
        self.b = bbox
        self.lat0 = (bbox["south"] + bbox["north"]) / 2.0
        self.lon0 = (bbox["west"] + bbox["east"]) / 2.0
        self.mx = 111320.0 * math.cos(math.radians(self.lat0))
        self.my = MPD_LAT
        self.w = round((bbox["east"] - bbox["west"]) * self.mx)
        self.h = round((bbox["north"] - bbox["south"]) * self.my)

    def xy(self, lon, lat):
        return ((lon - self.b["west"]) * self.mx, (self.b["north"] - lat) * self.my)


def clip_line(pts, w, h):
    """Liang-Barsky clipping of a polyline to [0,w]x[0,h]; returns list of polylines."""
    out, cur = [], []
    for i in range(len(pts) - 1):
        (x0, y0), (x1, y1) = pts[i], pts[i + 1]
        dx, dy = x1 - x0, y1 - y0
        t0, t1, ok = 0.0, 1.0, True
        for p, q in ((-dx, x0), (dx, w - x0), (-dy, y0), (dy, h - y0)):
            if p == 0:
                if q < 0:
                    ok = False
                    break
            else:
                r = q / p
                if p < 0:
                    if r > t1:
                        ok = False
                        break
                    t0 = max(t0, r)
                else:
                    if r < t0:
                        ok = False
                        break
                    t1 = min(t1, r)
        if not ok:
            if len(cur) > 1:
                out.append(cur)
            cur = []
            continue
        a = (x0 + t0 * dx, y0 + t0 * dy)
        b = (x0 + t1 * dx, y0 + t1 * dy)
        if not cur:
            cur = [a]
        cur.append(b)
        if t1 < 1.0:
            out.append(cur)
            cur = []
    if len(cur) > 1:
        out.append(cur)
    return out


def clip_poly(pts, w, h):
    """Sutherland-Hodgman clipping of a ring to [0,w]x[0,h]."""
    def clip(poly, inside, inter):
        res = []
        for i in range(len(poly)):
            cur, prev = poly[i], poly[i - 1]
            if inside(cur):
                if not inside(prev):
                    res.append(inter(prev, cur))
                res.append(cur)
            elif inside(prev):
                res.append(inter(prev, cur))
        return res

    def ix(xv):
        return lambda p, q: (xv, p[1] + (q[1] - p[1]) * (xv - p[0]) / (q[0] - p[0]))

    def iy(yv):
        return lambda p, q: (p[0] + (q[0] - p[0]) * (yv - p[1]) / (q[1] - p[1]), yv)

    poly = list(pts)
    for inside, inter in ((lambda p: p[0] >= 0, ix(0)), (lambda p: p[0] <= w, ix(w)),
                          (lambda p: p[1] >= 0, iy(0)), (lambda p: p[1] <= h, iy(h))):
        if not poly:
            break
        poly = clip(poly, inside, inter)
    return poly


def dp(pts, tol):
    """Iterative Douglas-Peucker."""
    if len(pts) < 3:
        return list(pts)
    keep = [False] * len(pts)
    keep[0] = keep[-1] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        i, j = stack.pop()
        (ax, ay), (bx, by) = pts[i], pts[j]
        dx, dy = bx - ax, by - ay
        den = math.hypot(dx, dy)
        best, idx = -1.0, -1
        for k in range(i + 1, j):
            px, py = pts[k]
            d = (abs(dy * px - dx * py + bx * ay - by * ax) / den) if den else math.hypot(px - ax, py - ay)
            if d > best:
                best, idx = d, k
        if best > tol:
            keep[idx] = True
            stack.append((i, idx))
            stack.append((idx, j))
    return [p for p, k in zip(pts, keep) if k]


def path_d(polys, closed=False):
    """Compact path data with integer relative coordinates."""
    parts = []
    for poly in polys:
        ip = []
        for x, y in poly:
            q = (int(round(x)), int(round(y)))
            if not ip or ip[-1] != q:
                ip.append(q)
        if closed and len(ip) > 1 and ip[0] == ip[-1]:
            ip.pop()
        if len(ip) < (3 if closed else 2):
            continue
        s = ["M%d %d" % ip[0]]
        rel = []
        for (x0, y0), (x1, y1) in zip(ip, ip[1:]):
            rel.append("%d %d" % (x1 - x0, y1 - y0))
        s.append("l" + " ".join(rel))
        if closed:
            s.append("z")
        parts.append("".join(s).replace(" -", "-"))
    return "".join(parts)


def length(pts):
    return sum(math.hypot(b[0] - a[0], b[1] - a[1]) for a, b in zip(pts, pts[1:]))


def area(pts):
    return abs(sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(pts, pts[1:] + pts[:1]))) / 2.0


def join_rings(segs):
    """Join relation member ways (lists of lon/lat tuples) into closed rings."""
    segs = [list(s) for s in segs if len(s) > 1]
    rings = []
    while segs:
        ring = segs.pop(0)
        changed = True
        while ring[0] != ring[-1] and changed:
            changed = False
            for i, s in enumerate(segs):
                if s[0] == ring[-1]:
                    ring += s[1:]
                elif s[-1] == ring[-1]:
                    ring += s[::-1][1:]
                elif s[-1] == ring[0]:
                    ring = s[:-1] + ring
                elif s[0] == ring[0]:
                    ring = s[::-1][:-1] + ring
                else:
                    continue
                segs.pop(i)
                changed = True
                break
        if len(ring) > 3:
            rings.append(ring)
    return rings


# ---------- data ----------
def load(paths):
    seen, elems = set(), []
    for p in paths:
        with open(p, encoding="utf-8") as fh:
            data = json.load(fh)
        for e in data.get("elements", []):
            k = (e["type"], e["id"])
            if k not in seen:
                seen.add(k)
                elems.append(e)
    return elems


def geom_ll(e):
    return [(g["lon"], g["lat"]) for g in e.get("geometry", []) if g]


def centroid_ll(e):
    if e["type"] == "node":
        return e["lon"], e["lat"]
    if "bounds" in e:
        b = e["bounds"]
        return (b["minlon"] + b["maxlon"]) / 2.0, (b["minlat"] + b["maxlat"]) / 2.0
    g = geom_ll(e)
    if not g:
        return None
    return sum(p[0] for p in g) / len(g), sum(p[1] for p in g) / len(g)


def build(name, cfg, elems, out_dir, stamp):
    pr = Proj(cfg["bbox"])
    W, H, tol = pr.w, pr.h, cfg["tol"]
    groups = {g: {} for g in GROUP_ORDER}  # group -> subclass -> list of polylines
    named = {}  # name -> list of (len, polyline, kind)
    pois, places = [], []

    def add_lines(group, sub, ll, label_name=None, kind=None):
        pts = [pr.xy(lon, lat) for lon, lat in ll]
        for piece in clip_line(pts, W, H):
            s = dp(piece, tol)
            if length(s) < tol:
                continue
            groups[group].setdefault(sub, []).append(s)
            if label_name:
                named.setdefault(label_name, []).append((length(piece), piece, kind, group))

    def add_poly(group, ll, min_area):
        pts = [pr.xy(lon, lat) for lon, lat in ll]
        c = clip_poly(pts, W, H)
        if len(c) < 3 or area(c) < min_area:
            return
        s = dp(c + [c[0]], tol)
        groups[group].setdefault("", []).append(s)

    bb = cfg["bbox"]
    for e in elems:
        t = e.get("tags", {})
        hw, ww, am = t.get("highway", ""), t.get("waterway"), t.get("amenity")
        if e["type"] == "way" and hw:
            base = hw.replace("_link", "")
            grp = ROAD_CLASS.get(base)
            if not grp or (grp == "roads-minor" and not cfg["minor"]):
                continue
            add_lines(grp, base + ("-link" if hw.endswith("_link") else ""), geom_ll(e),
                      t.get("name"), "road")
        elif e["type"] == "way" and ww in ("river", "canal", "drain", "stream"):
            add_lines("canals", ww, geom_ll(e), t.get("name"), "waterway")
        elif t.get("natural") == "water" and e["type"] == "way":
            add_poly("water", geom_ll(e), tol * tol)
        elif t.get("natural") == "water" and e["type"] == "relation":
            outers = [[(g["lon"], g["lat"]) for g in m.get("geometry", []) if g]
                      for m in e.get("members", []) if m.get("role") in ("outer", "")]
            for ring in join_rings(outers):
                add_poly("water", ring, tol * tol)
        elif t.get("leisure") == "park" and e["type"] == "way":
            g = geom_ll(e)
            if len(g) > 3 and g[0] == g[-1]:
                add_poly("parks", g, cfg["park_min_m2"])

        if am in cfg["poi_types"]:
            c = centroid_ll(e)
            nm = t.get("name", "")
            if c and bb["west"] <= c[0] <= bb["east"] and bb["south"] <= c[1] <= bb["north"]:
                if nm or not cfg["poi_need_name"]:
                    x, y = pr.xy(*c)
                    pois.append({"type": am, "name": nm, "osm": "%s/%d" % (e["type"], e["id"]),
                                 "lat": round(c[1], 6), "lon": round(c[0], 6),
                                 "x": round(x, 1), "y": round(y, 1)})
        if e["type"] == "node" and t.get("place") in ("suburb", "neighbourhood", "quarter") and t.get("name"):
            if bb["west"] <= e["lon"] <= bb["east"] and bb["south"] <= e["lat"] <= bb["north"]:
                x, y = pr.xy(e["lon"], e["lat"])
                places.append({"type": t["place"], "name": t["name"], "lat": e["lat"],
                               "lon": e["lon"], "x": round(x, 1), "y": round(y, 1)})

    # label anchors: one per distinct matching name, at midpoint of its longest clipped piece
    labels = []
    pat = re.compile("|".join(re.escape(p) for p in cfg["label_patterns"]), re.I)
    for nm, items in sorted(named.items()):
        by_group = any(i[3] in cfg["label_all_groups"] for i in items)
        if not (pat.search(nm) or by_group) or SKIP_LABEL.search(nm):
            continue
        total = sum(i[0] for i in items)
        if total < 300:
            continue
        ln, piece, kind, _grp = max(items, key=lambda i: i[0])
        half, acc = ln / 2.0, 0.0
        for a, b in zip(piece, piece[1:]):
            seg = math.hypot(b[0] - a[0], b[1] - a[1])
            if acc + seg >= half and seg > 0:
                f = (half - acc) / seg
                x, y = a[0] + f * (b[0] - a[0]), a[1] + f * (b[1] - a[1])
                ang = math.degrees(math.atan2(b[1] - a[1], b[0] - a[0]))
                if ang > 90:
                    ang -= 180
                elif ang < -90:
                    ang += 180
                break
            acc += seg
        lon = bb["west"] + x / pr.mx
        lat = bb["north"] - y / pr.my
        labels.append({"name": nm, "kind": kind, "x": round(x, 1), "y": round(y, 1),
                       "angle": round(ang, 1), "lon": round(lon, 6), "lat": round(lat, 6),
                       "length_m_in_extent": round(total)})

    # SVG
    counts = {}
    svg = ['<svg xmlns="http://www.w3.org/2000/svg" id="osm-%s" class="osm-map" viewBox="0 0 %d %d">'
           % (name, W, H),
           "<title>%s - OpenStreetMap snapshot %s</title>" % (escape(name), stamp),
           "<desc>%s</desc>" % escape(ATTRIBUTION),
           "<style>%s</style>" % DEFAULT_STYLE]
    for g in GROUP_ORDER:
        subs = groups[g]
        closed = g in ("water", "parks")
        svg.append('<g id="%s-%s" class="%s">' % (name, g, g))
        n = 0
        for sub in sorted(subs):
            d = path_d(subs[sub], closed=closed)
            if not d:
                continue
            cls = (' class="%s"' % sub) if sub else ""
            svg.append('<path%s d="%s" vector-effect="non-scaling-stroke"/>' % (cls, d))
            n += 1
        svg.append("</g>")
        counts[g] = {"path_elements": n, "polylines": sum(len(v) for v in subs.values())}
    svg.append("</svg>")
    svg_text = "\n".join(svg) + "\n"
    with open(os.path.join(out_dir, name + ".svg"), "w", encoding="utf-8") as fh:
        fh.write(svg_text)

    js = ("function toXY(lon,lat){return [(lon-(%r))*%.4f,(%r-lat)*%.4f];}"
          % (bb["west"], pr.mx, bb["north"], pr.my))
    meta = {
        "extent": name,
        "attribution": ATTRIBUTION,
        "osm_snapshot": stamp,
        "bbox": bb,
        "projection": {"type": "equirectangular", "center_lat": pr.lat0, "center_lon": pr.lon0,
                       "origin": "top-left = (west, north); x east, y south; units = meters",
                       "meters_per_deg_lon": round(pr.mx, 4), "meters_per_deg_lat": pr.my},
        "viewBox": [0, 0, W, H],
        "simplification": {"algorithm": "Douglas-Peucker", "tolerance_m": tol, "coord_rounding": "integer meters"},
        "counts": counts,
        "toXY": js,
        "pois": sorted(pois, key=lambda p: (p["type"], p["name"])),
        "places": sorted(places, key=lambda p: p["name"]),
        "labels": labels,
    }
    with open(os.path.join(out_dir, name + ".json"), "w", encoding="utf-8") as fh:
        json.dump(meta, fh, ensure_ascii=False, indent=1)
        fh.write("\n")
    return meta


def main(argv):
    if len(argv) < 3:
        sys.stderr.write(__doc__)
        return 2
    out_dir, paths = argv[1], argv[2:]
    elems = load(paths)
    stamp = ""
    with open(paths[0], encoding="utf-8") as fh:
        stamp = json.load(fh).get("osm3s", {}).get("timestamp_osm_base", "")
    helper = ["/* map-osm-helper.js - design assets only.",
              " * " + ATTRIBUTION,
              " * Snapshot: " + stamp + " */",
              "var OSM_EXTENTS = {"]
    for name, cfg in EXTENTS.items():
        m = build(name, cfg, elems, out_dir, stamp)
        p = m["projection"]
        helper.append('  "%s": {west: %r, north: %r, mx: %.4f, my: %.4f, viewBox: [0, 0, %d, %d]},'
                      % (name, cfg["bbox"]["west"], cfg["bbox"]["north"], p["meters_per_deg_lon"],
                         p["meters_per_deg_lat"], m["viewBox"][2], m["viewBox"][3]))
        print("%s: viewBox %s, pois %d, places %d, labels %d, counts %s"
              % (name, m["viewBox"], len(m["pois"]), len(m["places"]), len(m["labels"]), m["counts"]))
    helper += ["};",
               "/* toXY(extent, lon, lat) -> [x, y] in the SVG viewBox units of that extent. */",
               "function toXY(extent, lon, lat) {",
               "  var e = OSM_EXTENTS[extent];",
               "  return [(lon - e.west) * e.mx, (e.north - lat) * e.my];",
               "}"]
    for name in EXTENTS:
        helper.append("function toXY_%s(lon, lat) { return toXY(%s, lon, lat); }" % (name, json.dumps(name)))
    with open(os.path.join(out_dir, "map-osm-helper.js"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(helper) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

#!/usr/bin/env python3
"""Validate map-server data: base map tiles, OSRM graph and Photon index.

Usage:
    python3 -I scripts/verify-data.py [tiles|osrm|photon|all] [--data-dir DIR]

Exit code 0 when every selected check passes, 1 otherwise.
Only the standard library is used so it runs anywhere Python 3.9+ exists.
"""
import argparse
import gzip
import json
import os
import struct
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONT_STACKS_REQUIRED = ("Noto Sans Regular", "Noto Sans Bold", "Noto Sans Italic")
OSRM_BASENAME = "bolivia-latest.osrm"
# Files osrm-routed needs for the MLD algorithm (extract + partition + customize).
OSRM_REQUIRED_SUFFIXES = (
    ".fileIndex", ".names", ".properties", ".partition", ".cells",
    ".cell_metrics", ".mldgr", ".geometry", ".ebg_nodes",
)
TILE_SAMPLES = 12


class CheckFailed(Exception):
    pass


def ok(msg):
    print(f"  OK   {msg}")


def require(cond, msg):
    if not cond:
        raise CheckFailed(msg)


# ---------------------------------------------------------------- PMTiles ---

def _varint(buf, i):
    value = shift = 0
    while i < len(buf) and shift < 70:
        byte = buf[i]
        i += 1
        value |= (byte & 0x7F) << shift
        if byte < 0x80:
            return value, i
        shift += 7
    raise CheckFailed("invalid varint in PMTiles directory")


def _directory(raw):
    buf = gzip.decompress(raw)
    count, i = _varint(buf, 0)
    require(count <= 1_000_000, "PMTiles directory too large")
    ids, last = [], 0
    for _ in range(count):
        delta, i = _varint(buf, i)
        last += delta
        ids.append(last)
    runs, lengths = [], []
    for column in (runs, lengths):
        for _ in range(count):
            v, i = _varint(buf, i)
            column.append(v)
    offsets = []
    for j in range(count):
        v, i = _varint(buf, i)
        if v == 0:
            require(j > 0, "invalid first offset in PMTiles directory")
            v = offsets[j - 1] + lengths[j - 1]
        else:
            v -= 1
        offsets.append(v)
    require(i == len(buf), "unexpected trailing bytes in PMTiles directory")
    return list(zip(ids, runs, lengths, offsets))


def _protobuf_fields(buf):
    i = 0
    while i < len(buf):
        tag, i = _varint(buf, i)
        number, wire = tag >> 3, tag & 7
        require(number > 0, "invalid protobuf field")
        if wire == 0:
            value, i = _varint(buf, i)
        elif wire == 2:
            size, i = _varint(buf, i)
            value = buf[i:i + size]
            require(len(value) == size, "truncated protobuf field")
            i += size
        elif wire in (1, 5):
            size = 8 if wire == 1 else 4
            value = buf[i:i + size]
            require(len(value) == size, "truncated protobuf fixed field")
            i += size
        else:
            raise CheckFailed(f"unknown protobuf wire type {wire}")
        yield number, wire, value


def check_pmtiles(path):
    require(os.path.isfile(path) and not os.path.islink(path),
            f"{path} missing or is a symlink (run scripts/fetch-tiles.sh)")
    size = os.path.getsize(path)
    with open(path, "rb") as f:
        header = f.read(127)
        require(len(header) == 127 and header[:7] == b"PMTiles" and header[7] == 3,
                "not a PMTiles v3 archive")
        q = lambda n: struct.unpack_from("<Q", header, n)[0]
        e7 = lambda n: struct.unpack_from("<i", header, n)[0] / 1e7
        sections = {"root": 8, "metadata": 24, "leaf": 40, "tiles": 56}
        for name, at in sections.items():
            require(q(at) + q(at + 8) <= size, f"PMTiles {name} section outside file (truncated?)")
        require(header[98] == 2 and header[99] == 1, "expected gzip-compressed vector (MVT) tiles")

        def read_at(offset, length):
            f.seek(offset)
            data = f.read(length)
            require(len(data) == length, "truncated read in PMTiles archive")
            return data

        metadata_raw = read_at(q(24), q(32))
        if header[97] == 2:
            metadata_raw = gzip.decompress(metadata_raw)
        metadata = json.loads(metadata_raw)

        entries = []
        for tile_id, run, length, offset in _directory(read_at(q(8), q(16))):
            if run:
                entries.append((tile_id, run, length, offset))
            else:
                require(offset + length <= q(48), "leaf directory outside leaf section")
                entries.extend(_directory(read_at(q(40) + offset, length)))
        entries.sort()
        require(all(o + l <= q(64) and l > 0 for _, _, l, o in entries),
                "tile range outside tile data section")
        addressed = sum(e[1] for e in entries)
        unique = len({(e[3], e[2]) for e in entries})
        require((len(entries), addressed, unique) == (q(80), q(72), q(88)),
                "PMTiles directory counts do not match header")

        step = max(1, (len(entries) - 1) // (TILE_SAMPLES - 1))
        for _, _, length, offset in entries[::step][:TILE_SAMPLES]:
            tile = gzip.decompress(read_at(q(56) + offset, length))
            layers = [f for f in _protobuf_fields(tile) if f[0] == 3]
            require(layers, "sampled tile has no vector layers")
            for _, _, layer in layers:
                list(_protobuf_fields(layer))

    ok(f"bolivia.pmtiles: {size / 1e6:.0f} MB, zoom {header[100]}-{header[101]}, "
       f"bounds [{e7(102):.2f}, {e7(106):.2f}, {e7(110):.2f}, {e7(114):.2f}]")
    ok(f"index consistent: {len(entries)} entries, {addressed} tiles, {TILE_SAMPLES} sampled tiles decoded")
    return {layer["id"] for layer in metadata.get("vector_layers", [])}


def check_sprite(directory, name):
    for suffix in ("", "@2x"):
        base = os.path.join(directory, name, f"sprite{suffix}")
        with open(base + ".json") as f:
            atlas = json.load(f)
        with open(base + ".png", "rb") as f:
            png = f.read(24)
        require(png[:8] == b"\x89PNG\r\n\x1a\n", f"{base}.png is not a PNG")
        width, height = struct.unpack(">II", png[16:24])
        bad = [k for k, v in atlas.items()
               if v["x"] + v["width"] > width or v["y"] + v["height"] > height]
        require(not bad, f"{base}.json has icons outside the atlas: {bad[:3]}")
    ok(f"sprite {name}: {len(atlas)} icons (1x and 2x)")


def check_tiles(data_dir):
    tiles = os.path.join(data_dir, "tiles")
    layers = check_pmtiles(os.path.join(tiles, "bolivia.pmtiles"))
    for stack in FONT_STACKS_REQUIRED:
        font_dir = os.path.join(tiles, "fonts", stack)
        require(os.path.isfile(os.path.join(font_dir, "0-255.pbf")), f"font stack missing: {stack}")
        ranges = [n for n in os.listdir(font_dir) if n.endswith(".pbf")]
        with open(os.path.join(font_dir, "0-255.pbf"), "rb") as f:
            list(_protobuf_fields(f.read()))
        ok(f"font {stack}: {len(ranges)} glyph ranges")
    for style_name in ("bright", "dark"):
        style_path = os.path.join(ROOT, "styles", f"{style_name}.json")
        with open(style_path) as f:
            style = json.load(f)
        used = {l["source-layer"] for l in style["layers"] if "source-layer" in l}
        missing = sorted(used - layers)
        require(not missing, f"style {style_name} uses layers missing in PMTiles: {missing}")
        fonts = {font for l in style["layers"]
                 for font in l.get("layout", {}).get("text-font", []) if isinstance(font, str)}
        require(fonts <= set(FONT_STACKS_REQUIRED), f"style {style_name} needs fonts {sorted(fonts)}")
        sprite_dir = style["sprite"].rsplit("/", 2)[-2]
        check_sprite(tiles, sprite_dir)
        ok(f"style {style_name}: {len(style['layers'])} layers compatible with tiles and fonts")


# ------------------------------------------------------------ OSRM/Photon ---

def check_osrm(data_dir):
    base = os.path.join(data_dir, "osrm", OSRM_BASENAME)
    missing = [s for s in OSRM_REQUIRED_SUFFIXES
               if not os.path.isfile(base + s) or os.path.getsize(base + s) == 0]
    require(not missing, f"OSRM graph incomplete, missing {missing} (run scripts/prepare-osrm.sh)")
    total = sum(os.path.getsize(os.path.join(data_dir, "osrm", n))
                for n in os.listdir(os.path.join(data_dir, "osrm"))
                if n.startswith(OSRM_BASENAME))
    ok(f"OSRM MLD graph present: {total / 1e6:.0f} MB")


def check_photon(data_dir):
    index = os.path.join(data_dir, "photon", "photon_data")
    require(os.path.isdir(index), f"{index} missing (run scripts/prepare-photon.sh)")
    marker = os.path.join(data_dir, "photon", ".import-complete")
    require(os.path.isfile(marker), "Photon import did not finish (no .import-complete marker)")
    total = sum(os.path.getsize(os.path.join(d, n)) for d, _, names in os.walk(index) for n in names)
    require(total > 10_000_000, "Photon index looks empty")
    ok(f"Photon index present: {total / 1e6:.0f} MB")


CHECKS = {"tiles": check_tiles, "osrm": check_osrm, "photon": check_photon}


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("component", nargs="?", default="all", choices=[*CHECKS, "all"])
    parser.add_argument("--data-dir", default=os.environ.get("MAP_DATA_DIR", os.path.join(ROOT, "data")))
    args = parser.parse_args()

    failed = False
    for name in (CHECKS if args.component == "all" else [args.component]):
        print(f"[{name}]")
        try:
            CHECKS[name](args.data_dir)
        except (CheckFailed, OSError, ValueError) as error:
            print(f"  FAIL {error}")
            failed = True
    print("RESULT: FAIL" if failed else "RESULT: OK")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

"""Writes the TIFF decoder fixtures and what an independent decoder reads from them.

The files are written by libtiff (through Pillow) and by tifffile (with imagecodecs), so the bytes do not come from
DRIT.Drawing. The expected pixels come from independent decoders as well:
  - raw samples from tifffile/imagecodecs (decompression, predictor, tiles, planes and bit unpacking are theirs),
    mapped to 8-bit RGBA by the rules TIFF 6.0 gives (grey levels, ColorMap >> 8, CMYK by (255-C)(255-K)/255,
    16-bit samples by their high byte, unassociated alpha as it is);
  - libtiff (Pillow) for CCITT fax data, which imagecodecs does not decode, and for JPEG, compared with a tolerance.

Writes <name>.tif, <name>.p<page>.rgba.gz (gzip of width*height*4 bytes, R G B A) and manifest.json.
Run from this folder:  python -I make_tiff_fixtures.py   (needs numpy, pillow with libtiff, tifffile, imagecodecs)
"""
import gzip
import json
import os
import struct
import sys

import numpy as np
import tifffile
from PIL import Image, TiffImagePlugin

HERE = os.path.dirname(os.path.abspath(__file__))
MANIFEST = []


# ── Content ──────────────────────────────────────────────────────────────────

def colour(w=53, h=37):
    y, x = np.mgrid[0:h, 0:w]
    rgb = np.stack([(x * 4) % 256, (y * 6) % 256, (x * y) % 256], axis=-1).astype(np.uint8)
    rgb[10:20, 5:30] = (200, 30, 90)
    return rgb


def bilevel(w=211, h=67, seed=7):
    """A fax-like page: bars, boxes and a diagonal; True = black."""
    rng = np.random.default_rng(seed)
    a = np.zeros((h, w), dtype=bool)
    x = 4
    while x < w - 10:
        bw = int(rng.integers(1, 5))
        a[5:30, x:x + bw] = True
        x += bw + int(rng.integers(1, 5))
    for _ in range(25):
        x0, y0 = int(rng.integers(0, w - 12)), int(rng.integers(32, h - 6))
        a[y0:y0 + int(rng.integers(2, 6)), x0:x0 + int(rng.integers(2, 12))] = True
    for i in range(min(w, h)):
        a[i, i] = True
    return a


def grey(w=41, h=29):
    y, x = np.mgrid[0:h, 0:w]
    return ((x * 6 + y * 3) % 256).astype(np.uint8)


# ── Expected RGBA ────────────────────────────────────────────────────────────

def sample_levels(raw, bits, rng=None):
    """Samples (h, w, s) in their own type -> 0..255, by the display rule of TiffSamples (written here independently):
    unsigned samples keep their high 8 bits (smaller ones are stretched), signed ones are offset-binary, floating-point ones
    map 0.0..1.0 (or the SMin/SMax range) to 0..255, clamped, NaN as 0."""
    kind = raw.dtype.kind
    if kind in "if":
        out = np.zeros(raw.shape, dtype=np.int64)
        for c in range(raw.shape[-1]):
            lo, span = (rng[0][c], rng[1][c]) if rng is not None else (0.0, 0.0)
            if kind == "f" and span == 0:
                lo, span = 0.0, 1.0
            if span == 0:
                out[..., c] = (raw[..., c].astype(np.int64) + (1 << (bits - 1))) >> (bits - 8)
                continue
            with np.errstate(all="ignore"):
                t = (raw[..., c].astype(np.float64) - lo) / span
            t = np.clip(np.where(np.isnan(t), 0.0, t), 0.0, 1.0)
            out[..., c] = np.floor(t * 255.0 + 0.5).astype(np.int64)
        return out
    if bits > 8:
        return (raw.astype(np.uint64) >> np.uint64(bits - 8)).astype(np.int64)
    raw = raw.astype(np.int64)
    if bits == 8:
        return raw
    return raw * 255 // ((1 << bits) - 1)


def rgba_from_raw(raw, photometric, bits, colormap=None, extra=None, rng=None):
    """Raw samples (h, w[, s]) from tifffile -> uint8 RGBA, by the TIFF 6.0 rules."""
    raw = np.asarray(raw)
    if raw.ndim == 2:
        raw = raw[:, :, None]
    lev = sample_levels(raw, bits, rng) if photometric != 3 else None
    raw = raw.astype(np.int64) if raw.dtype.kind == "u" and raw.dtype.itemsize < 8 else raw

    h, w = raw.shape[:2]
    out = np.zeros((h, w, 4), dtype=np.int64)
    out[..., 3] = 255
    if photometric == 0:
        g = 255 - lev[..., 0]
        out[..., 0] = out[..., 1] = out[..., 2] = g
        colours = 1
    elif photometric == 1:
        g = lev[..., 0]
        out[..., 0] = out[..., 1] = out[..., 2] = g
        colours = 1
    elif photometric == 2:
        for c in range(3):
            out[..., c] = lev[..., c]
        colours = 3
    elif photometric == 3:
        cm = np.asarray(colormap).astype(np.int64) >> 8
        idx = raw[..., 0].astype(np.int64)
        for c in range(3):
            out[..., c] = cm[c][idx]
        colours = 1
    elif photometric == 5:
        k = lev[..., 3]
        for c in range(3):
            out[..., c] = ((255 - lev[..., c]) * (255 - k) + 127) // 255
        colours = 4
    else:
        raise ValueError(photometric)
    if extra is not None and raw.shape[2] > colours:
        out[..., 3] = lev[..., colours]
    return out.astype(np.uint8)


def rgba_from_pillow(img):
    return np.asarray(img.convert("RGBA"), dtype=np.uint8)


# ── Writing ──────────────────────────────────────────────────────────────────

def add(name, pages, note, tolerance=0):
    """pages: list of uint8 RGBA arrays, one per page, in file order."""
    entry = {"file": name + ".tif", "note": note, "tolerance": tolerance, "pages": []}
    for i, rgba in enumerate(pages):
        h, w = rgba.shape[:2]
        expected = f"{name}.p{i}.rgba.gz"
        with open(os.path.join(HERE, expected), "wb") as raw:
            with gzip.GzipFile(fileobj=raw, mode="wb", mtime=0) as f:
                f.write(np.ascontiguousarray(rgba).tobytes())
        entry["pages"].append({"width": int(w), "height": int(h), "expected": expected})
    MANIFEST.append(entry)
    print(f"{name:28} {len(pages)} page(s)  {note}")


def tags_of(path, page=0):
    with tifffile.TiffFile(path) as t:
        p = t.pages[page]
        return {tag.code: tag.value for tag in p.tags}


def sample_range(page):
    """SMinSampleValue / SMaxSampleValue as (minimum, span) per sample, or None when the page has none."""
    spp = page.samplesperpixel
    vals = []
    for code in (340, 341):
        tag = page.tags.get(code)
        vals.append(None if tag is None else np.atleast_1d(np.asarray(tag.value, dtype=np.float64)))
    if vals[0] is None or vals[1] is None:
        return None
    low, span = np.zeros(spp), np.zeros(spp)
    for c in range(spp):
        lo = vals[0][c if len(vals[0]) == spp else 0]
        hi = vals[1][c if len(vals[1]) == spp else 0]
        if np.isfinite(lo) and np.isfinite(hi) and hi > lo:
            low[c], span[c] = lo, hi - lo
    return low, span


def from_tifffile(path, page=0):
    """Raw samples and the tags that map them, as tifffile reads them."""
    with tifffile.TiffFile(path) as t:
        p = t.pages[page]
        raw = p.asarray()
        cm = p.colormap if p.photometric == 3 else None
        extra = p.extrasamples if len(p.extrasamples) else None
        if raw.ndim == 3 and p.planarconfig == 2 and raw.shape[0] == p.samplesperpixel:
            raw = np.moveaxis(raw, 0, -1)
        return rgba_from_raw(raw, int(p.photometric), int(p.bitspersample), cm, extra, sample_range(p))


def patch_ifd(path, change):
    """Rewrites the first IFD's entries in place: change(tag, type, count, value_field) -> (tag, value_field) or None."""
    data = bytearray(open(path, "rb").read())
    order = "<" if data[:2] == b"II" else ">"
    ifd = struct.unpack(order + "I", data[4:8])[0]
    (count,) = struct.unpack(order + "H", data[ifd:ifd + 2])
    for i in range(count):
        at = ifd + 2 + 12 * i
        tag, typ, n = struct.unpack(order + "HHI", data[at:at + 8])
        result = change(tag, typ, n, bytes(data[at + 8:at + 12]))
        if result is not None:
            data[at:at + 2] = struct.pack(order + "H", result[0])
            data[at + 8:at + 12] = result[1]
    open(path, "wb").write(bytes(data))


def lzw_old_style(data):
    """LZW as TIFF files before 6.0 wrote it: codes least significant bit first, the code length growing on time."""
    out, acc, nacc = bytearray(), 0, 0
    width, table, nxt = 9, {bytes([i]): i for i in range(256)}, 258

    def emit(code):
        nonlocal acc, nacc
        acc |= code << nacc
        nacc += width
        while nacc >= 8:
            out.append(acc & 0xFF)
            acc >>= 8
            nacc -= 8

    emit(256)
    current = b""
    for b in data:
        candidate = current + bytes([b])
        if candidate in table:
            current = candidate
            continue
        emit(table[current])
        table[candidate] = nxt
        nxt += 1
        if nxt > (1 << width) and width < 12:
            width += 1
        if nxt >= 4093:
            emit(256)
            width, table, nxt = 9, {bytes([i]): i for i in range(256)}, 258
        current = bytes([b])
    if current:
        emit(table[current])
    emit(257)
    if nacc:
        out.append(acc & 0xFF)
    return bytes(out)


def pillow_save(name, img, **kw):
    path = os.path.join(HERE, name + ".tif")
    img.save(path, **kw)
    return path


def pillow_pages(path):
    out = []
    with Image.open(path) as im:
        for i in range(getattr(im, "n_frames", 1)):
            im.seek(i)
            out.append(rgba_from_pillow(im))
    return out


def bigtiff_fixtures():
    """BigTIFF (version 43: 8-byte offsets and counts), written by tifffile; Pillow (libtiff) cross-checks two of them."""
    rgb = colour(70, 45)
    fax = bilevel()

    def write(name, data, note, check_with_pillow=False, **kw):
        path = os.path.join(HERE, name + ".tif")
        tifffile.imwrite(path, data, bigtiff=True, **kw)
        head = open(path, "rb").read(4)
        assert head in (b"II\x2b\x00", b"MM\x00\x2b"), "not a BigTIFF: %r" % head
        expected = from_tifffile(path)
        if check_with_pillow:
            assert np.array_equal(pillow_pages(path)[0], expected), "Pillow and tifffile disagree on " + name
        add(name, [expected], note)

    write("bigtiff-rgb-lzw", rgb, "BigTIFF RGB 8-bit LZW, little-endian, resolution 300x200 (inline RATIONAL), tifffile; libtiff agrees",
          check_with_pillow=True, compression="lzw", photometric="rgb", resolution=(300, 200), resolutionunit="inch")
    deep = (rgb.astype(np.uint16) * 257 + np.arange(70, dtype=np.uint16)[None, :, None]).astype(np.uint16)
    write("bigtiff-rgb16-bigendian-deflate-predictor", deep, "BigTIFF RGB 16-bit, big-endian, Deflate, horizontal predictor, tifffile",
          byteorder=">", compression="zlib", predictor=True, photometric="rgb")
    write("bigtiff-rgb-tiled-planar", np.moveaxis(rgb, -1, 0), "BigTIFF RGB tiled 16x32, planar, LZW, tifffile",
          tile=(16, 32), compression="lzw", planarconfig="separate", photometric="rgb")
    palette = np.zeros((3, 256), dtype=np.uint16)
    palette[:] = np.stack([np.arange(256), 255 - np.arange(256), np.arange(256) * 3 % 256]) * 257
    write("bigtiff-palette", grey(), "BigTIFF 8-bit palette (ColorMap held at an offset), tifffile",
          photometric="palette", colormap=palette)
    write("bigtiff-bilevel-packbits", fax, "BigTIFF bilevel WhiteIsZero PackBits, tifffile", compression="packbits", photometric="miniswhite")

    name = "bigtiff-multipage"
    path = os.path.join(HERE, name + ".tif")
    with tifffile.TiffWriter(path, bigtiff=True) as tw:
        tw.write(rgb, photometric="rgb", compression="lzw")
        tw.write(grey(), photometric="minisblack", compression="zlib")
        tw.write(fax, photometric="miniswhite")
    expected = [from_tifffile(path, i) for i in range(3)]
    assert all(np.array_equal(a, b) for a, b in zip(pillow_pages(path), expected)), "Pillow and tifffile disagree on " + name
    add(name, expected, "BigTIFF with three pages (LZW RGB, Deflate grey, uncompressed bilevel), tifffile; libtiff agrees")


def sample_format_fixtures():
    """Signed, floating-point and 64-bit samples with the horizontal and floating-point predictors, written by tifffile. The
    expected pixels follow the display rule of TiffSamples; tifffile must read back exactly the samples written."""
    h, w = 29, 41
    y, x = np.mgrid[0:h, 0:w]
    ramp = ((x * 6 + y * 3) % 256) / 255.0
    rgb = np.dstack([ramp, ramp[::-1], ramp[:, ::-1]])

    def specials(a):
        a = a.copy()
        a[2, 3], a[2, 4], a[2, 5], a[2, 6], a[3, 3] = -0.5, 1.5, np.nan, np.inf, -np.inf
        return a

    def write(name, data, note, predictor=None, **kw):
        path = os.path.join(HERE, name + ".tif")
        if predictor is not None:
            kw["predictor"] = True
        tifffile.imwrite(path, data, **kw)
        if predictor is not None:
            assert tags_of(path).get(317) == predictor, f"{name}: predictor {tags_of(path).get(317)}, wanted {predictor}"
        with tifffile.TiffFile(path) as t:
            back = t.pages[0].asarray()
        same = np.array_equal(back, data, equal_nan=data.dtype.kind == "f")
        assert back.dtype == data.dtype and same, name + ": tifffile does not read back what was written"
        add(name, [from_tifffile(path)], note)

    write("samples-float32-grey-lzw-predictor3", specials(ramp.astype(np.float32)),
          "float32 grey LZW, floating-point predictor (3); values below 0, above 1, NaN and infinities",
          predictor=3, compression="lzw", photometric="minisblack")
    write("samples-float16-rgb-bigendian-deflate-predictor3", specials(rgb).astype(np.float16),
          "float16 RGB big-endian Deflate, floating-point predictor (3)",
          predictor=3, byteorder=">", compression="zlib", photometric="rgb")
    write("samples-float64-rgb-tiled-planar-lzw-predictor3", np.moveaxis(rgb.astype(np.float64), -1, 0),
          "float64 RGB tiled 16x32, planar, LZW, floating-point predictor (3)",
          predictor=3, tile=(16, 32), compression="lzw", planarconfig="separate", photometric="rgb")
    write("samples-float32-grey-range", (ramp * 1000).astype(np.float32),
          "float32 grey with SMinSampleValue 0 and SMaxSampleValue 1000: that range, not 0..1, runs from black to white",
          photometric="minisblack", extratags=[(340, 12, 1, 0.0, True), (341, 12, 1, 1000.0, True)])
    write("samples-int16-rgb-bigendian-lzw-predictor2", ((rgb - 0.5) * 60000).astype(np.int16),
          "int16 RGB big-endian LZW, horizontal predictor (2)",
          predictor=2, byteorder=">", compression="lzw", photometric="rgb")
    write("samples-int32-grey-deflate-predictor2", ((ramp - 0.5) * 4e9).astype(np.int32),
          "int32 grey Deflate, horizontal predictor (2)", predictor=2, compression="zlib", photometric="minisblack")
    write("samples-int8-grey-range", ((ramp - 0.5) * 255).astype(np.int8),
          "int8 grey with SMinSampleValue -100 and SMaxSampleValue 100 (values beyond are clamped)",
          photometric="minisblack", extratags=[(340, 12, 1, -100.0, True), (341, 12, 1, 100.0, True)])
    write("samples-uint64-grey-lzw", (ramp * 1.8e19).astype(np.uint64),
          "uint64 grey LZW (the high 8 bits are shown)", compression="lzw", photometric="minisblack")
    alpha = np.tile(np.linspace(0, 1, w), (h, 1))
    write("samples-float32-rgba-unassociated", np.dstack([rgb, alpha]).astype(np.float32),
          "float32 RGB plus an unassociated float alpha sample", photometric="rgb", extrasamples=(2,))


def main():
    TiffImagePlugin.WRITE_LIBTIFF = False
    rgb = colour()
    fax = bilevel()
    fax_img = Image.fromarray((~fax).astype(np.uint8) * 255).convert("1")   # Pillow "1": 0 = black

    # ── CCITT (libtiff writes and reads) ─────────────────────────────────────
    for name, compression, note in [
        ("fax-g4", "group4", "CCITT Group 4 (T.6), libtiff"),
        ("fax-g3-1d", "group3", "CCITT Group 3 one-dimensional (T.4), libtiff"),
        ("fax-mh", "tiff_ccitt", "CCITT modified Huffman (compression 2), libtiff"),
    ]:
        path = pillow_save(name, fax_img, compression=compression)
        add(name, pillow_pages(path), note + f"; photometric {tags_of(path)[262]}")
    for name, compression, extra, note in [
        ("fax-g3-2d", "group3", {292: 1}, "CCITT Group 3 two-dimensional (T4Options 1), libtiff"),
        ("fax-g4-fillorder2", "group4", {266: 2}, "CCITT Group 4 with FillOrder 2 (bits reversed), libtiff"),
        ("fax-g4-whiteiszero", "group4", {262: 0}, "CCITT Group 4 with PhotometricInterpretation 0, libtiff"),
    ]:
        info = TiffImagePlugin.ImageFileDirectory_v2()
        for k, v in extra.items():
            info[k] = v
        path = pillow_save(name, fax_img, compression=compression, tiffinfo=info)
        t = tags_of(path)
        if any(t.get(k) != v for k, v in extra.items()):
            print(f"{name:28} skipped: libtiff did not keep {extra} (got { {k: t.get(k) for k in extra} })")
            os.remove(path)
            continue
        add(name, pillow_pages(path), note)

    # ── Byte compressions (libtiff writes, tifffile reads the samples) ───────
    for name, img, compression, note in [
        ("rgb-lzw", Image.fromarray(rgb), "tiff_lzw", "RGB 8-bit LZW, libtiff"),
        ("rgb-deflate", Image.fromarray(rgb), "tiff_adobe_deflate", "RGB 8-bit Deflate (8), libtiff"),
        ("rgb-packbits", Image.fromarray(rgb), "packbits", "RGB 8-bit PackBits, libtiff"),
        ("grey-lzw", Image.fromarray(grey()), "tiff_lzw", "grey 8-bit LZW, libtiff"),
        ("bilevel-packbits", fax_img, "packbits", "bilevel PackBits, libtiff"),
        ("bilevel-none", fax_img, None, "bilevel uncompressed"),
        ("palette-lzw", Image.fromarray(rgb).quantize(colors=40), "tiff_lzw", "palette 8-bit LZW, libtiff"),
        ("cmyk-none", Image.fromarray(rgb).convert("CMYK"), None, "CMYK uncompressed"),
        ("cmyk-lzw", Image.fromarray(rgb).convert("CMYK"), "tiff_lzw", "CMYK LZW, libtiff"),
        ("rgba-lzw", Image.fromarray(np.dstack([rgb, (np.arange(rgb.shape[1]) * 4 % 256)[None, :].repeat(rgb.shape[0], 0).astype(np.uint8)]), "RGBA"), "tiff_lzw", "RGBA unassociated alpha LZW, libtiff"),
    ]:
        kw = {"compression": compression} if compression else {}
        path = pillow_save(name, img, **kw)
        add(name, [from_tifffile(path)], note)

    # ── JPEG (libtiff writes and reads; lossy, so with a tolerance) ──────────
    for name, img, note in [
        ("rgb-jpeg", Image.fromarray(rgb), "RGB JPEG (compression 7), libtiff"),
        ("grey-jpeg", Image.fromarray(grey()), "grey JPEG (compression 7), libtiff"),
    ]:
        path = pillow_save(name, img, compression="jpeg", quality=90)
        add(name, pillow_pages(path), note + f"; photometric {tags_of(path)[262]}", tolerance=6)

    # ── tifffile: tiles, planes, predictors, deep and small samples, byte order
    def tf(name, data, note, **kw):
        path = os.path.join(HERE, name + ".tif")
        tifffile.imwrite(path, data, **kw)
        add(name, [from_tifffile(path)], note)

    big = colour(70, 45)
    tf("rgb-tiled-deflate-predictor", big, "RGB tiled 32x16, Deflate, horizontal predictor, tifffile",
       tile=(16, 32), compression="zlib", predictor=True, photometric="rgb")
    tf("rgb-planar-lzw", np.moveaxis(big, -1, 0), "RGB planar (separate planes), LZW, tifffile",
       compression="lzw", planarconfig="separate", photometric="rgb")
    deep = (big.astype(np.uint16) * 257 + np.arange(70, dtype=np.uint16)[None, :, None]).astype(np.uint16)
    tf("rgb16-bigendian-lzw-predictor", deep, "RGB 16-bit, big-endian, LZW, horizontal predictor, tifffile",
       byteorder=">", compression="lzw", predictor=True, photometric="rgb")
    tf("grey16-none", (grey().astype(np.uint16) * 251), "grey 16-bit uncompressed, tifffile", photometric="minisblack")
    tf("grey4-none", (grey() >> 4).astype(np.uint8), "grey 4-bit uncompressed, tifffile",
       bitspersample=4, photometric="minisblack")
    tf("grey-whiteiszero-strips", grey(), "grey 8-bit WhiteIsZero, 5 rows per strip, tifffile",
       photometric="miniswhite", rowsperstrip=5)
    tf("bilevel-tiled", fax, "bilevel tiled 64x32, tifffile", tile=(32, 64), photometric="miniswhite")
    tf("grey12-none", (grey().astype(np.uint16) * 16 + 7), "grey 12-bit uncompressed (packed bit stream), tifffile",
       bitspersample=12, photometric="minisblack")
    tf("rgb32-none", big.astype(np.uint32) * 16843009 + 12345, "RGB 32-bit unsigned, uncompressed, tifffile",
       photometric="rgb")
    palette16 = np.zeros((3, 65536), dtype=np.uint16)
    palette16[:, :256] = (np.stack([np.arange(256), 255 - np.arange(256), np.arange(256) * 3 % 256]) * 257)
    palette16[:, 40000] = [65535, 0, 32768]
    indices = grey().astype(np.uint16)
    indices[::5, ::7] = 40000
    tf("palette16-none", indices, "palette with 16-bit indices, tifffile", photometric="palette", colormap=palette16)

    # ── Layouts libtiff accepts that need patching after writing ─────────────
    name = "tiles-in-strip-tags"
    path = os.path.join(HERE, name + ".tif")
    tifffile.imwrite(path, big, tile=(16, 32), compression="lzw", photometric="rgb")
    expected = from_tifffile(path)
    patch_ifd(path, lambda tag, typ, n, value: {324: (273, value), 325: (279, value)}.get(tag))
    assert 324 not in tags_of(path) and 273 in tags_of(path)
    add(name, [expected], "RGB tiled LZW with the tiles listed under StripOffsets/StripByteCounts, as libtiff accepts")

    name = "deflate-extra-rows"
    path = os.path.join(HERE, name + ".tif")
    tifffile.imwrite(path, grey(), compression="zlib", photometric="minisblack", rowsperstrip=8)
    full = from_tifffile(path)
    height = full.shape[0] - 3
    order = "<" if open(path, "rb").read(2) == b"II" else ">"
    patch_ifd(path, lambda tag, typ, n, value: (257, struct.pack(order + "HH", height, 0) if typ == 3 else struct.pack(order + "I", height)) if tag == 257 else None)
    add(name, [full[:height]], "grey Deflate whose last strip holds 3 rows more than the image (libtiff ignores them)")

    name = "rgb-lzw-old-style"
    path = os.path.join(HERE, name + ".tif")
    tifffile.imwrite(path, rgb, photometric="rgb", rowsperstrip=rgb.shape[0])
    with open(path, "rb") as f:
        raw = f.read()
    packed = lzw_old_style(rgb.tobytes())
    offset = len(raw)
    with open(path, "ab") as f:
        f.write(packed)
    patch_ifd(path, lambda tag, typ, n, value: {
        259: (259, struct.pack(order + "HH", 5, 0)),
        273: (273, struct.pack(order + "I", offset)),
        279: (279, struct.pack(order + "I", len(packed)) if typ == 4 else struct.pack(order + "HH", len(packed), 0)),
    }.get(tag))
    from_libtiff = pillow_pages(path)
    assert np.array_equal(from_libtiff[0], rgba_from_raw(rgb, 2, 8)), "libtiff does not read the old-style LZW fixture"
    add(name, from_libtiff, "RGB with pre-TIFF 6.0 LZW (codes least significant bit first), read back by libtiff")

    # ── Pages ────────────────────────────────────────────────────────────────
    name = "multipage-mixed"
    path = os.path.join(HERE, name + ".tif")
    pages = [fax_img, Image.fromarray(rgb), Image.fromarray(grey())]
    with TiffImagePlugin.AppendingTiffWriter(path, new=True) as tw:
        for img, compression in zip(pages, ["group4", "tiff_lzw", "packbits"]):
            img.save(tw, compression=compression)
            tw.newFrame()
    expected = pillow_pages(path)
    raw = [from_tifffile(path, i) for i in (1, 2)]
    assert all(np.array_equal(a, b) for a, b in zip(expected[1:], raw)), "Pillow and tifffile disagree on pages 2-3"
    add(name, expected, "three pages of different sizes: Group 4 bilevel, LZW RGB, PackBits grey; libtiff and Pillow")

    # ── CMYK as DRIT.Barcode writes it (BarCodeImageFormat.TiffInCmyk): little-endian, one uncompressed strip, InkSet 1, 96 dpi ──
    # The file used to be a real barcode copied here; the TIFF files are not kept in Git, so a clean checkout needs it made. A QR-like
    # pattern (black modules on white, three finder squares and seeded random modules) has the same layout and the same extreme values.
    name = "barcode-cmyk"
    path = os.path.join(HERE, name + ".tif")
    size = 66
    modules = np.random.default_rng(66).integers(0, 2, (size // 3, size // 3)).astype(bool)
    for top, left in ((0, 0), (0, size // 3 - 7), (size // 3 - 7, 0)):
        modules[top:top + 7, left:left + 7] = True
        modules[top + 1:top + 6, left + 1:left + 6] = False
        modules[top + 2:top + 5, left + 2:left + 5] = True
    black = np.kron(modules, np.ones((3, 3), bool))
    cmyk = np.zeros((size, size, 4), np.uint8)
    cmyk[..., 3] = np.where(black, 255, 0)
    tifffile.imwrite(path, cmyk, photometric="separated", planarconfig="contig", compression=None, rowsperstrip=size,
                     resolution=(96, 96), resolutionunit="inch", byteorder="<", extratags=[(332, "H", 1, 1, True)])  # 332 = InkSet, 1 = CMYK
    add(name, [from_tifffile(path)], "CMYK uncompressed in one strip with a QR-like pattern, laid out as DRIT.Barcode writes BarCodeImageFormat.TiffInCmyk")

    bigtiff_fixtures()
    sample_format_fixtures()
    write_manifest()


def write_manifest():
    with open(os.path.join(HERE, "manifest.json"), "w", newline="\n") as f:
        json.dump(MANIFEST, f, indent=1)
    print(f"{len(MANIFEST)} files, {sum(len(e['pages']) for e in MANIFEST)} pages")


if __name__ == "__main__":
    ONLY = {"--bigtiff-only": ("bigtiff-", bigtiff_fixtures), "--samples-only": ("samples-", sample_format_fixtures)}
    chosen = [arg for arg in sys.argv[1:] if arg in ONLY]
    if chosen:
        # keep every other fixture byte for byte and replace only the entries of the chosen groups
        prefixes = tuple(ONLY[arg][0] for arg in chosen)
        with open(os.path.join(HERE, "manifest.json")) as f:
            MANIFEST.extend(e for e in json.load(f) if not e["file"].startswith(prefixes))
        for arg in chosen:
            ONLY[arg][1]()
        write_manifest()
    else:
        main()

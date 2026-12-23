"""Minimal WOFF2 -> TrueType converter (W3C WOFF2 1.0), for the OFL fonts the web build ships.

Needs only a Brotli decoder (brotli or brotlicffi). Handles the transformed glyf/loca and hmtx tables.
"""
import struct
import sys

try:
    import brotli
except ImportError:
    import brotlicffi as brotli

TAGS = ("cmap head hhea hmtx maxp name OS/2 post cvt  fpgm glyf loca prep CFF  VORG EBDT EBLC gasp hdmx kern LTSH PCLT VDMX vhea "
        "vmtx BASE GDEF GPOS GSUB EBSC JSTF MATH CBDT CBLC COLR CPAL SVG  sbix acnt avar bdat bloc bsln cvar fdsc feat fmtx fvar "
        "gvar hsty just lcar mort morx opbd prop trak Zapf Silf Glat Gloc Feat Sill")
TAGS = [TAGS[i:i + 4] for i in range(0, len(TAGS), 5)]


class Reader:
    def __init__(self, data):
        self.d, self.p = data, 0

    def take(self, n):
        out = self.d[self.p:self.p + n]
        if len(out) != n:
            raise ValueError("truncated font")
        self.p += n
        return out

    def u8(self):
        return self.take(1)[0]

    def u16(self):
        return struct.unpack(">H", self.take(2))[0]

    def i16(self):
        return struct.unpack(">h", self.take(2))[0]

    def u32(self):
        return struct.unpack(">I", self.take(4))[0]

    def base128(self):
        value = 0
        for _ in range(5):
            b = self.u8()
            value = (value << 7) | (b & 0x7F)
            if not b & 0x80:
                return value
        raise ValueError("bad UIntBase128")

    def u255(self):
        code = self.u8()
        if code == 253:
            return self.u16()
        if code == 255:
            return self.u8() + 253
        if code == 254:
            return self.u8() + 506
        return code


def triplet(flag, glyphs):
    def sign(f, v):
        return v if f & 1 else -v

    f = flag & 0x7F
    if f < 10:
        return 0, sign(f, ((f & 14) << 7) + glyphs.u8())
    if f < 20:
        return sign(f, (((f - 10) & 14) << 7) + glyphs.u8()), 0
    if f < 84:
        b0, b1 = f - 20, glyphs.u8()
        return sign(f, 1 + (b0 & 0x30) + (b1 >> 4)), sign(f >> 1, 1 + ((b0 & 0x0C) << 2) + (b1 & 0x0F))
    if f < 120:
        b0, b1, b2 = f - 84, glyphs.u8(), glyphs.u8()
        return sign(f, 1 + ((b0 // 12) << 8) + b1), sign(f >> 1, 1 + (((b0 % 12) >> 2) << 8) + b2)
    if f < 124:
        b1, b2, b3 = glyphs.u8(), glyphs.u8(), glyphs.u8()
        return sign(f, (b1 << 4) + (b2 >> 4)), sign(f >> 1, ((b2 & 0x0F) << 8) + b3)
    return sign(f, glyphs.u16()), sign(f >> 1, glyphs.u16())


def rebuild_glyf(data):
    """Returns (glyf bytes, loca offsets, xMin per glyph)."""
    r = Reader(data)
    r.u16()
    options = r.u16()
    count = r.u16()
    r.u16()
    sizes = [r.u32() for _ in range(7)]
    n_contour, n_points, flags, glyphs, composites, bboxes, instructions = [Reader(r.take(s)) for s in sizes]
    if options & 1:
        r.take((count + 7) >> 3)
    bitmap = bboxes.take(((count + 31) >> 5) << 2)

    out, loca, xmins = bytearray(), [0], []
    for g in range(count):
        contours = n_contour.i16()
        has_box = bitmap[g >> 3] & (0x80 >> (g & 7))
        body, box = b"", None
        if contours > 0:
            ends, total = [], 0
            for _ in range(contours):
                total += n_points.u255()
                ends.append(total - 1)
            x = y = 0
            points = []
            for _ in range(total):
                f = flags.u8()
                dx, dy = triplet(f, glyphs)
                x, y = x + dx, y + dy
                points.append((x, y, dx, dy, not f & 0x80))
            code = instructions.take(glyphs.u255())
            box = (min(p[0] for p in points), min(p[1] for p in points), max(p[0] for p in points), max(p[1] for p in points))
            body = struct.pack(">%dH" % len(ends), *ends) + struct.pack(">H", len(code)) + code
            body += bytes(1 if p[4] else 0 for p in points)
            body += struct.pack(">%dh" % total, *[p[2] for p in points])
            body += struct.pack(">%dh" % total, *[p[3] for p in points])
        elif contours < 0:
            comp, hinted = bytearray(), False
            while True:
                f = composites.u16()
                size = 2 + (4 if f & 1 else 2) + (2 if f & 8 else 4 if f & 64 else 8 if f & 128 else 0)
                comp += struct.pack(">H", f) + composites.take(size)
                hinted |= bool(f & 0x100)
                if not f & 0x20:
                    break
            if hinted:
                code = instructions.take(glyphs.u255())
                comp += struct.pack(">H", len(code)) + code
            body = bytes(comp)
            if not has_box:
                raise ValueError("composite glyph without a bounding box")
        if has_box:
            box = struct.unpack(">4h", bboxes.take(8))
        if contours != 0:
            out += struct.pack(">h4h", contours, *box) + body
            out += b"\0" * (-len(out) % 4)
        loca.append(len(out))
        xmins.append(box[0] if contours != 0 else 0)
    return bytes(out), loca, xmins


def rebuild_hmtx(data, n_metrics, xmins):
    r = Reader(data)
    flags = r.u8()
    widths = [r.u16() for _ in range(n_metrics)]
    lsb = xmins[:n_metrics] if flags & 1 else [r.i16() for _ in range(n_metrics)]
    rest = xmins[n_metrics:] if flags & 2 else [r.i16() for _ in range(len(xmins) - n_metrics)]
    out = b"".join(struct.pack(">Hh", w, l) for w, l in zip(widths, lsb))
    return out + struct.pack(">%dh" % len(rest), *rest)


def checksum(data):
    data += b"\0" * (-len(data) % 4)
    return sum(struct.unpack(">%dI" % (len(data) // 4), data)) & 0xFFFFFFFF


def convert(woff2):
    r = Reader(woff2)
    if r.take(4) != b"wOF2":
        raise ValueError("not a WOFF2 file")
    flavor = r.take(4)
    r.u32()
    count = r.u16()
    r.u16()
    r.u32()
    compressed = r.u32()
    r.take(24)

    entries = []
    for _ in range(count):
        f = r.u8()
        tag = r.take(4).decode("latin-1") if f & 63 == 63 else TAGS[f & 63]
        version = f >> 6
        length = r.base128()
        transformed = version == 0 if tag in ("glyf", "loca") else version != 0
        stored = r.base128() if transformed else length
        entries.append((tag, transformed, stored))

    stream = Reader(brotli.decompress(r.take(compressed)))
    tables, moved = {}, {}
    for tag, transformed, stored in entries:
        tables[tag] = stream.take(stored)
        moved[tag] = transformed

    xmins = None
    if moved.get("glyf"):
        tables["glyf"], loca, xmins = rebuild_glyf(tables["glyf"])
        tables["loca"] = struct.pack(">%dI" % len(loca), *loca)
        head = bytearray(tables["head"])
        head[50:52] = struct.pack(">h", 1)
        tables["head"] = bytes(head)
    if moved.get("hmtx"):
        n_metrics = struct.unpack(">H", tables["hhea"][34:36])[0]
        tables["hmtx"] = rebuild_hmtx(tables["hmtx"], n_metrics, xmins)

    head = bytearray(tables["head"])
    head[8:12] = b"\0\0\0\0"
    tables["head"] = bytes(head)

    names = sorted(tables)
    power = 1
    while power * 2 <= len(names):
        power *= 2
    out = bytearray(flavor + struct.pack(">4H", len(names), power * 16, power.bit_length() - 1, len(names) * 16 - power * 16))
    offset = 12 + 16 * len(names)
    head_at = 0
    for tag in names:
        data = tables[tag]
        out += tag.encode("latin-1") + struct.pack(">3I", checksum(data), offset, len(data))
        if tag == "head":
            head_at = offset
        offset += len(data) + (-len(data) % 4)
    for tag in names:
        out += tables[tag] + b"\0" * (-len(tables[tag]) % 4)
    out[head_at + 8:head_at + 12] = struct.pack(">I", (0xB1B0AFBA - checksum(bytes(out))) & 0xFFFFFFFF)
    return bytes(out)


if __name__ == "__main__":
    with open(sys.argv[1], "rb") as source:
        result = convert(source.read())
    with open(sys.argv[2], "wb") as target:
        target.write(result)

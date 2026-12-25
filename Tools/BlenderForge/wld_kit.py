"""Shared pieces for the wildlands buildings and camp works (generated/wld_*.py): timber, roofs, walls and the finish call.

Units are metres, Z up, front faces -Y, origin at floor centre. One board tile is 2 m.
"""
import math, random


class Site:
    """One model being built: its parts, its materials and a seeded random for the hand-made irregularity."""
    def __init__(self, k, seed):
        self.k = k; self.P = []; self.R = random.Random(seed)
        self.log = k.wood('log', '#6a4526', '#2b180b', axis=2, scale=8); self.beam = k.wood('beam', '#4a3019', '#1c0f07', axis=0, scale=9)
        self.plank = k.wood('plank', '#765232', '#332011', axis=2, scale=11); self.cut = k.wood('cut', '#a8804f', '#5a3b20', axis=2, scale=14)
        self.rope = k.cloth('rope', '#8a7248', '#3f3020', .1); self.iron = k.metal('iron', '#4d515b', '#b3aea4', '#14110e', .6, 1.0, 9, .012, rust='#5e3520')
        self.stone = k.stone('stone', '#6d6a63', '#38352f', '#a19d92', 3.5); self.dark = k.stone('mortar', '#46423b', '#24211d', '#6a655a', 6, cracks=False)
        self.plaster = k.stone('plaster', '#b9a780', '#7d6c4c', '#d8caa5', 2.2, smooth=.12, cracks=False)
        self.shingle = [k.wood(f'shingle{i}', c, d, axis=1, scale=12) for i, (c, d) in enumerate((('#6b3a2a', '#2e160f'), ('#7a4530', '#361a11'), ('#5a3226', '#24120c')))]
        self.slate = [k.stone(f'slate{i}', c, d, l, 7, cracks=False) for i, (c, d, l) in enumerate((('#4a5362', '#242a35', '#737d8e'), ('#545d6c', '#2a303b', '#7f899a')))]
        self.glass = k.metal('glass', '#1c2733', '#5b7286', '#05080c', .9, .2, 6, .006)

    def add(self, o, m, c=35):
        self.P.append(self.k.part(o, m, None, 'Mesh_Body', c)); return o

    def box(self, size, loc, m, rot=(0, 0, 0), b=.02):
        return self.add(self.k.box(size, loc, rot, b, 1), m)

    def beam_between(self, a, b, w, m, d=None):
        """A square timber from a to b."""
        from mathutils import Vector
        a, b = Vector(a), Vector(b); v = b - a
        o = self.k.box((v.length, d or w, w), b=.012, seg=1)
        q = Vector((1, 0, 0)).rotation_difference(v.normalized())
        o.data.transform(q.to_matrix().to_4x4()); self.k.place(o, (a + b) / 2)
        return self.add(o, m)

    def log_post(self, x, y, h, r, m=None, point=True, z=0.0):
        R = self.R; lean = (R.uniform(-1.2, 1.2), R.uniform(-1.2, 1.2), R.uniform(0, 45))
        shaft = self.k.cyl(r, h, n=9, r2=r * .9)
        self.k.place(shaft, (x, y, z), lean); self.add(shaft, m or self.log, 30)
        if point:
            tip = self.k.cyl(r * .9, r * 2.1, n=9, r2=.012)
            self.k.place(tip, (0, 0, h)); self.k.place(tip, (x, y, z), lean); self.add(tip, self.cut, 30)

    def gable_roof(self, w, d, z, rise, mats, over=.3, rows=7, ridge=None):
        """Ridge along X over a w x d house whose walls end at height z: overlapping courses of shingles down both slopes."""
        R = self.R; half = d / 2 + over; slope = math.hypot(half, rise); a = math.degrees(math.atan2(rise, half))
        for s in (-1, 1):
            for i in range(rows):
                t0 = i / rows; t = t0 + .5 / rows
                y = s * half * (1 - t); zc = z + rise * t + .02 + .012 * (i % 2)
                x = -w / 2 - over * .7; end = w / 2 + over * .7
                while x < end - .05:
                    bw = min(R.uniform(.34, .62), end - x)
                    self.box((bw - .012, slope / rows * 1.22, .07), (x + bw / 2, y, zc + R.uniform(-.008, .008)), R.choice(mats), (-s * a + R.uniform(-1.5, 1.5), 0, 0), .012)
                    x += bw
        self.box((w + over * 1.5, .2, .14), (0, 0, z + rise + .07), ridge or self.beam)
        for x in (-w / 2, w / 2):                                  # the gable triangles under the slopes
            self.add(self.k.prism([(-d / 2, 0), (d / 2, 0), (0, rise * (d / 2) / half + .02)], .16, .0, loc=(x - math.copysign(.08, x), 0, z), rot=(0, 0, 90)), self.plaster)
            for s in (-1, 1):
                self.beam_between((x, s * half, z - .02), (x, 0, z + rise + .02), .13, self.beam)
            self.beam_between((x, 0, z), (x, 0, z + rise * .85), .12, self.beam)
            self.beam_between((x, -d / 2, z + .05), (x, d / 2, z + .05), .14, self.beam)

    def stone_course(self, w, d, h, z=0.0, block=.55, course=.32, t=.34):
        """Rough ashlar round a w x d footprint over a mortar core."""
        R = self.R
        self.box((w - .1, d - .1, h), (0, 0, z + h / 2), self.dark, b=0)
        rows = max(1, round(h / course)); ch = h / rows
        for i in range(rows):
            for axis, length, off in ((0, w, -d / 2 + t / 2), (0, w, d / 2 - t / 2), (1, d, -w / 2 + t / 2), (1, d, w / 2 - t / 2)):
                x = -length / 2 + (t * .5 if axis else 0); end = length / 2 - (t * .5 if axis else 0)
                first = R.uniform(.25, block) if i % 2 else block
                while x < end - .04:
                    bw = min(first if first else R.uniform(block * .7, block * 1.35), end - x); first = None
                    size = (bw - .03, t + R.uniform(-.02, .025), ch - .03); at = (x + bw / 2, off, z + (i + .5) * ch)
                    if axis: size = (size[1], size[0], size[2]); at = (at[1], at[0], at[2])
                    self.box(size, at, self.stone, b=.035); x += bw

    def timber_frame(self, w, d, h, z=0.0, braces=True):
        """Plaster walls with a frame of posts, rails and braces standing proud of them."""
        self.box((w - .12, d - .12, h), (0, 0, z + h / 2), self.plaster, b=0)
        xs = [-w / 2 + i * w / max(2, round(w / 1.5)) for i in range(max(2, round(w / 1.5)) + 1)]
        ys = [-d / 2 + i * d / max(2, round(d / 1.5)) for i in range(max(2, round(d / 1.5)) + 1)]
        for y, s in ((-d / 2 + .05, -1), (d / 2 - .05, 1)):
            for x in xs: self.box((.16, .14, h), (min(w / 2 - .08, max(-w / 2 + .08, x)), y, z + h / 2), self.beam)
            for zz in (z + .08, z + h - .08): self.box((w, .15, .16), (0, y, zz), self.beam)
            if braces:
                for x0, x1 in ((xs[0], xs[1]), (xs[-1], xs[-2])): self.beam_between((x0 + .1 * (1 if x1 > x0 else -1), y, z + .2), (x1, y, z + h - .2), .12, self.beam)
        for x, s in ((-w / 2 + .05, -1), (w / 2 - .05, 1)):
            for y in ys[1:-1]: self.box((.14, .16, h), (x, y, z + h / 2), self.beam)
            for zz in (z + .08, z + h - .08): self.box((.15, d, .16), (x, 0, zz), self.beam)
            if braces:
                for y0, y1 in ((ys[0], ys[1]), (ys[-1], ys[-2])): self.beam_between((x, y0 + .1 * (1 if y1 > y0 else -1), z + h - .2), (x, y1, z + .2), .12, self.beam)

    def door(self, x, y, w=1.0, h=2.0, z=0.0, face=-1):
        n = max(3, round(w / .22))
        for i in range(n): self.box((w / n - .015, .08, h - self.R.uniform(0, .03)), (x - w / 2 + (i + .5) * w / n, y + face * .02, z + h / 2), self.plank, b=.01)
        for zz in (z + h * .22, z + h * .74): self.box((w - .06, .05, .09), (x, y + face * .07, zz), self.iron, b=.008)
        self.add(self.k.torus(.07, .016, 12, 6, (x + w * .3, y + face * .09, z + h * .46), (90, 0, 0)), self.iron)
        for s in (-1, 1): self.box((.13, .18, h + .1), (x + s * (w / 2 + .06), y, z + (h + .1) / 2), self.beam)
        self.box((w + .34, .2, .16), (x, y, z + h + .12), self.beam)

    def window(self, x, y, z, w=.62, h=.7, face=-1, shutters=True):
        self.box((w, .06, h), (x, y + face * .01, z), self.glass, b=0)
        for s in (-1, 1): self.box((.08, .12, h + .12), (x + s * w / 2, y + face * .04, z), self.beam, b=.01)
        for s in (-1, 1): self.box((w + .16, .14, .08), (x, y + face * .05, z + s * h / 2), self.beam, b=.01)
        self.box((.035, .05, h), (x, y + face * .05, z), self.beam, b=.004); self.box((w, .05, .035), (x, y + face * .05, z), self.beam, b=.004)
        if shutters:
            for s in (-1, 1): self.box((w * .42, .05, h), (x + s * (w / 2 + w * .26), y + face * .05, z), self.plank, b=.008)

    def finish(self, aid, tags, size=1024):
        self.k.finish(aid, self.P, None, (), size, tags, bevel_r=.008, ao_dist=.45, cav_dist=.04, lod=True)

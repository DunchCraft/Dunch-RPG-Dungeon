"""Waygate to Act II: a voussoir arch between carved piers, two tiles wide.
Mesh_Arch is always shown; Chains_Sealed (padlocked chains) and Portal_Unsealed (swirling gate) are alternates."""
import math, random
from generated.prop_soul_brazier import skull, chain, spline

SPRING, RI, RO = 1.98, 1.08, 1.50                       # springing height, intrados and extrados radius: opening 2.16 m wide, 3.0 m tall


# ---------------------------------------------------------------- stone cutting (shared with prop_cellar_stairwell)
def pocked(k, name, base, dark, light, scale, **kw):
    """Kit stone plus scattered chisel pocks, the small-scale wear of the dungeon pack."""
    x = k.stone(name, base, dark, light, scale, **kw); p = x.math('MULTIPLY', x.ramp(x.noise(11, 3, .55), [(.60, 0), (.66, 1)]), x.ramp(x.noise(2.3, 2), [(.42, 0), (.58, 1)]))
    x.ch['albedo'] = x.mix(x.math('MULTIPLY', p, .55), x.ch['albedo'], k.hexc(dark)); x.ch['normal'] = x.bump(x.math('SUBTRACT', 1.0, p), .7, .012, x.ch['normal']); return x


def hew(k, R, o, chips=1, jit=.012, b=.016):
    """Hand-cut look: nudge the corners, knock some off with flat strikes, then bevel every arris."""
    import bmesh
    from mathutils import Vector
    for v in o.data.vertices: v.co += Vector([R.uniform(-jit, jit) for _ in range(3)])
    for _ in range(chips):
        n = Vector((R.choice((-1, 1)) * R.uniform(.45, 1), R.choice((-1, -1, 1)) * R.uniform(.45, 1), R.choice((-1, 1, 1)) * R.uniform(.45, 1))).normalized(); v = max((v.co.copy() for v in o.data.vertices), key=n.dot); bm = bmesh.new(); bm.from_mesh(o.data)
        g = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=v - n * R.uniform(.025, .065), plane_no=n, clear_outer=True); bmesh.ops.holes_fill(bm, edges=[e for e in g['geom_cut'] if isinstance(e, bmesh.types.BMEdge)], sides=0); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); bm.to_mesh(o.data); bm.free(); settle(o)
    k.bevel(o, b * R.uniform(.8, 1.25), 1, 25); settle(o); return o


def settle(o):
    """Rebuild a mesh with its vertices and faces in sorted order, rounded to a micron. The threaded exact solver and some bmesh
    cuts return them in a different order on every run, and whatever is order-dependent afterwards would drift."""
    import bpy
    me = o.data; key = [tuple(round(c, 5) + 0.0 for c in v.co) for v in me.vertices]; order = sorted(range(len(key)), key=key.__getitem__); at = {v: i for i, v in enumerate(order)}; F = []
    for f in me.polygons: q = [at[i] for i in f.vertices]; i = q.index(min(q)); F.append((tuple(q[i:] + q[:i]), f.material_index))
    F.sort(); new = bpy.data.meshes.new(me.name); new.from_pydata([tuple(round(c, 6) for c in me.vertices[v].co) for v in order], [], [f for f, _ in F]); new.polygons.foreach_set('material_index', [m for _, m in F])
    for m in me.materials: new.materials.append(m)
    new.update(); o.data = new; bpy.data.meshes.remove(me)


def engrave(k, o, strokes, m, M=None):
    """Cut strokes one at a time (a self-overlapping cutter confuses the exact solver) into a triangulated block: hand-cut
    blocks have non-planar quads, which the solver does not accept as a closed volume and answers with an almost empty mesh."""
    import bmesh
    for s in strokes:
        if M: s.data.transform(M)
        bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.triangulate(bm, faces=bm.faces[:]); bm.to_mesh(o.data); bm.free(); k.boolean(o, k.part(s, m)); settle(o)
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.dissolve_limit(bm, angle_limit=.004, verts=bm.verts[:], edges=bm.edges[:], delimit={'MATERIAL'}); bm.to_mesh(o.data); bm.free(); settle(o)


def bite(k, R, o, m, n=1):
    """Strike a rough notch out of a front or back arris, like the pack's columns. The arrises are the long thin chamfer faces."""
    for _ in range(n):
        V = o.data.vertices; long = lambda f: max((V[a].co - V[b].co for a, b in f.edge_keys), key=lambda d: d.length); F = sorted(o.data.polygons, key=lambda f: -long(f).length ** 2 / max(f.area, 1e-6))[:10]
        f = max(R.sample(F, min(5, len(F))), key=lambda f: abs(f.normal.y) + R.random() * .5); r = R.uniform(.045, .07); at = f.center + long(f) * R.uniform(-.3, .3) + f.normal * r * .45
        c = k.ball(r, (0, 0, 0), 1, (1.5, 1, 1)); k.displace(c, r * .5, 6, R.randint(0, 99), 1); engrave(k, o, [k.place(c, at, [R.uniform(0, 180) for _ in range(3)])], m)
    return o


# ---------------------------------------------------------------- model
def build(k):
    import bmesh
    from mathutils import Matrix, Vector
    R = random.Random(42); P = []
    tones = [pocked(k, 'stone_a', '#62656f', '#33353e', '#959aa6', 5.0), pocked(k, 'stone_b', '#595c68', '#2d2f39', '#8a8f9c', 5.5, cracks=False), pocked(k, 'stone_c', '#70727a', '#3b3c45', '#a6a8b0', 4.2, cracks=False)]; base = pocked(k, 'stone_moss', '#5a5e66', '#2a2d32', '#8b8f96', 4.6, moss='#3f5230', cracks=False); void = k.stone('stone_core', '#1d1d23', '#0e0e12', '#2a2a31', 5, cracks=False)
    iron = k.metal('iron', '#4d515b', '#b3aea4', '#14110e', .6, 1.0, 9, .012, rust='#5e3520'); gold = k.metal('gold', '#9a7234', '#f0d391', '#2c1a0a', .8, 1.0, 10); dark = k.bone('socket', '#15161c', '#050507', 6, .1)
    teal = k.glow('rune', '#1fb4c4', .9, '#4fe2ea', 5); red = k.glow('sigil', '#d3160f', 1.0, '#ff4a22', 5)

    def add(o, m=None, mesh='Mesh_Arch', c=24): P.append(k.part(o, m, None, mesh, c)); return o

    def block(size, loc, chips=1, jit=.010, b=.016, m=None): m = m or R.choice(tones); return bite(k, R, add(k.place(hew(k, R, k.box(size, b=0), chips, jit, b), loc), m), m, chips and R.randint(0, 1))

    def rune(seed, size, t=.030, d=.05, wide=.30):       # letters built from staves and slanted twigs, like cut futhark
        r = random.Random(seed); h, w = size / 2, size * wide; S = [((0, -h), (0, h))] if r.random() < .5 else [((-w, -h), (-w, h)), ((w, -h), (w, h))]; x = S[0][0][0]
        for y in r.sample((-.55, -.1, .35, .75), 2): e = (w if x < 0 else r.choice((-w, w))); S.append(((x, y * h), (e, (y + r.choice((-.45, .45))) * h)))
        return [k.box((math.hypot(b[0] - a[0], b[1] - a[1]) + t * .7, d * (1 + .08 * i), t * r.uniform(.9, 1.1)), ((a[0] + b[0]) / 2, 0, (a[1] + b[1]) / 2), (0, -math.degrees(math.atan2(b[1] - a[1], b[0] - a[0])), 0), 0) for i, (a, b) in enumerate(S)]      # every stroke has its own depth: coplanar floors break the solver

    def arc(r, a, y=0.0): return Vector((r * math.cos(a), y, SPRING + r * math.sin(a)))
    # ------------------------------------------------ piers: stepped plinth, coursed ashlar, engaged octagonal pilaster front and back, impost
    for s in (-1, 1):
        block((.92, .98, .19), (s * 1.53, 0, .095), 2, .008, .024, base); block((.84, .88, .15), (s * 1.50, 0, .262), 1, .008, .034, base)
        add(k.box((.64, .60, SPRING - .38), (s * 1.44, 0, (SPRING + .26) / 2), b=0), void); z = .345
        for i, h in enumerate((.40, .36, .42, .30)):
            split = i % 2; w = .74 + R.uniform(-.015, .015); g = .014
            for cx, bw in (((-.19, .36), (.185, .37)) if split else ((0, w),)): block((bw, .70 + R.uniform(-.02, .02), h - g), (s * 1.455 + cx, 0, z + h / 2), R.choice((0, 1, 1, 2)))
            z += h
        for f in (-1, 1):
            y = f * .355; x = s * 1.50; add(k.place(hew(k, R, k.box((.44, .20, .15), b=0), 0, .004, .02), (x, y, .415)), tones[2]); shaft = k.part(k.bevel(k.box((.31, .20, 1.09), b=0), .055, 1), tones[f > 0]); k.place(shaft, (x, y, 1.02))
            # a pointed niche with a glowing rune sits in each shaft
            niche = k.part(k.prism([(-.075, -.34), (.075, -.34), (.075, .20), (0, .34), (-.075, .20)], .07, 0), void); k.place(niche, (x, y + f * .10, 1.02)); k.boolean(shaft, niche); engrave(k, shaft, [k.place(q, (x, y + f * .068, .98)) for q in rune(70 + s + f * 3, .34, .024, .03, .13)], teal); add(shaft)
            add(k.place(k.bevel(k.box((.36, .22, .05), b=0), .015, 1), (x, y, .515)), tones[2]); add(k.place(k.bevel(k.box((.36, .22, .05), b=0), .015, 1), (x, y, 1.545)), tones[2])
            add(k.prism([(-.16, 0), (.16, 0), (.225, .16), (.225, .22), (-.225, .22), (-.225, .16)], .25, .012, 1, (x, y, 1.572)), tones[0])
        block((.88, .94, .13), (s * 1.475, 0, 1.880), 1, .006, .022, tones[2]); block((.80, .84, .075), (s * 1.455, 0, 1.944), 0, .004, .014, tones[1])
    # ------------------------------------------------ arch ring: twelve voussoirs with engraved runes, chipped and slightly out of line
    N = 13; da = math.pi / N; add(k.prism([(p.x, p.z) for p in [arc(RI + .03, i * math.pi / 26) for i in range(27)] + [arc(RO - .04, i * math.pi / 26) for i in range(26, -1, -1)]], .60, 0), void, c=40)
    for i in range(N):
        if i == N // 2: continue
        g = .0065; a0, a1, am = i * da + g, (i + 1) * da - g, (i + .5) * da; ro = RO + R.uniform(-.02, .05); q = [(p.x, p.z) for p in (arc(RI, a0), arc(ro, a0), arc(ro, a1), arc(RI, am + da / 2 - g))]
        o = add(hew(k, R, k.prism(q, .76 + R.uniform(-.03, .04), 0), R.choice((0, 1, 1, 2)), .009, .018), m := R.choice(tones)); bite(k, R, o, m, R.randint(0, 2))
        for f in (-1, 1):                              # turn each letter so its top points away from the arch centre
            c = arc((RI + ro) / 2, am, f * max(v.co.y * f for v in o.data.vertices)); engrave(k, o, rune(i * 5 + f, .225, .028, .05), teal, Matrix.Translation(c) @ Matrix.Rotation(math.pi / 2 - am, 4, 'Y') @ Matrix.Rotation(math.pi * (f > 0), 4, 'Z'))
    # ------------------------------------------------ keystone: crowned skull on the front, ringed sigil on the back, gabled cap
    a = da / 2 - .006; r0, top = RI - .05, SPRING + RO + .16; o = add(hew(k, R, k.prism([(-math.sin(a) * r0, SPRING + r0), (math.sin(a) * r0, SPRING + r0), (.23, top), (-.23, top)], .88, 0), 0, .004, .026), tones[2])
    engrave(k, o, [k.lathe([(.125, -.025), (.150, -.025), (.150, .025), (.125, .025)], 16, (0, .44, top - .30), (90, 0, 0), True)] + [k.place(q, (0, .44, top - .30)) for q in rune(9, .17, .024)], teal)
    block((.58, 1.0, .09), (0, 0, top + .050), 1, .005, .02, tones[1]); add(hew(k, R, k.prism([(-.24, 0), (.24, 0), (.055, .20), (-.055, .20)], .74, 0, loc=(0, 0, top + .10)), 1, .008, .02), tones[0])
    s = skull(k, .58, tones[2], dark, 300, True, teal); k.place(s, (0, -.44, SPRING + RI - .085), (-6, 0, 0)); add(s, c=40)
    cz = SPRING + RI + .365; C = lambda r, t, z: (r * .86 * math.cos(t), -.470 + r * math.sin(t), z)                     # the crown is worn low on the brow, so its back half is buried in the keystone
    band = k.lathe([(.240, 0), (.264, .010), (.264, .060), (.240, .070), (.218, .060), (.218, .010)], 18, close=True); add(k.place(band, (0, -.470, cz), (-6, 0, 0), (.86, 1, 1)), gold)
    for i in range(9):
        t = math.radians(180 + i * 22.5); h = .21 if i % 2 == 0 else .12; add(k.place(k.cyl(.042, h, (0, 0, 0), (0, 0, 45), 4, .003), C(.242, t, cz + .055 - .025 * math.sin(t))), gold)
        if i % 2 == 0: add(k.ball(.021, C(.264, t, cz + .035 - .028 * math.sin(t)), 1), teal)
    # ------------------------------------------------ haunches: stepped masonry behind the ring; one whole pinnacle, one snapped off
    for s in (-1, 1):
        z = SPRING + .010
        for i, (h, xo) in enumerate(((.36, 1.90), (.33, 1.63), (.36, 1.60))):
            z1 = z + h - .016; xi = [math.sqrt((RO + .055) ** 2 - (v - SPRING) ** 2) for v in (z, (z + z1) / 2, z1)]; q = [(xi[0], z), (xo, z)] + ([(xo - .015, z1)] if i < 2 else [(xo - .02, z + .11), (xi[2] + .13, z1)]) + [(xi[2], z1), (xi[1], (z + z1) / 2)]
            add(hew(k, R, k.prism([(s * x, v) for x, v in (q if s > 0 else q[::-1])], .64 - .06 * i, 0), 1, .008, .018), R.choice(tones)); z += h
        x = s * 1.765; z = SPRING + .365; block((.25, .36, .10), (x, 0, z + .045), 0, .004, .016, tones[1]); o = k.prism([(-.095, 0), (.095, 0), (.095, .42), (-.095, .42)], .26, 0)
        if s > 0:                                      # sheared through on a slant
            bm = bmesh.new(); bm.from_mesh(o.data); g = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=(0, 0, .27), plane_no=(-.45, -.25, .8), clear_outer=True); bmesh.ops.holes_fill(bm, edges=[e for e in g['geom_cut'] if isinstance(e, bmesh.types.BMEdge)], sides=0); bm.to_mesh(o.data); bm.free(); settle(o)
        add(k.place(hew(k, R, o, 1, .005, .014), (x, 0, z + .09)), tones[0])
        if s < 0:
            block((.27, .38, .07), (x, 0, z + .535), 0, .004, .016, tones[2]); add(k.place(k.cyl(.165, .46, (0, 0, 0), (0, 0, 45), 4, .022, .012, 1), (x, 0, z + .565), scale=(.95, 1.25, 1)), tones[1]); add(k.ball(.040, (x, 0, z + 1.045), 2), tones[2])
    for i, x in enumerate((-.71, 0, .71)): block((.69, .92 + .04 * (i % 2), .09), (x, 0, .002), 1, .004, .014, base)       # worn threshold, 5 cm proud of the floor
    for x, y, r in ((1.86, -.62, .10), (1.70, -.70, .06), (-1.80, .66, .08)): o = k.ball(r, (0, 0, 0), 1, (1.1, .9, .7)); k.displace(o, r * .5, .7 / r * .3, int(r * 100), 1); mn, _ = k.world_bounds([o]); add(k.place(o, (x, y, -mn.z - .006)), tones[0], c=15)
    # ------------------------------------------------ sealed: six chains hold a great padlock in the middle of the opening
    L = lambda o, m=None, c=35: add(o, m, 'Chains_Sealed', c); O = Vector((0, -.12, 1.56)); wr, lh, lw = .029, .120, .066
    ends = [(Vector((s * RI * math.cos(.66), -.12, SPRING + RI * math.sin(.66))), Vector((s * .255, 0, .265)), (s * -math.cos(.66), 0, -math.sin(.66))) for s in (-1, 1)] + [(Vector((s * 1.085, -.12, .62)), Vector((s * .24, 0, -.24)), (-s, 0, 0)) for s in (-1, 1)] + [(Vector((s * 1.085, -.12, 1.62)), Vector((s * .325, 0, .02)), (-s, 0, 0)) for s in (-1, 1)]
    for i, (e, b, n) in enumerate(ends):
        A = O + b; d = (e - A).normalized(); q = Vector(n).to_track_quat('Z', 'Y').to_euler(); q = [math.degrees(v) for v in q]
        L(chain(k, [A + d * .03, (A + e) / 2 - Vector((0, 0, .045 if i > 3 else .030)), e - d * .055], iron, wr, lh, lw, 10, 5, 90 * (i % 2) + 12, 7, i)); L(k.cyl(.078, .085, A - d * .012, [math.degrees(v) for v in d.to_track_quat('Z', 'Y').to_euler()], 8, .055, .008, 1), iron)
        plate = k.box((.23, .23, .045), b=.012, seg=1); boss = k.cyl(.092, .085, (0, 0, .015), n=8, r2=.062, b=.010, seg=1); R4 = [k.ball(.019, (x, y, .024), 1) for x in (-.082, .082) for y in (-.082, .082)]
        for o in [plate, boss] + R4: L(k.place(o, e + Vector(n) * .004, q), iron)
    body = [(-.18, -.355), (.18, -.355), (.335, -.155), (.335, .295), (-.335, .295), (-.335, -.155)]; lock = k.part(k.prism(body, .27, .024, 2, O), iron); L(k.prism([(x * 1.075, z * 1.075) for x, z in body], .15, .016, 1, O), iron)
    L(k.tube(spline([O + Vector(v) for v in ((-.155, 0, .24), (-.155, 0, .42), (-.115, 0, .53), (0, 0, .58), (.115, 0, .53), (.155, 0, .42), (.155, 0, .24))], 13), .045, 8), iron)
    for x in (-.155, .155): L(k.cyl(.070, .055, O + Vector((x, 0, .290)), n=10, b=.010, seg=1), gold)
    for f in (-1, 1):
        F = O + Vector((0, f * .135, -.020)); ring = lambda a, b, d=.03: k.lathe([(a, -d), (b, -d), (b, d), (a, d)], 24, F, (90, 0, 0), True)
        bar = lambda a, b, d, t=.026: k.place(k.box((math.hypot(b[0] - a[0], b[1] - a[1]) + t * .6, d, t), b=0), F + Vector(((a[0] + b[0]) / 2, 0, (a[1] + b[1]) / 2)), (0, -math.degrees(math.atan2(b[1] - a[1], b[0] - a[0])), 0))
        T = [(.196 * math.cos(math.radians(v)), .196 * math.sin(math.radians(v))) for v in (270, 30, 150)]; engrave(k, lock, [ring(.206, .236)] + [bar(T[i], T[(i + 1) % 3], .044 + .005 * i) for i in range(3)] + [k.cyl(.045, .06, F + Vector((0, -.03, .021)), (-90, 0, 0), 10), k.prism([(-.035, -.088), (.035, -.088), (.014, .02), (-.014, .02)], .068, 0, loc=F)], red)
        for x, z in ((-.280, .240), (.280, .240), (-.280, -.125), (.280, -.125)): L(k.ball(.026, O + Vector((x, f * .134, z)), 1), gold)
    L(lock)
    # ------------------------------------------------ unsealed: a lens of spiralling light, with rune stones torn loose around its rim
    G = lambda o, m=None, c=60: add(o, m, 'Portal_Unsealed', c); cz, wr = 1.58, RI + .035

    def reach(t):                                      # distance from the swirl's eye to the arch outline in direction t
        lo, hi = 0.0, 3.0
        for _ in range(24): m = (lo + hi) / 2; x, z = m * math.cos(t), cz + m * math.sin(t); ok = z > .035 and (abs(x) < wr if z < SPRING else math.hypot(x, z - SPRING) < wr); lo, hi = (m, hi) if ok else (lo, m)
        return lo
    ns, nr = 54, 13; T = [i * 2 * math.pi / ns for i in range(ns)]
    for x in (-wr, wr): t = math.atan2(.036 - cz, x) % (2 * math.pi); T[min(range(ns), key=lambda i: abs(T[i] - t))] = t                  # keep the two lower corners square
    wave = lambda e, t: .5 + .5 * math.sin(3 * t + 7.0 * math.log(e / 1.2 + .12)); bm = bmesh.new(); pp = bm.verts.layers.float_vector.new('pp'); rim = None
    for f in (-1, 1):
        rings = []
        for j in range(nr, 0, -1):
            q = (j / nr) ** 1.15
            if j == nr and rim: rings.append(rim); continue
            rings.append([bm.verts.new((q * reach(t) * math.cos(t), f * (0 if j == nr else .035 + .13 * (1 - q * q) + .085 * wave(q * reach(t), t) * math.sin(math.pi * q) ** .7), cz + q * reach(t) * math.sin(t))) for t in T])
            for v, t in zip(rings[-1], T): v[pp] = (v.co.x / 1.2, (v.co.z - cz) / 1.2, q)           # rest position for the swirl shader, plus the 0..1 rim distance
        rim = rings[0]; eye = bm.verts.new((0, f * .11, cz))                      # the eye is drawn inwards like a whirlpool
        for a, b in zip(rings, rings[1:]):
            for i in range(ns): bm.faces.new([a[i], a[(i + 1) % ns], b[(i + 1) % ns], b[i]][::-f])
        for i in range(ns): bm.faces.new([rings[-1][i], rings[-1][(i + 1) % ns], eye][::-f])
    x = k.Mat('portal'); at = x.node('ShaderNodeAttribute', attribute_name='pp').outputs['Vector']; sp = x.node('ShaderNodeSeparateXYZ'); x.put(sp.inputs[0], at); u, v = sp.outputs[0], sp.outputs[1]
    rad = x.math('SQRT', x.math('ADD', x.math('MULTIPLY', u, u), x.math('MULTIPLY', v, v))); spin = lambda arms, tight, amt, sc: x.math('ADD', x.math('ADD', x.math('MULTIPLY', x.math('ARCTAN2', v, u), arms), x.math('MULTIPLY', x.math('LOGARITHM', x.math('ADD', rad, .12), math.e), tight)), x.math('MULTIPLY', x.math('SUBTRACT', x.noise(sc, 5, .6, at), .5), amt))
    unit = lambda ph: x.math('ADD', x.math('MULTIPLY', x.math('SINE', ph), .5), .5); w = x.math('ADD', x.math('MULTIPLY', unit(spin(3, 7.0, 2.6, 3.2)), .78), x.math('MULTIPLY', unit(spin(12, 28.0, 6.0, 4.0)), .22)); hx = k.hexc         # three broad arms carrying finer strands
    c = x.ramp(w, [(.06, hx('#0d0326')), (.34, hx('#3b159c')), (.60, hx('#1b6fb8')), (.80, hx('#17b3bd')), (.98, hx('#5fe6dc'))]); c = x.mix(x.ramp(rad, [(.03, 1), (.24, 0)]), c, hx('#9af5ee')); c = x.mix(x.ramp(sp.outputs[2], [(.84, 0), (.985, 1)]), c, hx('#6a35e0'))
    x.ch.update(albedo=x.mix(.6, c, (0, 0, 0)), emit=c, smooth=.7, bevel=0.0); G(k._obj(bm, 'swirl'), x)
    for i in range(11):
        t = math.radians(i * 360 / 11 + R.uniform(-8, 8)); q = R.uniform(.72, .86); f = -1 if i % 3 else 1; sz = R.uniform(.10, .17); o = k.part(hew(k, R, k.box((sz * 1.4, sz * .9, sz * 1.9), b=0), 3, sz * .16, sz * .09), R.choice(tones)); y = f * max(v.co.y * f for v in o.data.vertices)
        engrave(k, o, [k.place(g, (0, y * .96, 0)) for g in rune(200 + i, sz * 1.15, sz * .17, sz * .35)], teal); d = min(q * reach(t), (.98 - sz) / max(abs(math.cos(t)), .01)); G(k.place(o, (d * math.cos(t), f * R.uniform(.32, .46), cz + d * math.sin(t)), [R.uniform(-22, 22) for _ in range(3)]), c=30)
    k.finish('prop_waygate_act2', P, None, (), 2048, ['prop', 'gate', 'portal', 'landmark'], {'Mesh_Arch': {'emissionIntensity': 1.6}, 'Chains_Sealed': {'emissionIntensity': 2.0, 'stateOf': 'sealed'}, 'Portal_Unsealed': {'surface': 'transparent', 'alpha': .85, 'emissionIntensity': 2.4, 'defaultHidden': True, 'stateOf': 'unsealed'}}, {}, bevel_r=.010, ao_dist=.40, cav_dist=.05)

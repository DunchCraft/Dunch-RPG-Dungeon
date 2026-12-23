"""Poltergeist Blade-Swarm: a cracked runic dodecahedron stapled around a burning cyan heart, circled by three ruined swords.

Every sword is modelled at the origin (blade +Z, cutting edge +X, flat +-Y, grip at 0) and moved onto its socket bone. The
socket bones carry the same axes, so any w_* weapon parented to sword_socket_a/b/c with an identity transform lines up."""
import math, random
import numpy as np
from mathutils import Matrix, Quaternion, Vector as V

UP, HEART = V((0, 0, 1)), V((0, 0, 1.1))
FRAC = (.20, .36, .64, .80)                                                       # bevel, fuller, fuller, bevel across a double-edged blade


def frame(d, n):
    """Rotation whose columns are edge (X), flat normal (Y) and blade direction (Z)."""
    z = V(d).normalized(); y = (V(n) - z * z.dot(V(n))).normalized(); return Matrix((y.cross(z), y, z)).transposed()


def loft(k, stations, jag0=None, jag1=None):
    """Blade from cross-sections (left xz, right xz, four fractions, half thickness, fuller depth). jag0 / jag1 tear an end into a
    fracture; the torn faces come back as a second object so they can glow."""
    import bmesh
    bm = bmesh.new(); rings = []; caps = bmesh.new()
    for L, R, fr, th, fd in stations:
        s = [(fr[0], th), (fr[1], th - fd), (fr[2], th - fd), (fr[3], th)]; ring = [(0, 0)] + [(f, -y) for f, y in s] + [(1, 0)] + [(f, y) for f, y in s[::-1]]
        rings.append([V((L[0] + f * (R[0] - L[0]), y, L[1] + f * (R[1] - L[1]))) for f, y in ring])
    for ring, jag in ((rings[0], jag0), (rings[-1], jag1)):
        if not jag: continue
        for p, j in zip(ring, list(jag) + list(jag[4:0:-1])): p.z += j
        c = caps.verts.new(sum(ring, V()) / 10); e = [caps.verts.new(p) for p in ring]
        for i in range(10): caps.faces.new((c, e[i], e[(i + 1) % 10]) if ring is rings[-1] else (c, e[(i + 1) % 10], e[i]))
    vs = [[bm.verts.new(p) for p in r] for r in rings]
    for a, b in zip(vs, vs[1:]):
        for i in range(10): bm.faces.new((a[i], a[(i + 1) % 10], b[(i + 1) % 10], b[i]))
    if not jag0: bm.faces.new(vs[0][::-1])
    if not jag1: bm.faces.new(vs[-1])
    bm.normal_update(); caps.normal_update(); return k._obj(bm, 'blade'), k._obj(caps, 'fracture')


def grid(z0, z1, n, notches=()):
    """Station heights: an even grid plus the three heights that draw each notch (height, half length, depth)."""
    keep = sorted({round(z, 4) for c, h, _ in notches for z in (c - h, c, c + h)}); return sorted(keep + [z for z in np.linspace(z0, z1, n) if all(abs(z - q) > .008 for q in keep)])


def bite(z, notches): return sum(d * max(0, 1 - abs(z - c) / h) for c, h, d in notches)


def runes(k, add, glow, seed, zs, size, floor, x=lambda z: 0, tilt=lambda z: 0):
    """Runes on the floor of the fuller, on both flats."""
    for i, z in enumerate(zs):
        for s in (1, -1): add(k.place(k.place(k.rune(seed + i, size, size * .17, .0030), (0, -s * floor(z), 0), (0, 0, 90 - 90 * s)), (x(z), 0, z), (0, tilt(z), 0)), glow)


# ---------------------------------------------------------------- the three swords
def longsword(k, m, add):
    nl, nr = ((.21, .020, .013), (.47, .030, .020)), ((.33, .026, .018), (.57, .016, .010), (.635, .014, .008)); w = lambda z: .051 - .015 * (z / .7)
    st = [((-w(z) + bite(z, nl), z), (w(z) - bite(z, nr), z), FRAC, .0110 - .003 * z, .0050 * (1 - k.ease(z, .47, .56))) for z in grid(.02, .68, 12, nl + nr)]
    st += [((-.026, .725), (.026, .725), FRAC, .0070, 0), ((-.001, .785), (.001, .785), FRAC, .001, 0)]
    add(loft(k, st)[0], m['steel']); runes(k, add, m['script'], 10, [.10 + i * .070 for i in range(6)], .046, lambda z: .0062 - .003 * z)
    g = [(0, -.016), (.06, -.013), (.105, .004), (.128, .000), (.142, .022), (.126, .040), (.100, .030), (.055, .016), (0, .020)]                       # drooping quillons with fishtail ends
    add(k.prism(g + [(-x, z) for x, z in g[-2:0:-1]], .034, .005, 2), m['iron'])
    add(k.place(k.lathe([(.017, -.012), (.0185, -.03), (.0155, -.045), (.0185, -.06), (.0155, -.075), (.0185, -.09), (.0155, -.105), (.0175, -.12), (.014, -.135)], 10), scale=(1, .8, 1)), m['leather'])
    add(k.cyl(.033, .030, (0, .015, -.160), (90, 0, 0), 14, b=.006), m['iron']); add(k.ball(.015, (0, 0, -.160), 1, (1, 1.25, 1)), m['heart'])


def falchion(k, m, add):
    nr = ((.24, .018, .012), (.40, .028, .020)); bend = lambda z: -.17 * max(0, z - .05) ** 1.7                                                         # the whole blade sweeps back toward its spine
    spine = lambda z: bend(z) - .026 + .055 * k.ease(z, .47, .66) ** 2; edge = lambda z: bend(z) + .026 + .050 * k.ease(z, .08, .48)
    fr = (.06, .13, .46, .56); st = [((spine(z), z), (edge(z) - bite(z, nr), z), fr, .0115 - .004 * z, .0050 * (1 - k.ease(z, .42, .50))) for z in grid(.02, .52, 11, nr)]
    st += [((spine(.57), .572), (edge(.56) - .010, .556), fr, .0072, 0), ((spine(.61), .614), (edge(.56) - .032, .600), fr, .005, 0), ((spine(.66) - .002, .672), (spine(.66), .670), fr, .001, 0)]
    mid = lambda z: spine(z) + .295 * (edge(z) - spine(z)); add(loft(k, st)[0], m['steel_b']); runes(k, add, m['script'], 40, [.09 + i * .066 for i in range(5)], .040, lambda z: .0067 - .004 * z, mid, lambda z: -math.degrees(math.atan(.17 * 1.7 * max(0, z - .05) ** .7)))
    add(k.tube([(-.095, 0, .045), (-.085, 0, .020), (-.045, 0, .002), (0, 0, 0), (.040, 0, .002), (.074, 0, -.022), (.078, 0, -.070), (.055, 0, -.118), (.018, 0, -.140)], [.007, .010, .011, .013, .012, .010, .008, .008, .007], 8), m['brass'])
    add(k.ball(.0145, (-.096, 0, .049), 1), m['brass']); add(k.box((.066, .034, .026), (0, 0, .008), b=.006), m['brass'])
    add(k.place(k.lathe([(.0165, -.004), (.018, -.02), (.015, -.034), (.0185, -.048), (.015, -.062), (.0185, -.076), (.015, -.09), (.018, -.104), (.016, -.122)], 10), scale=(1, .85, 1)), m['leather'])
    add(k.prism([(-.022, -.118), (-.030, -.150), (-.052, -.166), (-.030, -.176), (.004, -.172), (.022, -.150), (.022, -.118)], .036, .007, 2), m['brass'])   # hooked bird's-beak pommel


def greatsword(k, m, add):
    """Snapped two thirds of the way up; the ghost still carries the point, a hand's breadth beyond the glowing fracture."""
    nl, nr = ((.36, .030, .022), (.50, .018, .012)), ((.27, .020, .014), (.45, .034, .024)); w = lambda z: .060 - .012 * (z / .9); blunt = (.12, .34, .66, .88); lug = lambda z: w(z) if z > .165 else .036
    jag = (.012, .046, -.004, .034, -.022, .030); st = [((-lug(z) + bite(z, nl), z), (lug(z) - bite(z, nr), z), blunt if z < .165 else FRAC, .0135 - .004 * z, .0060) for z in grid(.03, .16, 3) + grid(.17, .56, 9, nl + nr)]
    low, torn = loft(k, st, None, jag); add(low, m['steel']); add(torn, m['heart'])
    tip = [((-w(z), z), (w(z) - bite(z, ((.74, .02, .014),)), z), FRAC, .0105, .0050 * (1 - k.ease(z, .72, .80))) for z in (.625, .68, .72, .74, .76, .80)] + [((-.030, .865), (.032, .865), FRAC, .0085, 0), ((-.001, .945), (.001, .945), FRAC, .001, 0)]
    o, torn = loft(k, tip, jag)
    for q in (o, torn): k.place(q, (.012, 0, 0), (0, 3.5, 0))                                                                                           # the point has drifted out of true
    add(o, m['steel']); add(torn, m['heart']); add(k.prism([(-.012, .588), (.004, .574), (.012, .592), (.002, .612)], .012, .003, 1, (-.040, 0, .020)), m['steel'])
    runes(k, add, m['script'], 70, [.215 + i * .078 for i in range(4)], .058, lambda z: .0077 - .004 * z); runes(k, add, m['script'], 90, (.70,), .050, lambda z: .0058, lambda z: .015)
    for s in (-1, 1): add(k.prism([(s * x, z) for x, z in ((.028, .128), (.070, .150), (.092, .186), (.060, .176), (.028, .172))][::s], .020, .004, 1), m['iron'])                       # parrying lugs
    g = [(-.165, .030), (-.172, .008), (-.150, -.010), (-.060, -.020), (.060, -.020), (.108, -.013), (.098, -.002), (.114, .006), (.102, .020), (.055, .022), (0, .040), (-.055, .022), (-.130, .016)]
    add(k.prism(g, .040, .006, 2), m['iron'])                                                                                                              # one quillon is broken off short
    add(k.place(k.lathe([(.019, -.015), (.021, -.04), (.0175, -.06), (.021, -.08), (.0175, -.10), (.021, -.12), (.0225, -.135), (.021, -.15), (.0175, -.17), (.021, -.19), (.016, -.215)], 10), scale=(1, .8, 1)), m['leather'])
    add(k.torus(.021, .006, 10, 6, (0, 0, -.135)), m['iron']); add(k.bevel(k.lathe([(0, -.290), (.018, -.280), (.036, -.248), (.024, -.215), (0, -.212)], 6), .004, 1), m['iron'])


# ---------------------------------------------------------------- the core
def core(k, m, add, rnd):
    """Dodecahedral shell: each pentagon is its own carved slab. The face toward -Y is shattered so the heart glares out like an eye."""
    import bmesh
    bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1); T = Matrix.Rotation(math.radians(82), 3, 'X'); R = .248; faces = {}
    for v in bm.verts:
        n = (T @ v.co).normalized(); a = n.orthogonal().normalized(); b = n.cross(a); c = sorted((((T @ f.calc_center_median()).normalized() * R) for f in v.link_faces), key=lambda p: math.atan2(p.dot(b), p.dot(a))); faces[v.index] = (n, c)
    edges = [(e.verts[0].index, e.verts[1].index) for e in bm.edges]; bm.free()
    front = min(faces, key=lambda i: faces[i][0].y); seat = {'shell_a': V((.1, .45, .9)), 'shell_b': V((-1, -.1, -.1)), 'shell_c': V((1, -.1, .1)), 'shell_d': V((0, .3, -1))}
    side = {i: max(seat, key=lambda s: seat[s].normalized().dot(faces[i][0])) for i in faces if i != front}

    def slab(n, poly, bone, thick=.80, panel=True):
        """One stone: sides taper toward the heart, the outer face is a sunk panel with a raised rim."""
        c = sum(poly, V()) / len(poly); q = bmesh.new(); inset = lambda s, d: [c + (p - c) * s - n * d for p in poly]
        rows = [[p * thick for p in poly], poly] + ([inset(.80, 0), inset(.74, .009)] if panel else []); vs = [[q.verts.new(p + HEART) for p in r] for r in rows]; N = len(poly)
        for a, b in zip(vs, vs[1:]):
            for i in range(N): q.faces.new((a[i], a[(i + 1) % N], b[(i + 1) % N], b[i]))
        q.faces.new(vs[0][::-1]); q.faces.new(vs[-1]); q.normal_update(); k.fix_normals(q); o = k.bevel(k._obj(q, 'slab'), .0045, 1); add(k.displace(o, .004, 16, 3), m['stone'], bone, 24)
    for i, bone in side.items():
        n, poly = faces[i]; c = sum(poly, V()) / 5; poly = [c + (p - c) * .945 for p in poly]; j = rnd.randrange(5)
        if rnd.random() < .7: poly[j:j + 1] = [poly[j].lerp(poly[j - 1], .30), poly[j].lerp(poly[(j + 1) % 5], .42)]                                       # knocked-off corner lets the light out
        out = n * rnd.uniform(0, .010); slab(n, [p + out for p in poly], bone)
        r = k.place(k.rune(200 + i, .092, .013, .010), (0, 0, 0)); x = UP.cross(n).normalized() if abs(n.z) < .95 else V((1, 0, 0)); r.data.transform(Matrix.Translation(HEART + c + out - n * .006) @ Matrix((x, -n, n.cross(x))).transposed().to_4x4()); add(r, m['rune'], bone)
    for a, b in edges:                                                                                                                                     # iron staples hold each broken quarter together
        if front in (a, b) or side[a] != side[b]: continue
        na, nb = faces[a][0], faces[b][0]; mid = (na + nb).normalized() * R * .934; leg = lambda n, s, up: (n * R * .795).lerp(mid, s) + n * up; P = [leg(na, .62, -.02), leg(na, .62, .016), mid * 1.06, leg(nb, .62, .016), leg(nb, .62, -.02)]
        add(k.tube([p + HEART for p in P], .0085, 6), m['iron'], side[a])
    add(k.displace(k.ball(.142, HEART, 2), .045, 8, 5, 2), m['heart'], 'heart', 10)
    n, poly = faces[front]; c = sum(poly, V()) / 5; chips = {}
    for j, (idx, push) in enumerate((((0, 1), .085), ((2, 3), .115), ((4, 0), .065))):                                                                       # splinters of the missing face hang in front of the hole
        tri = [c + (poly[idx[0]] - c) * .92, c + (poly[idx[1]] - c) * .92, c + (poly[idx[0]] - c) * .22]; g = sum(tri, V()) / 3; spin = Matrix.Rotation(rnd.uniform(-.5, .5), 3, rnd.choice('XZ')); off = n * push + (g - c) * 1.0
        b = f'chip_{"abc"[j]}'; chips[b] = g + off + HEART; slab(n, [spin @ (p - g) * .80 + g + off for p in tri], b, .92, False)
    return chips


def build(k):
    rnd = random.Random(8); cyan = '#8ff4ff'; P = []; verts = {}
    m = {'steel': k.metal('steel', '#5d6673', '#cfd9dd', '#15181d', .85, 1.0, 18, .006, '#5b3522'), 'steel_b': k.metal('steel_b', '#5e646b', '#d3d6d2', '#16161a', .85, 1.0, 15, .006, '#4a2a1c'), 'iron': k.metal('iron', '#33363d', '#8f959b', '#0d0c0e', .6, .9, 16, .006),
         'brass': k.metal('brass', '#5f4a2c', '#b89c68', '#20160c', .75, 1.0, 14, .006), 'leather': k.cloth('leather', '#3b2a26', '#140d0d', .2), 'stone': k.stone('stone', '#4a4f5c', '#23262f', '#7e8794', 9, .35, cracks=False),
         'rune': k.glow('rune', cyan, .60, '#4fdcf4', 20), 'script': k.glow('script', cyan, .34, '#35c8e6', 20), 'heart': k.glow('heart', cyan)}
    h = m['heart']; h.ch['emit'] = h.ramp(h.voronoi(11, h.coords(), 'DISTANCE_TO_EDGE'), [(0, k.hexc('#a8f4ff')), (.04, k.hexc('#3fc6e6')), (.24, k.hexc('#0a4668'))])                            # white-hot seams between deep blue facets
    for x, size, thin, gate, tone in ((m['stone'], 8.5, .030, .46, '#46c8e6'), (m['steel'], 11, .012, .55, '#2f9fbe'), (m['steel_b'], 11, .012, .55, '#2f9fbe')):   # heart-light in the cracks: bright in the shell, hairline in the haunted steel
        lit = x.math('MULTIPLY', x.ramp(x.voronoi(size, x.coords(), 'DISTANCE_TO_EDGE'), [(0, 1), (thin, 0)]), x.ramp(x.noise(5, 3), [(gate, 0), (gate + .10, 1)])); x.ch['emit'] = x.mix(lit, (0, 0, 0), k.hexc(tone))

    def adder(mesh, bone=None, M=None):
        def add(o, mat, b=None, crease=30):
            if M: o.data.transform(M)
            b = b or bone; P.append(k.part(o, mat, b, mesh, crease)); verts.setdefault(b, []).extend(tuple(v.co) for v in o.data.vertices); return o
        return add
    chips = core(k, m, adder('Mesh_Core'), rnd)
    # orbiting debris: three stones around the waist, then a shrinking funnel below, like the foot of a whirlwind
    deb = [(.42, 20, 1.16, .050), (.40, 145, 1.02, .042), (.43, 262, 1.24, .036), (.23, 60, .80, .040), (.17, 200, .66, .031), (.09, 330, .54, .023), (.03, 100, .44, .016)]; shards = {}
    for i, (r, a, z, s) in enumerate(deb):
        c = V((r * math.cos(math.radians(a)), r * math.sin(math.radians(a)), z)); shards[f'shard_{"abcdefg"[i]}'] = c; o = k.displace(k.ball(s, (0, 0, 0), 1, (rnd.uniform(.6, .8), rnd.uniform(.7, .9), 1.35)), s * .7, 14, i)
        adder('Mesh_Core', f'shard_{"abcdefg"[i]}')(k.place(o, c, (rnd.uniform(-40, 40), rnd.uniform(-40, 40), 0)), m['stone'], crease=15)
    # swords at rest: (azimuth, height, pitch, roll), tangential to the orbit so they chase each other round
    rest = {}
    for tag, make, az, z, pitch, roll in (('a', longsword, -160, 1.30, -14, 38), ('b', falchion, -40, 1.00, 24, 58), ('c', greatsword, 80, .92, 52, 20)):
        a, e, q = (math.radians(x) for x in (az, pitch, roll)); r, t = V((math.cos(a), math.sin(a), 0)), V((-math.sin(a), math.cos(a), 0)); d = t * math.cos(e) + UP * math.sin(e); F = frame(d, r * math.cos(q) + r.cross(d) * math.sin(q)); h = r * .70 + UP * z
        rest[tag] = (h, F); make(k, m, adder('Mesh_Sword_' + tag.upper(), 'sword_socket_' + tag, Matrix.Translation(h) @ F.to_4x4()))

    shells = {b: V(np.mean(verts[b], 0)) for b in ('shell_a', 'shell_b', 'shell_c', 'shell_d')}; up = lambda h, l=.08: (h, h + UP * l)
    # 'swarm' sits a hair off the root's axis: Blender's FBX importer glues in-line bones together and would drop its travel in previews
    B = [('root', (0, 0, 0), (0, 0, .3), None), ('swarm', (0, .02, .6), (0, .02, .9), 'root'), ('core', *up(HEART, .2), 'swarm'), ('heart', *up(HEART, .12), 'core')] + [(b, *up(h), 'core') for b, h in {**shells, **chips}.items()]
    B += [('shards', *up(HEART, .15), 'swarm')] + [(b, *up(h), 'shards') for b, h in shards.items()] + [('orbit', *up(HEART, .25), 'swarm')] + [('sword_socket_' + s, h, h + F.col[1] * .15, 'orbit') for s, (h, F) in rest.items()]
    arm = k.rig(B); k.select([arm]); k.bpy.ops.object.mode_set(mode='EDIT')
    for s, (h, F) in rest.items(): arm.data.edit_bones['sword_socket_' + s].align_roll(F.col[2])                                                          # bone Z along the blade, bone X along the edge
    k.bpy.ops.object.mode_set(mode='OBJECT'); head = {b[0]: V(b[1]) for b in B}

    def put(p, bone, q=Quaternion(), loc=(0, 0, 0), sc=1.0): p.set(bone, [math.degrees(x) for x in q.to_euler()], loc, sc)
    turn = lambda axis, deg: Quaternion(axis, math.radians(deg)); quat = lambda F: F.to_quaternion()

    def idle(p, t, f):
        w = k.wave; p.set('swarm', (2 * w(t, 1, .1), 2 * w(t, 1, .35), 0), (0, 0, .045 * w(t))); p.set('orbit', (4 * w(t), 4 * w(t, 1, .25), 360 * t)); p.set('core', (7 * w(t, 1, .2), 5 * w(t, 2), 26 * w(t, 1, .6))); p.set('heart', scale=1 + .06 * w(t, 3)); p.set('shards', (0, 0, -360 * t))
        for i, (s, (h, F)) in enumerate(rest.items()): r = V((h.x, h.y, 0)).normalized(); put(p, 'sword_socket_' + s, turn(F.col[2], 22 * w(t, 1, i * .37)) @ turn(r, 9 * w(t, 2, i * .29)), r * .05 * w(t, 2, i / 3) + UP * .08 * w(t, 1, i / 3))
        for i, b in enumerate(shells): put(p, b, loc=(shells[b] - HEART) * (.05 + .05 * w(t, 2, i * .25)))
        for i, b in enumerate(chips): p.set(b, (12 * w(t, 1, i * .3), 14 * w(t, 1, i * .4), 0), (0, .012 * w(t, 2, i * .3), .012 * w(t, 1, i * .2)))
        for i, b in enumerate(shards): p.set(b, (0, 0, 360 * t * (1 + i % 2)), (0, 0, .03 * w(t, 2, i * .21)))

    # slash: pivot, sweep direction, arm, start / end angle, time window, window and bulge of the way home. The blade swings round the pivot, edge first.
    cuts = {'a': (V((-.05, -.30, 1.15)), V((.86, 0, -.50)), .46, -108, 96, .24, .43, .46, .70, V((0, -.30, .30))), 'b': (V((.05, -.30, 1.12)), V((-.86, 0, -.50)), .46, -108, 96, .39, .58, .70, .97, V((0, -.40, -.20))),
            'c': (V((0, -.16, 1.50)), V((.10, 0, -1)), .50, -122, 44, .56, .73, .77, 1, V((.15, 0, .40)))}

    def swing(s, deg):
        o, v, arm_len, *_ = cuts[s]; a = math.radians(deg); u = V((0, -1, 0)); v = v.normalized(); d = u * math.cos(a) + v * math.sin(a); return o + d * arm_len, quat(frame(d, d.cross(v * math.cos(a) - u * math.sin(a))))

    def slash(p, t, f):
        e = k.ease; lunge = e(t, .22, .40) * (1 - e(t, .72, 1)); wind = e(t, 0, .20) * (1 - e(t, .22, .34)); p.set('swarm', (-10 * wind + 14 * lunge, 0, 0), (0, .12 * wind - .26 * lunge, .05 * wind - .03 * lunge)); p.set('shards', (0, 0, -360 * e(t)), scale=1 - .15 * lunge)
        p.set('core', (0, 0, 10 * k.wave(t, 2) * lunge)); p.set('heart', scale=1 - .10 * wind + .16 * lunge)
        for b in shells: put(p, b, loc=(shells[b] - HEART) * (.05 - .05 * wind + .22 * lunge))
        for b in chips: put(p, b, loc=(chips[b] - HEART) * (-.20 * wind + .30 * lunge))
        for s, (h, F) in rest.items():
            *_, a0, a1, t0, t1, h0, h1, bulge = cuts[s]; q0 = quat(F); x = min(1, max(0, (t - t0) / (t1 - t0))); a = a0 - 14 * e(t, t0 - .10, t0) * (1 - min(1, x * 4)) + (a1 - a0) * x ** 1.5 * (2.5 - 1.5 * x); pos, q = swing(s, a)      # fast through the front, soft stop
            go, back = e(t, 0, t0 - .05), e(t, h0, h1); mix = go * (1 - back); put(p, 'sword_socket_' + s, q0.slerp(q, mix) @ q0.inverted(), h.lerp(pos, mix) + bulge * math.sin(math.pi * back) - h)

    def hit(p, t, f):
        e = k.ease; j = e(t, 0, .18) * (1 - e(t, .28, 1)); snap = e(t, 0, .12) * (1 - e(t, .16, .55)); p.set('swarm', (-16 * snap, 5 * snap, 0), (0, .20 * j, .04 * snap)); p.set('core', (-22 * snap, 0, 18 * j * k.wave(t, 2))); p.set('heart', scale=1 - .22 * snap); p.set('orbit', (0, 0, -14 * j)); p.set('shards', (0, 0, 40 * j), scale=1 + .35 * j)
        for i, (s, (h, F)) in enumerate(rest.items()): r = V((h.x, h.y, 0)).normalized(); put(p, 'sword_socket_' + s, turn(r.cross(UP) + UP * (i - 1), (34, -40, 28)[i] * j) @ turn(F.col[2], 50 * j), r * .24 * j + UP * (.10, -.12, .08)[i] * j)
        for b, h in {**shells, **chips}.items(): put(p, b, turn((h - HEART).cross(UP).normalized(), 14 * snap), (h - HEART) * (.05 * j + .45 * snap))

    # death: a tiny fall simulation. Each loose piece turns toward a settled pose, and its lowest vertex may never pass the floor.
    N = 45; path = {}; cloud = {b: np.array(v, np.float64) - np.array(head[b]) for b, v in verts.items()}; low = lambda b, q: float((cloud[b] @ np.array(q.to_matrix()).T)[:, 2].min())

    def settle(b, q):
        """Nudge a piece until its centre of mass is as low as it gets: that is how it lies on a floor."""
        mid = V(cloud[b].mean(0)); cost = lambda q: (q @ mid).z - low(b, q); best = cost(q)
        for i in range(500):
            n = Quaternion(V((rnd.gauss(0, 1), rnd.gauss(0, 1), rnd.gauss(0, 1))).normalized(), rnd.uniform(0, .30) * (1 - i / 520)) @ q; c = cost(n)
            if c < best: q, best = n, c
        return q

    def drop(b, q1, xy, f0, kick=.5, spin=14, land=16):
        z, vz, h, out = head[b].z, kick, head[b], []; q1 = settle(b, q1); axis = V((rnd.gauss(0, 1), rnd.gauss(0, 1), .2)).normalized()
        for f in range(N + 1):
            g = f - f0; u = k.ease(g / land); q = Quaternion().slerp(q1, u); ring = spin * u * math.exp(-max(0, g - land * .8) / 4.5) * math.sin(max(0, g - land * .8) * 1.1) * (1 - k.ease(f, N - 10, N - 5)); q = turn(axis, ring) @ q; floor = .003 - low(b, q)
            if g > 0: z += vz / 30; vz -= 12 / 30
            if z < floor: z = floor; vz = -.20 * vz if vz < -.9 else 0.0
            s = 1 - (1 - min(1, max(0, g / 26))) ** 2; out.append((q, V((xy[0] * s, xy[1] * s, z - h.z))))
        path[b] = out
    for s, head_to, flip, xy, f0 in (('a', (.80, -.60, 0), 1, (-.06, -.24), 5), ('b', (.25, .97, 0), 1, (.10, -.10), 8), ('c', (-.97, .25, 0), -1, (.42, .10), 3)):
        h, F = rest[s]; drop('sword_socket_' + s, quat(frame(V(head_to), UP * flip)) @ quat(F).inverted(), xy, f0, .9)
    for i, (b, h) in enumerate(shells.items()): r = h - HEART; r.z = 0; r = r.normalized() if r.length > .06 else V((.3, -1, 0)).normalized(); drop(b, (h - HEART).rotation_difference(UP), r * (.18, .20, .20, .26)[i], 9 + i, .8, 10, 13)
    for i, (b, h) in enumerate({**chips, **shards}.items()): r = V((h.x, h.y, 0)).normalized(); drop(b, turn(V((1, i % 3 - 1, .3)).normalized(), 70 + 25 * i), r * (.10 + .05 * (i % 4)), 5 + i % 5, .6, 20, 12)

    def death(p, t, f):
        e = k.ease; fl = .5 + .5 * math.sin(f * 2.3); z = max(.12 - HEART.z, -.5 * 12 * (max(0, f - 8) / 30) ** 2); p.set('heart', (0, 0, 60 * t), (0, -.02 * e(t, .2, .6), z), max(.001, (1 + .35 * e(t, 0, .16)) * (1 - .45 * e(t, .18, .42)) * (1 - e(t, .60, .86)) * (1 - .12 * fl)))
        for b, o in path.items(): put(p, b, *o[f])

    k.finish('chr_en_blade_swarm', P, arm, [k.clip(arm, 'idle_orbit', 90, idle, True), k.clip(arm, 'slash_flurry', 40, slash), k.clip(arm, 'hit', 18, hit), k.clip(arm, 'death', N, death)], 1024, ['enemy', 'floating', 'construct'],
             {g: {'emissionIntensity': 2.2} for g in ('Mesh_Core', 'Mesh_Sword_A', 'Mesh_Sword_B', 'Mesh_Sword_C')},
             {'archetype': 'poltergeist_blade_swarm', 'sockets': {**{'sword_' + s: 'sword_socket_' + s for s in rest}, 'fx': 'heart'}, 'socketAxes': {'blade': '+Z', 'edge': '+X', 'flat': '+Y'}}, bevel_r=.002, ao_dist=.12, cav_dist=.012)

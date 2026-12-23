"""Treasure Mimic: shut, it is the ordinary dungeon chest; open, the lid is an upper jaw full of fangs, eyes and tongue."""
import math, random
from mathutils import Vector

SEAM, HINGE = .392, Vector((0, .246, .392))
FRONT = [(-.262, 0), (-.246, .132), (-.231, .262), (-.246, SEAM - .003)]                                 # (y, z) front wall, waisted like the prop
ARCH = [(-.246, SEAM + .003), (-.253, .500), (-.208, .588), (-.118, .648), (0, .668)]; ARCH += [(-y, z) for y, z in ARCH[-2::-1]]  # barrel lid, front to back
TONGUE = [Vector(v) for v in ((0, .10, .11), (0, .12, .29), (0, .0, .41), (0, -.125, .345))]              # rest curl, folded up inside the shut chest
FEET = {'foot_fl': (.21, -.085), 'foot_fr': (-.21, -.085), 'foot_bl': (.21, .13), 'foot_br': (-.21, .13)}


def offset(P, d):
    """Mitred parallel of a (y, z) polyline; positive d moves outward."""
    N = [Vector((-(b[1] - a[1]), b[0] - a[0])).normalized() for a, b in zip(P, P[1:])]; out = []
    for i, p in enumerate(P): a, b = N[max(0, i - 1)], N[min(len(N) - 1, i)]; m = (a + b).normalized(); q = Vector(p) + m * (d / m.dot(a)); out.append((q.x, max(0.0, q.y)))
    return out


def painted_wood(k, name, seed, base, axis=0):
    """Hand-painted planks like the pack's chest: warm tone, thin dark contour lines that follow the grain."""
    x = k.Mat(name); s = [7.5] * 3; s[axis] = .34; v = x.coords(s); v.node.inputs['Location'].default_value = (seed * 3.17, seed * 1.71, seed * 2.33); B = k.hexc(base)
    c = x.mix(x.ramp(x.noise(1.7, 5, .6, v, .6), [(.30, 0), (.70, 1)]), tuple(q * .66 for q in B), tuple(q * 1.25 for q in B)); dark = k.hexc('#24130b')
    line = x.ramp(x.noise(2.1, 2, .4, v, 1.1), [(.462, 0), (.488, 1), (.500, 1), (.530, 0)]); fine = x.ramp(x.noise(5.5, 2, .5, v, .5), [(.33, 1), (.42, 0)])
    c = x.mix(x.math('MULTIPLY', line, .88), c, dark); c = x.mix(x.math('MULTIPLY', fine, .45), c, dark); c = x.mix(x.math('MULTIPLY', x.edge(.010), .45), c, tuple(q * 2.0 for q in B))
    x.ch['albedo'] = x.mix(x.ramp(x.ao(.05), [(.25, .85), (.75, 0)]), c, tuple(q * .4 for q in dark)); x.ch['smooth'] = .34; x.ch['normal'] = x.bump(x.math('SUBTRACT', 1.0, x.math('MAXIMUM', line, fine)), .45, .005); return x


def throat(k):
    """Gullet lining whose sickly light comes from below: emission fades with height."""
    x = k.flesh('throat', '#6e1f3c', '#2a0817', .9, 14); z = x.node('ShaderNodeSeparateXYZ'); x.nt.links.new(x.coords(), z.inputs[0]); n = x.noise(17, 5, .6)
    hot = x.mix(x.ramp(n, [(.35, 0), (.62, 1)]), k.hexc('#b41cb4'), k.hexc('#ff3a5a')); x.ch['emit'] = x.mix(1.0, hot, x.ramp(z.outputs[2], [(.115, 1), (.175, .55), (.25, .10), (.31, 0)]), 'MULTIPLY'); return x


def build(k):
    R = random.Random(7); P = []; add = lambda o, m, b='body', c=50: (P.append(k.part(o, m, b, crease=c)), o)[1]
    W = [painted_wood(k, f'wood{i}', i + 1, h) for i, h in enumerate(('#744b30', '#65412a', '#7d5437'))]; endw, endl = painted_wood(k, 'end', 5, '#65412a', 1), painted_wood(k, 'endl', 6, '#65412a', 2); trim = painted_wood(k, 'trim', 9, '#7d5232', 2)
    iron = k.metal('iron', '#505258', '#aeb2b8', '#17130f', .64, .95, 12, .009); void = k.metal('void', '#060505', '#060505', '#030303', .1, 0.0)
    gum = k.flesh('gum', '#8a2b48', '#3a0d1e', .95, 18); dark = k.flesh('dark', '#7a2a48', '#3a1024', .85, 14); tong = k.flesh('tongue', '#a02c5e', '#4c0f38', 1.0, 22)
    ivory = k.bone('ivory', '#e2d3a8', '#6b4a2c', 9, .6); eye = k.glow('eye', '#c98a12', .34, '#e8d23a', 26); deep = throat(k)

    # ---- shell: every wooden or iron piece is a (y, z) outline swept along X, then warped so the ends flare like the hand-carved prop
    def sweep(outline, xs, b=.005):
        bm = k.bmesh.new(); rings = [[bm.verts.new((x, y, z)) for y, z in outline] for x in xs]; n = len(outline)
        for p, q in zip(rings, rings[1:]):
            for i in range(n): bm.faces.new((p[i], p[(i + 1) % n], q[(i + 1) % n], q[i]))
        bm.faces.new(rings[0]); bm.faces.new(rings[-1]); k.bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); o = k._obj(bm)
        if b: k.bevel(o, b, 1)
        return warp(o)

    def warp(o):
        for v in o.data.vertices: x, y, z = v.co; v.co = (x * (1 - .035 * math.sin(math.pi * min(1, z / SEAM))), y, z + .022 * (x / .36) ** 2 * z / .67)
        return o
    ribbon = lambda Q, a, b: offset(Q, a) + offset(Q, b)[::-1]; BACK = [(-y, z) for y, z in FRONT[::-1]]; X = [-.34, -.2, -.07, .07, .2, .34]
    for Q, b in ((FRONT, 'body'), (BACK, 'body'), (ARCH, 'lid')):
        O, I = offset(Q, 0), offset(Q, -.028)
        for i in range(len(Q) - 1):
            j = R.uniform(-.003, .003); s = [(O[i][0] * (1 + j), O[i][1]), (O[i + 1][0] * (1 + j), O[i + 1][1]), I[i + 1], I[i]]; add(sweep(s, X, .006), W[(i * 2 + (b == 'lid')) % 3], b)
        for sx in (-1, 1):
            add(sweep(ribbon(Q, .017, -.004), [sx * .277, sx * .346], .007), iron, b)                                   # corner straps
            F, G = offset(Q, .003), offset(Q, -.046)
            for i in range(len(Q) - 1): e = sx * (.370 + R.uniform(-.003, .004)); add(sweep([F[i], F[i + 1], G[i + 1], G[i]], [sx * .337, e], .005), trim, b)   # blocky end frame
    for sx in (-1, 1):
        I = offset(FRONT, -.02)
        for i in range(3): (y0, z0), (y1, z1) = I[i], I[i + 1]; add(sweep([(y0, z0), (-y0, z0), (-y1, z1), (y1, z1)], [sx * .322, sx * (.348 + .003 * (i % 2))]), endw)
        A = offset(ARCH, -.02); add(sweep([A[0], A[1], A[-2], A[-1]], [sx * .322, sx * .350]), endl, 'lid'); add(sweep(A[1:-1], [sx * .322, sx * .346]), endl, 'lid')   # lid grain is authored for the open bake pose
        add(sweep([(-.232, .002), (.232, .002), (.228, .062), (-.228, .062)], [sx * .34, sx * .376], .006), trim)
        add(k.box((.036, .046, .062), (sx * .358, 0, .290), (0, 0, 0), .008, 1), iron); add(k.cyl(.019, .052, (sx * .372, -.026, .262), (-90, 0, 0), 8, b=.004, seg=1), iron); add(k.torus(.054, .0135, 8, 6, (sx * .379, 0, .208), (0, 90 + sx * 7, 0)), iron, c=50)
    # lock plate rides on the lid; the keyhole is cut in so its floor stays black
    s = 1.12; plate = add(k.prism([(x * s, z * s) for x, z in ((-.064, .056), (-.050, .078), (.050, .078), (.064, .056), (.054, .004), (.061, -.046), (.034, -.078), (0, -.088), (-.034, -.078), (-.061, -.046), (-.054, .004))], .030, .007, 1, (0, -.266, .428)), iron, 'lid')
    key = [(.018 * math.cos(t), .018 * math.sin(t) + .018) for t in (math.radians(a) for a in range(-50, 231, 28))] + [(-.017, -.042), (.017, -.042)]
    k.boolean(plate, k.part(k.prism(key, .040, 0, loc=(0, -.281, .432)), void, 'lid')); plate.vertex_groups.clear(); plate.vertex_groups.new(name='lid').add(range(len(plate.data.vertices)), 1.0, 'REPLACE')   # cut vertices arrive unweighted

    # ---- mouth: gums on both rims, a ridged funnel down to the glowing gullet, a ribbed palate with eyes
    def ring(a, b, n, p=5.0): return [(a * math.copysign(abs(math.cos(t)) ** (2 / p), math.cos(t)), b * math.copysign(abs(math.sin(t)) ** (2 / p), math.sin(t))) for t in ((i + .5) * 2 * math.pi / n for i in range(n))]

    def sheet(rows, inward, m, b, closed=False):
        """One-sided membrane from rows of points, wound so it faces the point `inward`."""
        bm = k.bmesh.new(); V = [[bm.verts.new(p) for p in r] for r in rows]; n = len(rows[0])
        for p, q in zip(V, V[1:]):
            for i in range(n if closed else n - 1): bm.faces.new((p[i], p[(i + 1) % n], q[(i + 1) % n], q[i]))
        if closed: bm.faces.new(V[-1])
        bm.normal_update(); s = sum((Vector(inward) - f.calc_center_median()).dot(f.normal) for f in bm.faces)
        if s < 0: k.bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        return add(k._obj(bm), m, b, 80)
    for z, b, bone in ((.366, .192, 'body'), (.424, .200, 'lid')): add(k.displace(k.tube([(x, y, z + .004 * math.sin(i * 2.1)) for i, (x, y) in enumerate(ring(.309, b, 34))], [.026 + .005 * math.sin(i * 2.6) for i in range(34)], 6, True), .006, 14, 3), gum, bone, 80)
    rows = []
    for j in range(11): t = j / 10; e = t ** .8; f = .011 * math.sin(t * math.pi * 7) * (1 - t); rows.append([(x, y + .05 * e, .362 - .25 * t ** 1.25) for x, y in ring(.306 + (.10 - .306) * e + f, .186 + (.075 - .186) * e + f, 26, 5 - 3 * t)])
    sheet(rows, (0, .02, .5), deep, 'body', True)
    A = offset(ARCH, -.030); L = [Vector(A[i]).lerp(Vector(A[i + 1]), f) for i in range(len(A) - 1) for f in (0, .5)] + [Vector(A[-1])]; c = Vector((0, .44))
    rows = [[(x, *(q + (c - q).normalized() * (.020 * (i % 2) + .034 * abs(x / .32) ** 3 + .014 * math.exp(-(x / .05) ** 2)))) for x in (-.32, -.24, -.16, -.08, 0, .08, .16, .24, .32)] for i, q in enumerate(L)]
    sheet(rows, (0, 0, .42), dark, 'lid')
    for sx in (-1, 1): sheet([[(sx * .318, *q) for q in L[:9]], [(sx * .318, *q) for q in L[:7:-1]]], (0, 0, .45), dark, 'lid')
    sheet([[(x, -.225, .05) for x in (-.33, .33)], [(x, .225, .05) for x in (-.33, .33)]], (0, 0, -1), dark, 'body')                # belly skin, seen only when it stands up
    look = Vector((0, -.55, -.83))                                                                                                     # faces the victim once the jaw is thrown open
    for x, y, z, r in ((-.105, -.010, .600, .040), (.080, .030, .600, .047), (-.010, -.095, .588, .030), (.185, -.060, .575, .026), (-.205, .055, .570, .024)):
        q = Vector((x, y, z)); d = (look + Vector((-x * .8, 0, 0))).normalized(); add(k.ball(r, q, 2), eye, 'lid', 80); e = [math.degrees(a) for a in d.to_track_quat('Z', 'Y').to_euler()]
        lid = k.torus(r * .93, r * .30, 10, 5, (0, 0, 0)); [setattr(v, 'co', (v.co.x, v.co.y * .80, v.co.z + r * .30)) for v in lid.data.vertices]; add(k.place(lid, q, e), gum, 'lid', 80); add(k.place(k.ball(r * .5, (0, 0, 0), 2, (.34, 1.05, .5)), q + d * r * .82, e), void, 'lid', 80)

    # ---- fangs: upper ones drop into the gaps between the lower ones; the centre gap of the lower row lets the tongue out
    def fang(x, y, up, length, r, bone):
        n = Vector((-x * .25, -y, 0)).normalized() if abs(x) < .29 else Vector((-x, 0, 0)).normalized(); s = 1 if up else -1; z = .372 if up else .418
        pts = [Vector((x, y, z)) + n * (length * (-.10 * math.sin(math.pi * t) + .16 * t * t)) + Vector((0, 0, s * length * t)) for t in (0, .3, .6, .85, 1)]
        o = k.tube(pts, [r, r * .92, r * .62, r * .30, r * .06], 6); add(o, ivory, bone, 80)
    for sx in (-1, 1):
        for x, l in ((.092, .115), (.158, .145), (.222, .110), (.283, .125)): fang(sx * x, -.182, True, l * R.uniform(.94, 1.06), .0205, 'body')
        for x, l in ((.036, .110), (.125, .155), (.190, .120), (.253, .135)): fang(sx * x, -.192, False, l * R.uniform(.94, 1.06), .0205, 'lid')
        for y, l in ((-.115, .100), (-.030, .090), (.055, .075)): fang(sx * .298, y, True, l, .018, 'body')
        for y, l in ((-.160, .110), (-.073, .100), (.012, .085), (.095, .065)): fang(sx * .298, y, False, l, .018, 'lid')
    # drool / sinew strands: tiny when shut, stretched between the jaws by their weights when open
    for x, y, r in ((.302, .06, .013), (-.300, -.02, .012), (-.304, .10, .014), (.300, .125, .014)):
        n = 8; S = [i / (n - 1) for i in range(n)]; o = k.tube([(x, y, .362 + .066 * s) for s in S], [r * (.30 + 2.8 * (s - .5) ** 2) for s in S], 5); w = iter([s for s in S for _ in range(5)]); P.append(k.part(k.weight(o, lambda co: (lambda s: {'body': 1 - s, 'lid': s})(next(w))), gum, crease=80))

    # ---- tongue: flattened, grooved sweep along the rest curl; every ring blends between its two nearest bones
    T = [TONGUE[0] * 2 - TONGUE[1], *TONGUE, TONGUE[3] * 2 - TONGUE[2]]; n = 19; m = 12; bm = k.bmesh.new(); rings = []; wt = []
    def curve(s): i = min(2, int(s)); u = s - i; a, b, c, d = T[i:i + 4]; return .5 * (2 * b + (c - a) * u + (2 * a - 5 * b + 4 * c - d) * u * u + (3 * b - a - 3 * c + d) * u ** 3)
    for j in range(n):
        s = 3 * (j / (n - 1)) ** .93; p = curve(s); t = (curve(min(3, s + .02)) - curve(max(0, s - .02))).normalized(); up = t.cross(Vector((1, 0, 0))); f = s / 3; w = (.060 + .020 * math.sin(math.pi * min(1, f * 1.15))) * math.sqrt(max(.03, 1 - max(0, (f - .72) / .28) ** 2)); h = .55 * w + .006
        rings.append([bm.verts.new(p + Vector((w * math.cos(a), 0, 0)) + up * (h * math.sin(a) - (.016 * math.exp(-(math.cos(a) / .28) ** 2) if math.sin(a) > 0 else 0))) for a in (i * 2 * math.pi / m for i in range(m))])
        q = min(2.0, max(0.0, s - .5)); i = min(1, int(q)); u = q - i; wt += [{f'tongue_{i + 1}': 1 - u, f'tongue_{i + 2}': u}] * m
    for a, b in zip(rings, rings[1:]):
        for i in range(m): bm.faces.new((a[i], a[(i + 1) % m], b[(i + 1) % m], b[i]))
    bm.faces.new(rings[0]); bm.faces.new(rings[-1]); k.bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); w = iter(wt); P.append(k.part(k.weight(k._obj(bm), lambda co: next(w)), tong, crease=80))

    # ---- stubby feet tucked under the hollow base; they belong to root, so they stay planted when the body rises
    for b, (x, y) in FEET.items():
        add(k.tube([(x * .93, y + .01, .20), (x, y + .012, .11), (x, y + .008, .035)], [.050, .040, .034], 7), gum, b, 80); add(k.ball(.05, (x, y - .008, .024), 2, (.95, 1.15, .46)), gum, b, 80)
        for i in (-1, 0, 1): add(k.tube([(x + i * .028, y - .045, .024), (x + i * .034, y - .072, .026), (x + i * .038, y - .096, .003)], [.013, .010, .001], 5), ivory, b, 80)

    B = [('root', (0, 0, 0), (0, 0, .2), None), ('body', (0, 0, .01), (0, 0, .3), 'root'), ('lid', HINGE, HINGE + Vector((0, -.35, 0)), 'body')]
    B += [(f'tongue_{i + 1}', TONGUE[i], TONGUE[i + 1] + Vector((.012, 0, 0)), f'tongue_{i}' if i else 'body') for i in range(3)] + [(b, (x, y, .12), (x, y - .06, .03), 'root') for b, (x, y) in FEET.items()]
    # (tongue bones aim a hair beside the next joint: Blender's FBX importer connects bones that line up exactly, and connected bones ignore the stretch offsets)
    arm = k.rig(B); E = k.ease; D = [(b - a).normalized() for a, b in zip(TONGUE, TONGUE[1:])]; REST = [math.degrees(math.atan2(d.z, d.y)) % 360 for d in D]; bump = lambda f, a, b: math.sin(math.pi * min(1, max(0, (f - a) / (b - a))))

    # ---- animation helpers: poses are given as absolute tongue directions (90 up, 180 forward, 270 down) and body tilt that never sinks through the floor
    def tongue(p, ang, ext=(0, 0), sway=0.0):
        last = 0.0
        for i in range(3): d = ang[i] - REST[i]; p.set(f'tongue_{i + 1}', (d - last, 0, sway * (i + 1) * .5), D[i - 1] * ext[i - 1] if i else (0, 0, 0)); last = d

    def body(p, y=0.0, h=0.0, rx=0.0, ry=0.0, rz=0.0, sq=1.0):
        a, b = math.radians(rx), math.radians(ry); low = min(-x * math.sin(b) + math.cos(b) * v * math.sin(a) for x in (-.37, .37) for v in (-.26, .26)); p.set('body', (rx, ry, rz), (0, y, h - low), (2 - sq if sq < 1 else 1, sq, 2 - sq if sq < 1 else 1))

    def disguised(p, t, f): b = .5 - .5 * math.cos(2 * math.pi * t); body(p, sq=1 + .006 * b); p.set('lid', (-.8 * b, 0, 0))

    def bite(p, t, f):
        op = E(f, 2, 7) - E(f, 19, 22); go = E(f, 7, 15) * (1 - E(f, 26, 35)); lash = E(f, 6, 11) * (1 - E(f, 14, 19)); shut = bump(f, 21, 26); y = -.40 * go
        body(p, y - .05 * shut, .085 * E(f, 1, 5) * (1 - E(f, 20, 22)) + .05 * bump(f, 26, 35), -13 * bump(f, 2, 13) + 11 * bump(f, 13, 25), 0, 3 * math.sin(f * 1.3) * bump(f, 7, 20), 1 - .05 * bump(f, 0, 4) - .07 * shut)
        p.set('lid', (-92 * op - 9 * bump(f, 22.5, 27), 0, 0)); q = [REST[i] + (v - REST[i]) * lash for i, v in enumerate((106, 172 - 16 * bump(f, 6, 10), 184 + 45 * bump(f, 6, 10) - 30 * bump(f, 10, 15)))]; tongue(p, q, (.20 * lash, .44 * lash), 9 * math.sin(f * .9) * lash)
        for i, b in enumerate(FEET): d = (i % 3 > 0) * 1.5; g = E(f, 7 + d, 14 + d) * (1 - E(f, 26 + d, 34 + d)); p.set(b, (0, 0, 0), (0, -.40 * g, .045 * (bump(f, 7 + d, 14 + d) + bump(f, 26 + d, 34 + d))))

    def hit(p, t, f):
        a = E(f, 0, 3) * (1 - E(f, 5, 16)); body(p, .085 * a, .03 * bump(f, 0, 8), -9 * a, 3 * a * math.sin(f), 5 * math.sin(f * 1.1) * a, 1 - .05 * bump(f, 8, 15)); p.set('lid', (-30 * bump(f, 1, 9) - 7 * bump(f, 9, 14), 0, 0))
        for b in FEET: p.set(b, (0, 0, 0), (0, .085 * a, 0))

    def death(p, t, f):
        jerk, fall = E(f, 0, 6) * (1 - E(f, 10, 17)), E(f, 10, 19); loll = E(f, 8, 24); body(p, .03 * fall, .07 * jerk, -10 * jerk + 5 * fall, 9.5 * fall + 2 * bump(f, 19, 27), -6 * fall, 1 - .07 * fall - .03 * bump(f, 17, 24))
        p.set('lid', (-62 * E(f, 1, 7) - 52 * E(f, 11, 20) + 12 * bump(f, 20, 28) + 4 * bump(f, 28, 35), 0, 0)); q = [REST[i] + (v - REST[i]) * loll for i, v in enumerate((101, 172, 264 + 14 * bump(f, 22, 34)))]; tongue(p, q, (.09 * loll, .17 * loll), 6 * loll)
        for b, (x, y) in FEET.items(): s = math.copysign(1, x); p.set(b, (0, 0, 24 * s * fall), (.05 * s * fall, -.03 * fall if y < 0 else .05 * fall, 0))

    # bake with the jaw thrown open: a posed twin rig deforms the first part's joined mesh, so nothing inside is baked black
    twin = k.rig(B); q = k.Pose(twin); q.set('lid', (-85, 0, 0)); tongue(q, (100, 150, 190), (.10, .15))
    for pb in twin.pose.bones: l, r, s = q.basis(pb.name); pb.location, pb.rotation_quaternion, pb.scale = l, r, s
    P[0].modifiers.new('BakePose', 'ARMATURE').object = twin
    k.finish('chr_en_treasure_mimic', P, arm, [k.clip(arm, 'idle_disguised', 90, disguised, True), k.clip(arm, 'ambush_bite', 36, bite), k.clip(arm, 'hit', 18, hit), k.clip(arm, 'death', 40, death)], 2048, ['enemy', 'mimic', 'container'],
             {'Mesh_Body': {'emissionIntensity': 2.3}}, {'archetype': 'treasure_mimic', 'sockets': {'fx': 'tongue_3', 'mouth': 'lid'}}, bevel_r=.003, ao_dist=.14, cav_dist=.018)

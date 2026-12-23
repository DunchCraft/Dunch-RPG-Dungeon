"""Gloom-Wisp Lantern: a gothic wrought-iron cage lantern carried by the wailing spirit that burns inside it.

The iron is six-sided with a flat side toward -Y, where the little door stands ajar. Six spectral tendrils pour out of the base."""
import math, random
import numpy as np
from mathutils import Matrix, Quaternion, Vector as V

FLOOR, TOP, EYE = 1.100, 1.392, V((0, 0, 1.712))                                   # cage floor, cage top, eyelet that carries the ring
R, FACE = .150, .150 * math.cos(math.pi / 6)                                       # posts stand on radius R; the panels lie FACE from the axis
HEART = V((0, 0, 1.205))


def lancet(w, z0, spring, n=5):
    """Pointed arch outline: each side is an arc struck from the opposite springing point."""
    arc = [(-w + 2 * w * math.cos(a), spring + 2 * w * math.sin(a)) for a in [i * math.pi / 3 / n for i in range(n + 1)]]; return [(-w, z0), (w, z0)] + arc + [(-x, z) for x, z in arc[-2::-1]]


def iron(k, m, add, rnd):
    """Everything forged: plinth, twisted posts, lancet panels, spire. `add(object, material, bone, crease)`."""
    hexa = lambda p, b=.004, seg=2: k.bevel(k.lathe(p, 6), b, seg)
    ring6 = lambda o, a: k.place(o, rot=(0, 0, a))
    # plinth: stepped, with a riveted band and an iron drop below, where the spirit leaks out
    add(hexa([(0, 1.020), (.075, 1.020), (.100, 1.032), (.146, 1.040), (.170, 1.050), (.172, 1.080), (.156, 1.088), (.156, FLOOR), (0, FLOOR)]), m['iron']); add(k.lathe([(0, .925), (.012, .950), (.026, .972), (.016, .990), (.034, 1.004), (.052, 1.024), (0, 1.026)], 8), m['brass'])
    for i in range(6):
        for x in (-.052, 0, .052): add(ring6(k.lathe([(.0085, 0), (.0065, .004), (0, .0065)], 6, (x, -.1475, 1.065), (90, 0, 0)), i * 60), m['brass'])
    # posts and panels. Panel 0 faces -Y and hangs on the door bone.
    for i in range(6):
        a = math.radians(i * 60); p = V((R * math.cos(a), R * math.sin(a), 0))
        add(k.tube([p + V((0, 0, z)) for z in np.linspace(FLOOR, TOP, 15)], .0140, 4, twist=.42), m['iron'], crease=40)
        for z, s in ((FLOOR - .002, 1), (TOP + .002, -1)): add(k.lathe([(0, 0), (.021, 0), (.021, .010 * s), (.014, .026 * s), (0, .026 * s)], 8, p + V((0, 0, z))), m['brass'])
        w, h, gap = .0600, TOP - FLOOR, .004 if i == 0 else -.003; f = k.prism([(-w, gap), (w, gap), (w, h - gap), (-w, h - gap)], .014); k.boolean(f, k.prism(lancet(.047, .020, .172), .05)); k.bevel(f, .0025, 1)
        bar = k.tube([(0, 0, z) for z in np.linspace(.016, .258, 11)], .0068, 4, twist=.55); knot = k.lathe([(.004, .088), (.013, .098), (.004, .108)], 6); door = i == 0; bone = 'door' if door else 'lantern'; objs = [f, bar, knot]
        if door: objs += [k.torus(.013, .0035, 10, 5, (-.052, -.012, .118), (90, 0, 0)), k.cyl(.0085, .040, (.066, 0, .045), n=8, b=.002, seg=1), k.cyl(.0085, .040, (.066, 0, .205), n=8, b=.002, seg=1)]
        for o in objs:
            if door: k.place(k.place(o, (-.066, 0, 0)), rot=(0, 0, 48)); k.place(o, (.066, 0, 0))                                                         # ajar on its right-hand hinge
            add(ring6(k.place(o, (0, -FACE, FLOOR)), i * 60), m['brass'] if o in objs[2:] else m['iron'], bone)
    # spire: concave hexagonal roof, ridge ribs with crockets, a gablet with a glowing window over every face
    roof = [(.196, 1.404), (.198, 1.414), (.176, 1.430), (.138, 1.466), (.104, 1.516), (.074, 1.572), (.048, 1.628), (.031, 1.662)]; add(hexa([(0, TOP), (.150, TOP), (.186, 1.396)] + roof + [(0, 1.664)], .003, 1), m['roof'])
    for i in range(6):
        a = math.radians(i * 60); d = V((math.cos(a), math.sin(a), 0)); tip = [d * .206 + V((0, 0, 1.409)), d * .226 + V((0, 0, 1.418)), d * .238 + V((0, 0, 1.438))]
        add(k.tube([d * (r + .002) + V((0, 0, z + .002)) for r, z in roof[:1:-1]] + tip, [.006, .0065, .007, .0075, .008, .009, .008, .0055, .0015], 6), m['iron'])                      # ribs sweep out into horns at the eaves
        for r, z in ((.121, 1.491), (.090, 1.544), (.063, 1.600)): add(k.place(k.lathe([(0, 0), (.007, 0), (.0115, .010), (0, .026)], 5), d * (r + .004) + V((0, 0, z)), (0, 40, math.degrees(a))), m['brass'])
        g = k.prism([(-.050, 0), (.050, 0), (.047, .010), (0, .076), (-.047, .010)], .070); g.data.materials.append(m['roof'].m); c = k.prism(lancet(.0165, .017, .030, 4), .012, loc=(0, -.034, 0)); c.data.materials.append(m['window'].m); k.boolean(g, c)
        add(ring6(k.place(g, (0, -.1190, 1.420)), i * 60), None)                                                                                           # boolean leaves the window's own material in the cut
        for s in (-1, 1): add(ring6(k.tube([(s * .057, -.154, 1.424), (s * .047, -.155, 1.435), (0, -.155, 1.501)], [.004, .005, .005], 5), i * 60), m['iron'])
        add(ring6(k.lathe([(0, 0), (.006, 0), (.009, .008), (0, .026)], 5, (0, -.153, 1.499)), i * 60), m['brass'])
    add(k.lathe([(.026, 1.650), (.037, 1.661), (.033, 1.671), (.015, 1.679), (.021, 1.689), (.010, 1.700), (0, 1.700)], 8), m['brass']); add(k.torus(.0125, .0042, 12, 5, EYE, (0, 90, 0)), m['brass'])
    add(k.torus(.036, .0062, 20, 6, EYE + V((0, 0, .034)), (90, 0, 0)), m['iron'], 'ring')


def flame(k, m, add):
    """The spirit: a leaning teardrop of fire with curling side tongues and a hollow, wailing face."""
    def lick(o, amp, ph):
        for v in o.data.vertices: q = max(0, v.co.z - HEART.z) / .16; v.co.x += amp * math.sin(q * 3.4 + ph) * q; v.co.y += amp * .8 * q
        o.data.update(); return o
    prof = [(0, 1.118), (.030, 1.124), (.054, 1.146), (.067, 1.178), (.069, 1.208), (.060, 1.240), (.044, 1.274), (.030, 1.306), (.017, 1.334), (0, 1.368)]
    add(lick(k.displace(k.lathe(prof, 14), .012, 16, 2), .026, 0), m['core'], 'core', 60)
    for a, h, r in ((40, .125, .022), (160, .150, .024), (285, .110, .018)):
        d = V((math.cos(math.radians(a)), math.sin(math.radians(a)), 0)); s = V((-d.y, d.x, 0))
        add(k.tube([V((0, 0, 1.165 + h * q)) + d * (.056 + .030 * math.sin(q * 3.0)) + s * .030 * q * q for q in np.linspace(0, 1, 7)], [r * x for x in (.55, .95, 1, .85, .6, .32, .03)], 7), m['core'], 'core', 60)
    for x, z, sc, tilt in ((-.029, 1.220, (.0200, .014, .0300), -40), (.029, 1.220, (.0200, .014, .0300), 40), (0, 1.160, (.0220, .014, .0300), 0)):
        o = k.ball(1, sub=2)
        for v in o.data.vertices: v.co.x *= (1 - min(1, abs(v.co.z)) ** 1.5) ** .5                                                                         # pointed slits, not buttons
        add(k.place(o, (x, -.0660 + abs(x) * .20, z), (-6, tilt, 0), sc), m['void'], 'core', 60)


def build(k):
    rnd = random.Random(4); P = []; verts = {}; sep = lambda x: x.node('ShaderNodeSeparateXYZ', inputs={0: x.coords()}).outputs
    m = {'iron': k.metal('iron', '#33353c', '#9b9ea6', '#0c0b0e', .62, .95, 18, .005, '#4b2c1c'), 'roof': k.metal('roof', '#2a2d38', '#868b99', '#0a0a0e', .55, .9, 22, .005, '#39303a'), 'brass': k.metal('brass', '#6e5630', '#cdb278', '#1c130a', .75, 1.0, 16, .004),
         'window': k.glow('window', '#7a5cf5', .60, '#8f78ff', 20), 'core': k.glow('core', '#b8a8ff'), 'tendril': k.glow('tendril', '#8f86ff'), 'void': k.Mat('void')}
    m['void'].ch.update(albedo=(.006, .003, .014), smooth=.1)
    # fire and tendrils run from violet at the root to cyan at the tips, broken up by long vertical streaks
    for x, z0, z1, stops, sc in ((m['core'], 1.12, 1.37, [(0, '#3d22d8'), (.36, '#8a6cff'), (.62, '#7393ff'), (1, '#38c4ff')], (26, 26, 7)), (m['tendril'], 1.02, .36, [(0, '#5034dc'), (.45, '#6c74ff'), (1, '#3ccaff')], (30, 30, 5))):
        g = x.math('MULTIPLY', x.math('SUBTRACT', sep(x)[2], z0), 1 / (z1 - z0)); s = x.ramp(x.noise(1, 3, .5, x.coords(sc), .6), [(.34, .20), (.66, .90)]); x.ch['emit'] = x.mix(1.0, x.ramp(g, [(p, k.hexc(c)) for p, c in stops]), s, 'MULTIPLY')
    # light spilling from the spirit onto the ironwork that faces it; baked, so it needs no extra light in the scene
    for x in (m['iron'], m['roof'], m['brass']):
        v = x.node('ShaderNodeVectorMath', operation='SUBTRACT'); x.put(v.inputs[0], tuple(HEART)); x.put(v.inputs[1], x.coords()); n = x.node('ShaderNodeVectorMath', operation='NORMALIZE'); x.put(n.inputs[0], v.outputs[0]); l = x.node('ShaderNodeVectorMath', operation='LENGTH'); x.put(l.inputs[0], v.outputs[0])
        d = x.node('ShaderNodeVectorMath', operation='DOT_PRODUCT'); x.put(d.inputs[0], n.outputs[0]); x.put(d.inputs[1], x.node('ShaderNodeNewGeometry').outputs['Normal']); near = x.ramp(l.outputs['Value'], [(.05, 1), (.24, 0)]); x.ch['emit'] = x.mix(x.math('MULTIPLY', x.math('MULTIPLY', d.outputs['Value'], near, True), .38), (0, 0, 0), k.hexc('#8a74ff'))

    def adder(mesh):
        def add(o, mat, b='lantern', crease=35): P.append(k.part(o, mat, b, mesh, crease)); verts.setdefault(b, []).extend(tuple(v.co) for v in o.data.vertices); return o
        return add
    lantern = adder('Mesh_Lantern'); iron(k, m, lantern, rnd); flame(k, m, adder('Mesh_Core'))
    # broken chain, still pulled up and back by a hand that is no longer there. Links alternate their plane; the last one is torn open.
    J = [V(p) for p in ((.036, .000, 1.752), (.066, .022, 1.768), (.092, .052, 1.772), (.112, .086, 1.764), (.128, .120, 1.746))]
    for i, (a, b) in enumerate(zip(J, J[1:])):
        u = (b - a).normalized(); s = u.orthogonal().normalized(); s = Matrix.Rotation(math.radians(90 * (i % 2)), 3, u) @ s; L = (b - a).length * .5 + .0065; t = [2 * math.pi * (j + .5) / 12 for j in range(12)]; pts = [(a + b) / 2 + u * L * math.cos(x) * (1 if abs(math.cos(x)) > .5 else 1.15) + s * .0125 * math.sin(x) for x in t]
        lantern(k.tube(pts[2:] if i == 3 else pts, .0042, 5, closed=i < 3), m['iron'], f'chain_{"abcd"[i]}')
    # tendrils: a path that starts straight down, then leans back and sways; three bones along each
    T = {}
    for i, (az, r0, L, lean, sway, ph) in enumerate(((90, .046, .82, 50, 32, .0), (-35, .028, .68, 44, -34, .2), (-145, .028, .72, 40, 36, .55), (25, .025, .76, 62, 32, .8), (155, .025, .72, 58, -34, .35), (-90, .022, .56, 34, 28, .65))):
        a = math.radians(az); p = V((math.cos(a), math.sin(a), 0)) * (.018 if i == 0 else .082) + V((0, 0, 1.045)); path = [p.copy()]; N = 60; yaw = math.radians((az - 90 + 180) % 360 - 180) * (.22 if abs(az) < 91 or az > 90 else 0)
        for j in range(N):
            q = (j + .5) / N; e = math.radians(lean) * q ** 1.4 + math.radians(10) * math.sin(q * 7 + ph * 6.28) * q; w = math.radians(sway) * math.sin(q * 6.0 + ph * 6.28) * q ** .7; out = V((math.cos(a), math.sin(a), 0)) * .55 * (1 - q) ** 3 * (i > 0)
            d = V((math.sin(w), math.sin(e) * math.cos(w), -math.cos(e) * math.cos(w))); d.rotate(Quaternion((0, 0, 1), yaw)); p = p + (d + out).normalized() * L / N; path.append(p.copy())
        rad = lambda q: r0 * (.75 + .25 * k.ease(q, 0, .15)) * (1 - q) ** .85 + .0008; idx = [round(N * (q / 15) ** .92) for q in range(16)]; o = k.tube([path[j] for j in idx], [rad(j / N) for j in idx], 8); n = 'tendril_' + 'abcdef'[i]; arr = np.array(path)

        def skin(co, arr=arr, n=n):
            q = float(np.argmin(((arr - np.array(co)) ** 2).sum(1))) / N; b = k.ease(q, .20, .48); c = k.ease(q, .52, .84); return {n + '1': 1 - b, n + '2': b * (1 - c), n + '3': c}
        wind = [path[j] + V((math.cos(g), math.sin(g), 0)) * (rad(j / N) * 1.25 + .007) for j in range(3, N - 2, 3) for g in [ph * 6.28 + j * .17 * (-1) ** i]]; strand = k.tube(wind, [.0062 * math.sin(math.pi * min(1, (q + .06) * 1.0)) ** .6 * (1 - .5 * q) + .0006 for q in np.linspace(0, .94, len(wind))], 5)
        for x in (o, strand): P.append(k.weight(k.part(x, m['tendril'], None, 'Mesh_Tendrils', 80), skin))
        T[n] = [path[0], path[round(N * .34)], path[round(N * .68)], path[N]]

    # 'hover' sits a hair off the root's axis: Blender's FBX importer glues in-line bones together and would drop its travel in previews
    hinge = V((.066, -FACE, FLOOR)); B = [('root', (0, 0, 0), (0, 0, .3), None), ('hover', (0, .02, 1.2), (0, .02, 1.45), 'root'), ('lantern', EYE, EYE + V((0, 0, .12)), 'hover'), ('door', hinge, hinge + V((0, 0, .2)), 'lantern'), ('core', HEART, HEART + V((0, 0, .12)), 'lantern'), ('ring', EYE, EYE + V((0, 0, .05)), 'lantern')]
    B += [(f'chain_{"abcd"[i]}', J[i], J[i + 1], 'ring' if i == 0 else f'chain_{"abcd"[i - 1]}') for i in range(4)] + [(n + str(i + 1), q[i], q[i + 1], 'lantern' if i == 0 else n + str(i)) for n, q in T.items() for i in range(3)]
    arm = k.rig(B); head = {b[0]: V(b[1]) for b in B}; chain = ['chain_' + c for c in 'abcd']; w = k.wave; e = k.ease; ROOT = [.0, .23, .51, .77, .38, .64]

    def undulate(p, t, amp=1.0, bend=0.0, gather=0.0, sc=1.0):
        """The same wave runs down every chain with a delay per bone, so each tendril cracks like slow kelp."""
        for i, n in enumerate(T):
            for j in range(3):
                lag = ROOT[i] - .17 * j; side = 1 if head[n + '1'].x >= 0 else -1
                p.set(f'{n}{j + 1}', (amp * (5, 11, 15)[j] * w(t, 1, lag) + bend * (.8, 1, .9)[j] - gather * (14, 30, 42)[j], gather * side * (10, 16, 20)[j], amp * (3, 9, 13)[j] * w(t, 1, lag + .25)), scale=sc if j == 0 else 1.0)

    def drift(p, t, amp=1.0):
        p.set('ring', (0, 9 * amp * w(t, 1, .3), 0))
        for j, c in enumerate(chain): p.set(c, (7 * amp * w(t, 1, .1 - .12 * j), 8 * amp * w(t, 1, .45 - .12 * j), 9 * amp * w(t, 1, .7 - .12 * j)))

    def idle(p, t, f):
        p.set('hover', (2.5 * w(t, 1, .1), 0, 9 * w(t, 1, .55)), (.018 * w(t, 1, .25), .012 * w(t, 1, .4), .042 * w(t))); p.set('lantern', (4.5 * w(t, 1, .3), 5.5 * w(t, 1, .02), 0)); p.set('door', (0, 0, 13 * w(t, 2, .2) + 5 * w(t, 3)))
        u = .06 * w(t, 3) + .035 * w(t, 5, .3); p.set('core', (5 * w(t, 2, .1), 6 * w(t, 2, .4), 9 * w(t, 1, .2)), scale=(1 + u, 1 + .9 * u + .05 * w(t, 2), 1 + u)); drift(p, t); undulate(p, t)

    def zap(p, t, f):
        up, go, back = e(t, 0, .36), e(t, .40, .52), e(t, .60, 1); rear = up * (1 - go); hold = go * (1 - back); kick = math.sin(math.pi * e(t, .54, .92)); shake = rear * .8 * w(t, 9)
        p.set('hover', (-26 * rear + 32 * hold - 7 * kick, shake, 0), (0, .16 * rear - .40 * hold + .07 * kick, .09 * rear - .06 * hold)); p.set('lantern', (-10 * rear + 20 * go * (1 - e(t, .52, .74)) - 9 * kick, 0, 0)); p.set('door', (0, 0, -22 * rear + 62 * go * (1 - back)))
        p.set('core', (0, 0, 60 * go * (1 - back)), (0, -.035 * hold, 0), 1 + .38 * up * (1 - e(t, .46, .56)) + .55 * e(t, .40, .46) * (1 - e(t, .46, .56)) - .28 * e(t, .50, .58) * (1 - e(t, .66, 1)))      # charge, flash, spent, recover
        drift(p, t, 1 + 1.2 * go * (1 - back)); undulate(p, t, 1 + .5 * hold, 34 * hold - 12 * kick, rear)

    # death: burst, fall, topple. The lantern rolls over its lowest vertex without slipping, which is what sells the weight.
    N, F0, HIT, TIP = 40, 11, 24, 10; H = head['hover']; cloud = np.array(verts['lantern']) - np.array(H); turned = lambda q, c=cloud: c @ np.array(q.to_matrix()).T; turn = lambda ax, deg: Quaternion(ax, math.radians(deg))
    mid = V(cloud.mean(0)); cost = lambda q: (q @ mid).z - turned(q)[:, 2].min(); q1 = turn((0, 0, 1), -24) @ turn((1, 0, 0), -30) @ turn((0, 1, 0), 92)
    for i in range(600):                                                                                                                                   # settle: nudge until the centre of mass is as low as it gets
        n = turn(V((rnd.gauss(0, 1), rnd.gauss(0, 1), rnd.gauss(0, 1))).normalized(), rnd.uniform(0, 12) * (1 - i / 620)) @ q1
        if cost(n) < cost(q1): q1 = n
    fall = []; z, vz, xy, q0 = H.z, .7, V((0, 0, 0)), Quaternion()
    for f in range(N + 1):
        g = f - HIT; u = .10 * e(f, F0, HIT) + (.90 * min(1, max(0, g) / TIP) ** 2.2 if g <= TIP else .90 - .075 * abs(math.sin((g - TIP) * .75)) * math.exp(-(g - TIP) / 2.2) * (f < N - 1)); q = Quaternion().slerp(q1, u); c = turned(q); ground = .003 - c[:, 2].min()
        if f > F0: z += vz / 30; vz -= 12 / 30
        if z <= ground:
            j = int(np.argmin(turned(q0)[:, 2])); slip = turned(q0)[j] - c[j]; z = ground; vz = -.16 * vz if vz < -1.5 else 0.0; xy += V((slip[0], slip[1], 0))
        fall.append(Matrix.Translation(H + xy + V((0, 0, z - H.z))) @ q.to_matrix().to_4x4() @ Matrix.Translation(-H)); q0 = q
    about = lambda h, q: Matrix.Translation(h) @ q.to_matrix().to_4x4() @ Matrix.Translation(-h); lowest = lambda M, b: min((M @ V(c)).z for c in verts[b]); pts = [V(j) for j in J]; old = [V(j) for j in J]; seg = [(b - a).length for a, b in zip(J, J[1:])]; swing, links = [], []
    for f, D in enumerate(fall):
        fling = 78 * e(f, 10, 13) - 30 * e(f, 14, 22) + 74 * e(f, HIT + 5, HIT + TIP + 2)                                                                  # the door bangs open and ends where it meets the floor
        while fling > -40 and lowest(D @ about(hinge, turn((0, 0, 1), fling)), 'door') < .003: fling -= 1.0
        droop = 62 * e(f, HIT + 2, HIT + TIP); G = D @ about(EYE, turn((0, 1, 0), droop)); swing.append((fling, droop)); pts[0] = G @ J[0]
        for i in range(1, 5): v = (pts[i] - old[i]) * .90; old[i] = pts[i].copy(); pts[i] = pts[i] + v + V((0, 0, -12 / 900 * e(f, F0 - 2, F0 + 4)))
        for _ in range(30):                                                                                                                                # chain: rope of four links, solved against the floor
            for i in range(4): s = pts[i + 1] - pts[i]; s = s * (1 - seg[i] / max(s.length, 1e-6)); pts[i + 1] -= s * (1 if i == 0 else .5); pts[i] += s * (0 if i == 0 else .5)
            for i in range(1, 5): pts[i].z = max(pts[i].z, .018)
        L = [G]
        for i in range(4): L.append(Matrix.Translation(pts[i]) @ (L[-1].to_3x3() @ (J[i + 1] - J[i])).rotation_difference(pts[i + 1] - pts[i]).to_matrix().to_4x4() @ L[-1].to_3x3().to_4x4() @ Matrix.Translation(-J[i]))
        links.append([a.inverted() @ b for a, b in zip(L, L[1:])])

    def rel(p, bone, M, sc=1.0): h = head[bone]; p.set(bone, [math.degrees(a) for a in M.to_euler()], M @ h - h, sc)

    def death(p, t, f):
        rel(p, 'hover', fall[f]); shake = e(f, 0, 9) * (f < 12); p.set('lantern', (3.5 * shake * w(f / 3.1), 4 * shake * w(f / 2.3, 1, .3), 0)); fling, droop = swing[f]; p.set('door', (0, 0, fling)); p.set('ring', (0, droop, 0))
        for c, M in zip(chain, links[f]): rel(p, c, M)
        p.set('core', (0, 0, 40 * t), scale=max(.001, 1 + .55 * e(f, 0, 8) + .05 * w(f / 2.6) * shake + 1.1 * e(f, 8, 11) - 2.65 * e(f, 11, 14))); undulate(p, t * 2.2, 1 + 1.6 * e(f, 0, 8), 0, .9 * e(f, 7, 16), max(.001, 1 + .12 * e(f, 0, 8) - 1.12 * e(f, 9, 18)))

    k.finish('chr_en_gloom_wisp', P, arm, [k.clip(arm, 'idle_hover', 90, idle, True), k.clip(arm, 'zap_cast', 32, zap), k.clip(arm, 'death_burst', N, death)], 1024, ['enemy', 'floating', 'spirit'],
             {'Mesh_Lantern': {'emissionIntensity': 2.0}, 'Mesh_Core': {'emissionIntensity': 2.4, 'ownMaterial': True}, 'Mesh_Tendrils': {'surface': 'transparent', 'alpha': .6, 'emissionIntensity': 2.2}},
             {'archetype': 'gloom_wisp_lantern', 'sockets': {'fx': 'core', 'cast': 'core'}}, bevel_r=.0018, ao_dist=.10, cav_dist=.010)

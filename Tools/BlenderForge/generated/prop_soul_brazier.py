"""Soul brazier: a clawed wrought-iron bowl caged in ribs and skulls, heaped with coals that burn necrotic green.
Two submeshes share the footprint: Mesh_Intact and Mesh_Shattered (the same parts, broken and lying on the floor).
skull(), chain() and spline() are also used by prop_waygate_act2."""
import math, random


# ---------------------------------------------------------------- shared builders
def spline(pts, n):
    """n points along a Catmull-Rom curve through pts."""
    from mathutils import Vector
    P = [Vector(p) for p in pts]; P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]; out = []
    for i in range(n):
        u = i / (n - 1) * (len(P) - 3); s = min(int(u), len(P) - 4); t = u - s; a, b, c, d = P[s:s + 4]
        out.append(((b * 2) + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * t * t + (b * 3 - a - c * 3 + d) * t ** 3) / 2)
    return out


def skull(k, h, bone, socket, detail=220, jaw=True, eye=None):
    """Skull of height h facing -Y with its chin at z = 0. Sockets and nose take the `socket` material; `eye` adds an ember in each socket."""
    B = [((0, .10, .66), (.34, .42, .33)), ((0, -.13, .69), (.29, .23, .25)), ((0, -.20, .42), (.18, .16, .20)), ((0, -.24, .28), (.165, .14, .10))]
    for s in (-1, 1): B += [((s * .15, -.29, .585), (.16, .095, .06)), ((s * .245, -.19, .395), (.09, .17, .065)), ((s * .275, -.17, .49), (.055, .11, .12)), ((s * .27, .06, .46), (.07, .12, .10))]
    o = k.join([k.ball(1, c, 3, r) for c, r in B], 'skull'); k.remesh(o, .035); k.smooth(o, 5); k.decimate(o, min(1, detail / k.tris(o))); k.part(o, bone)
    for s in (-1, 1): k.boolean(o, k.part(k.place(k.ball(1, (0, 0, 0), 2, (.088, .20, .080)), (s * .132, -.38, .472), (0, s * 14, 0)), socket))
    k.boolean(o, k.part(k.prism([(-.055, -.045), (.055, -.045), (.012, .075), (-.012, .075)], .22, 0, loc=(0, -.36, .365)), socket)); P = [o]
    if eye: P += [k.part(k.ball(.052, (s * .130, -.275, .472), 1), eye) for s in (-1, 1)]
    for i in range(6): a = math.radians((i - 2.5) * 19); P.append(k.part(k.box((.044, .05, .085), (.155 * math.sin(a), -.225 - .150 * math.cos(a), .185 + .007 * (i % 2)), (0, 0, math.degrees(a)), 0), bone))
    if jaw:
        P.append(k.part(k.tube(spline([(-.27, .02, .43), (-.245, -.03, .22), (-.16, -.22, .085), (0, -.335, .06), (.16, -.22, .085), (.245, -.03, .22), (.27, .02, .43)], 9), [.035, .048, .056, .060, .068, .060, .056, .048, .035], 5), bone))
        for i in range(5): a = math.radians((i - 2) * 20); P.append(k.part(k.box((.041, .045, .06), (.145 * math.sin(a), -.205 - .140 * math.cos(a), .120 + .006 * (i % 2)), (0, 0, math.degrees(a)), 0), bone))
    return k.place(k.join(P, 'skull'), scale=h)


def chain(k, pts, mat, r=.012, h=.05, w=.028, n=10, m=6, roll=0.0, jitter=0.0, seed=0):
    """Interlocked links along a path: neighbours are turned 90 degrees and each wire sits inside the next link's end.
    r wire radius, h / w half length / half width of the wire's centre line. The path length is divided evenly."""
    from mathutils import Matrix, Vector
    P = spline(pts, 60); L = [0.0]; R = random.Random(seed)
    for a, b in zip(P, P[1:]): L.append(L[-1] + (b - a).length)
    c = max(1, math.ceil(L[-1] / (2 * h - 2.15 * r))); out = []; half = n // 2

    def at(d):
        i = next((i for i in range(1, len(L)) if L[i] >= d), len(L) - 1); f = (d - L[i - 1]) / max(L[i] - L[i - 1], 1e-9); return P[i - 1].lerp(P[i], f), (P[i] - P[i - 1]).normalized()
    ring = [(w * math.cos(a), 0, s * (h - w) + w * math.sin(a)) for s, o in ((1, 0), (-1, math.pi)) for a in [o + j * math.pi / (half - 1) for j in range(half)]]
    for i in range(c + 1):
        p, t = at(L[-1] * i / c); ref = Vector((0, -1, 0)) if abs(t.y) < .9 else Vector((0, 0, 1)); x = t.cross(ref).normalized(); y = t.cross(x)
        M = Matrix((x, y, t)).transposed().to_4x4() @ Matrix.Rotation(math.radians(roll + 90 * (i % 2) + R.uniform(-jitter, jitter)), 4, 'Z'); M.translation = p
        o = k.tube(ring, r, m, True); o.data.transform(M); out.append(k.part(o, mat))
    return k.join(out, 'chain')


# ---------------------------------------------------------------- local builders
def femur(k, L, r, mat, detail=150):
    e = [(-r * 1.0, 0, -L / 2), (r * 1.0, 0, -L / 2), (-r * .9, 0, L / 2), (r * 1.7, 0, L / 2 - r * .8)]; b = [k.ball(r * s, c, 2) for c, s in zip(e, (1.45, 1.45, 1.2, 1.35))]
    o = k.join([k.tube([(0, 0, z * L) for z in (-.48, -.3, 0, .3, .48)], [r * 1.3, r * .85, r * .8, r * .9, r * 1.2], 10)] + b, 'femur'); k.remesh(o, r * .42); k.smooth(o, 3); return k.part(k.decimate(o, detail / k.tris(o)), mat, crease=55)


def coal(k, name, heat, base='#17161a', ash='#5b5a60'):
    """Charcoal that glows where the lumps meet and along cracks; heat 0 is dead ash."""
    x = k.Mat(name); n = x.noise(20, 8, .65); c = x.mix(x.ramp(n, [(.4, 0), (.72, 1)]), k.hexc(base), k.hexc(ash)); x.ch['albedo'] = x.mix(x.math('MULTIPLY', x.edge(.006), .6), c, k.hexc(ash)); x.ch['smooth'] = .1; x.ch['normal'] = x.bump(n, .5, .006)
    if heat:
        deep = x.ramp(x.ao(.05), [(.30, 1), (.80, 0)]); crack = x.math('MULTIPLY', x.ramp(x.voronoi(24, None, 'DISTANCE_TO_EDGE'), [(.0, 1), (.10, 0)]), x.ramp(x.noise(9, 3), [(.42, 0), (.6, 1)])); g = x.math('MULTIPLY', x.math('MAXIMUM', deep, crack), heat, True)
        x.ch['emit'] = x.ramp(g, [(0, (0, 0, 0)), (.4, tuple(v * .22 for v in k.hexc('#12a044'))), (.75, k.hexc('#26c060')), (1, k.hexc('#7dffa6'))])
    return x


def build(k):
    import bmesh, bpy
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    R = random.Random(7); iron = k.metal('iron', '#565b67', '#b9b4aa', '#15120f', .62, 1.0, 16, .008, rust='#5a3420'); bone = k.bone('bone', '#bba981', '#3a2817', 26, .34); dark = k.bone('socket', '#1c140e', '#070504', 14, .1); rope = k.cloth('rope', '#7d6040', '#33220f', .05)
    soul = k.glow('soul', '#37d873', .95, '#8dffb2', 14); hot = coal(k, 'coal_hot', 1.0); dead = coal(k, 'coal_dead', 0, '#1b1a1f', '#55535a'); ember = k.glow('ember_faint', '#2c9a52', .5, '#6dff9a', 20); P = []

    def polar(r, a, z): return (r * math.cos(math.radians(a)), r * math.sin(math.radians(a)), z)

    def bowl():      # solid shell: outside from the bottom pole to a thick rolled rim, then back down the inside
        return k.part(k.lathe([(0, .600), (.11, .612), (.21, .665), (.285, .755), (.322, .860), (.340, .925), (.378, .938), (.390, .958), (.378, .978), (.338, .980), (.312, .925), (.285, .85), (.20, .74), (0, .69)], 22), iron, crease=30)

    def leg(bend=None, a=0, b=15):
        """One bar from the thorn above the rim, round the bowl, to a three-taloned foot. bend(point, t) deforms it; a..b keeps a broken length."""
        c = spline([(.335, 0, 1.30), (.425, 0, 1.14), (.428, 0, .96), (.372, 0, .78), (.265, 0, .56), (.180, 0, .37), (.215, 0, .19), (.330, 0, .085), (.375, 0, .070)], 16); T = [[(p, i / 15) for i, p in enumerate(c)][a:b + 1]]; W = [[.003 + .025 * k.ease(i / 15, 0, .3) + .006 * math.sin(i * 1.3) * (2 < i < 13) + .010 * k.ease(i / 15, .82, 1) for i in range(16)][a:b + 1]]
        if b == 15:
            for q in (-34, 0, 34):
                d = Vector((math.cos(math.radians(q)), math.sin(math.radians(q)), 0)); b = Vector((.345, 0, 0)); T.append([(p, 1.0) for p in spline([b + Vector((0, 0, .070)), b + d * .055 + Vector((0, 0, .078)), b + d * .100 + Vector((0, 0, .045)), b + d * .115 + Vector((0, 0, .002))], 5)]); W.append([.024, .024, .022, .015, .002])
        return k.join([k.part(k.tube([bend(p, t) if bend else p for p, t in q], w, 6 if j == 0 else 5), iron, crease=40) for j, (q, w) in enumerate(zip(T, W))], 'leg')

    def rib(s=1.0): return k.part(k.tube([p * s for p in spline([(.10, 0, .590), (.235, 0, .655), (.330, 0, .775), (.385, 0, .925), (.425, 0, 1.06), (.395, 0, 1.18), (.305, 0, 1.265)], 9)], [s * v for v in (.012, .016, .019, .019, .020, .021, .020, .016, .005)], 6), bone, crease=60)

    def lump(r, m): o = k.ball(r, (0, 0, 0), 1, (R.uniform(.8, 1.2), R.uniform(.8, 1.2), R.uniform(.65, .95))); k.displace(o, r * .55, 9 / r * .06, R.randint(0, 999), 1); return k.part(k.place(o, rot=(R.uniform(0, 360), R.uniform(0, 360), 0)), m, crease=20)
    # ------------------------------------------------ intact
    add = lambda o, m=None, mesh='Mesh_Intact': P.append(k.part(o, m, None, mesh, o.get('crease', 35.0))); add(bowl())
    for a in (90, 210, 330): add(k.place(leg(), rot=(0, 0, a)))
    add(k.torus(.182, .013, 18, 6, (0, 0, .365)), iron); add(k.torus(.342, .010, 20, 4, (0, 0, .90)), iron)
    for i in range(12): add(k.ball(.012, polar(.330, 15 + i * 30, .868), 1), iron)
    for a in (270, 30, 150):                       # each skull is framed by a pair of ribs and hangs over the rim
        for d in (-21, 21): add(k.place(rib(), rot=(R.uniform(-2, 2), 0, a + d)))
        s = skull(k, .235, bone, dark, 165, True, soul); k.place(s, rot=(-8, R.uniform(-6, 6), 0), scale=(1, .85, 1)); add(k.place(s, polar(.395, a, .775), (0, 0, a + 90)))
        for d in (-40, 40): add(k.cyl(.017, .15, polar(.372, a + d, .955), (0, 22, a + d), 5, .001, 0), iron)
        # femurs make a reciprocal triangle between the legs: one end rides over its neighbour, the other under
        f = femur(k, .60, .021, bone, 130); k.place(f, rot=(0, 90 + 6, 0)); add(k.place(f, polar(.155, a, .545), (0, 0, a + 90)))
    for a in (90, 210, 330):                       # crossed cord lashings: each loop runs behind the leg and in front of both bones
        c, e, t = Vector(polar(.288, a, .545)), Vector(polar(1, a, 0)), Vector(polar(1, a + 90, 0))
        for q in (48, 132): d = t * math.cos(math.radians(q)) + Vector((0, 0, math.sin(math.radians(q)))); add(k.tube([c + e * (.070 * math.cos(i * math.pi / 5)) + d * (.058 * math.sin(i * math.pi / 5)) for i in range(10)], .0105, 5, True), rope)
    for a, n in ((236, .19), (306, .14), (62, .15)):
        p = Vector(polar(.405, a, .945)); add(k.torus(.018, .006, 8, 4, p, (90, 0, a + 90)), iron); add(chain(k, [p + Vector((0, 0, -.026)), p + Vector((0, 0, -.026 - n / 2)), p + Vector((0, 0, -.026 - n))], iron, .0078, .033, .0185, 8, 4, a, 8, a)); add(k.cyl(.014, .055, p + Vector((0, 0, -.052 - n)), (180, 0, 0), 5, .001), bone)
    heap = k.lathe([(.315, .915), (.28, .945), (.20, .985), (.10, 1.020), (0, 1.030)], 16); k.displace(heap, .03, 9, 3); add(heap, hot)      # open caps must run rim to pole, or lathe faces them inwards
    for i in range(44):
        q = math.sqrt((i + .5) / 44); a = i * 137.5; r = .285 * q; add(k.place(lump(R.uniform(.030, .052), soul if i % 9 == 4 else hot), polar(r, a, 1.045 - .095 * q * q)))
    # ------------------------------------------------ shattered
    done = []

    def bvh(o): return BVHTree.FromPolygons([v.co for v in o.data.vertices], [p.vertices for p in o.data.polygons]), [v.co.copy() for v in o.data.vertices]

    def rest(o, x, y, yaw=0, rot=(0, 0, 0), tip=True, cap=9, slide=None):
        """Settle an object: tip it onto the nearest stable face of its hull, then lower it onto the floor or whatever already lies there (discarded if that is higher than cap).
        With slide=(dx, dy) it keeps its tilt and is moved until its low end reaches the floor, so it truly leans on what it touches."""
        k.place(o, rot=rot); c = sum((v.co for v in o.data.vertices), Vector()) / len(o.data.vertices); h = bmesh.new(); bmesh.ops.convex_hull(h, input=[h.verts.new(v.co) for v in o.data.vertices]); faces = []
        for f in h.faces:                              # the lower a face's plane lies under the centre of mass, the less stable it is
            n = f.normal if (f.verts[0].co - c).dot(f.normal) > 0 else -f.normal
            if n.z < -.5 and f.calc_area() > 1e-7: faces.append(((f.verts[0].co - c).dot(n), n.copy()))
        h.free()
        if tip: o.data.transform(min(faces, key=lambda q: q[0])[1].rotation_difference(Vector((0, 0, -1))).to_matrix().to_4x4())
        k.place(o, rot=(0, 0, yaw)); mn, mx = k.world_bounds([o]); k.place(o, (x - (mn.x + mx.x) / 2, y - (mn.y + mx.y) / 2, 2 - mn.z))
        while True:
            mn, mx = k.world_bounds([o]); T, mine = bvh(o)
            fall = [2.0] + [d for t, _ in done for v in mine for d in [t.ray_cast(v, (0, 0, -1), 2)[3]] if d is not None] + [d for _, vs in done for v in vs if mn.x < v.x < mx.x and mn.y < v.y < mx.y for d in [T.ray_cast(v, (0, 0, 1), 2)[3]] if d is not None]
            if not slide or min(fall) > 1.997: break
            k.place(o, (*slide, 0))
        k.place(o, (0, 0, -min(fall)))
        if k.world_bounds([o])[0].z > cap: bpy.data.objects.remove(o); return
        done.append(bvh(o)); add(o, None, 'Mesh_Shattered')
    jag = lambda: k.part(k.prism([(-.02, .4), (.035, .62), (-.03, .68), (.04, .75), (-.015, .82), (.05, .88), (.0, .93), (.03, 1.1), (.8, 1.1), (.8, .4)], 1.2, 0), iron)
    a, b = bowl(), bowl(); k.boolean(a, jag(), 'INTERSECT'); k.boolean(b, jag())
    rest(k.part(a, None, crease=30), .30, .22, 25, (0, 62, 0)); rest(k.part(b, None, crease=30), -.34, .10, 200, (0, 150, 0))
    ash = k.lathe([(.30, -.004), (.22, .014), (.12, .028), (0, .034)], 14); k.displace(ash, .010, 8, 5); k.place(ash, (.04, -.24, 0), scale=(1.15, .85, 1)); done.append(bvh(ash)); add(ash, dead, 'Mesh_Shattered')
    for i in range(30):
        q = math.sqrt((i + .5) / 30); g = math.radians(i * 137.5); rest(lump(.032 if i in (4, 11) else R.uniform(.022, .05), ember if i in (4, 11) else dead), .06 + .40 * q * math.cos(g), -.26 + .24 * q * math.sin(g), cap=.07)
    side = lambda p, t: p + Vector((0, .20 * math.sin(t * 3.0), 0)); kink = lambda p, t: p + Vector((.16 * max(0, t - .45), -.30 * max(0, t - .45), 0))
    rest(leg(side), .02, .74, 95, (90, 0, 0)); rest(leg(kink, 5), -.60, -.56, 150, (90, 0, 0)); rest(leg(None, 0, 6), .66, -.52, 35, (90, 0, 0)); rest(leg(kink, 0, 9), -.30, .0, 38, (0, 52, 0), False, 9, (-.012, -.016)); rest(leg(None, 8), .72, .30, 80, (90, 0, 0))
    rest(skull(k, .235, bone, dark, 165), .36, -.60, 24, (-22, 0, 0)); rest(skull(k, .235, bone, dark, 165, False), -.22, -.56, -30, (-10, 62, 0))
    for x, y, yaw, s in ((-.78, .42, 5, .55), (.80, -.08, 10, .60), (-.02, -.81, 85, .74)): rest(rib(s), x, y, yaw, (90, 0, 0))
    for x, y, yaw in ((-.78, -.04, 95), (.30, .20, -28)): rest(femur(k, .50, .021, bone, 130), x, y, yaw, (0, 90, 0))
    k.finish('prop_soul_brazier', P, None, (), 1024, ['prop', 'destructible', 'light', 'ritual'], {'Mesh_Intact': {'emissionIntensity': 2.4, 'stateOf': 'default'}, 'Mesh_Shattered': {'emissionIntensity': 1.4, 'defaultHidden': True, 'stateOf': 'shattered'}}, {}, bevel_r=.003, ao_dist=.14, cav_dist=.018)

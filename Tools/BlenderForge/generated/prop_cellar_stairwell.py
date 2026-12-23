"""Boar & Bone cellar stairwell: a kerbed hole in the floor with worn steps going down to a lamplit doorway, its two
riveted iron doors thrown back left and right. The floor is cut at `floorCutout`; the kerb covers the cut."""
import math, random
from generated.prop_waygate_act2 import pocked, hew, bite, engrave

LANTERN, DOORWAY = (.555, .640, -.72), (0, .90, -1.15)  # light sources, used both for geometry and for the baked glow
TREADS = (-.10, -.27, -.45, -.65, -.87, -1.10, -1.34, -1.58)
EDGES = (-.72, -.45, -.19, .05, .26, .45, .62, .77, .97) # the flight is shallow at the top, where the board camera sees it, and steep in the dark


def build(k):
    from mathutils import Vector
    R = random.Random(11); P = []; W = .74                # W = half width between the side walls

    def lit(x):
        """Sink a material into the well: albedo falls off with depth, and the lamp and doorway leave a warm pool in the emission map."""
        g = x.node('ShaderNodeNewGeometry'); z = x.node('ShaderNodeSeparateXYZ'); x.put(z.inputs[0], g.outputs['Position']); day = x.ch['albedo']; x.ch['albedo'] = x.mix(1.0, day, x.ramp(x.math('MULTIPLY', z.outputs[2], -.6), [(.06, 1), (.42, .50), (.95, .16)]), 'MULTIPLY'); total = None
        for (pos, reach, gain) in ((LANTERN, .60, .75), (DOORWAY, .50, .35)):
            d = x.node('ShaderNodeVectorMath', operation='SUBTRACT'); d.inputs[0].default_value = pos; x.put(d.inputs[1], g.outputs['Position']); L = x.node('ShaderNodeVectorMath', operation='LENGTH'); x.put(L.inputs[0], d.outputs[0]); n = x.node('ShaderNodeVectorMath', operation='NORMALIZE'); x.put(n.inputs[0], d.outputs[0]); c = x.node('ShaderNodeVectorMath', operation='DOT_PRODUCT'); x.put(c.inputs[0], n.outputs[0]); x.put(c.inputs[1], g.outputs['Normal'])
            f = x.math('MULTIPLY', x.math('POWER', x.math('SUBTRACT', 1.0, x.math('DIVIDE', L.outputs['Value'], reach), True), 1.7), x.math('MULTIPLY', x.math('ADD', c.outputs['Value'], .25, True), gain)); total = f if total is None else x.math('ADD', total, f, True)
        x.ch['emit'] = x.mix(total, (0, 0, 0), x.mix(1.0, x.mix(.45, day, (.5, .5, .5)), k.hexc('#ff9a3c'), 'MULTIPLY')); return x
    kerb = [pocked(k, 'kerb_a', '#666973', '#363842', '#989da8', 5.0, cracks=False), pocked(k, 'kerb_b', '#5b5e69', '#2f313b', '#8d919d', 5.5)]; step = [lit(pocked(k, 'step_a', '#686a72', '#383a42', '#a0a3ab', 4.5, cracks=False)), lit(pocked(k, 'step_b', '#5d6068', '#303239', '#92959e', 5.5, cracks=False))]
    brick = [lit(pocked(k, 'brick_a', '#585a64', '#2b2d35', '#858893', 6, cracks=False)), lit(pocked(k, 'brick_b', '#615c5e', '#302c30', '#8d888a', 6, cracks=False)), lit(pocked(k, 'brick_c', '#4d505b', '#26282f', '#7a7e8a', 6, moss='#3a4a2c', cracks=False))]; mortar = lit(k.stone('mortar', '#26262c', '#121216', '#33333a', 8, cracks=False))
    plate = [k.metal('plate_a', '#3b414b', '#918e89', '#120f0d', .52, 1.0, 9, .007, rust='#663c22'), k.metal('plate_b', '#343a45', '#8a8782', '#120f0d', .48, 1.0, 11, .007, rust='#5a351f'), k.metal('plate_c', '#444a53', '#96938d', '#14110e', .55, 1.0, 8, .007, rust='#6e4326')]; iron = k.metal('iron', '#4e525c', '#b0aca4', '#14110e', .6, 1.0, 14, .008, rust='#5a3420'); bone = k.bone('bone', '#c2af86', '#4a3522', 18, .3)
    void = k.bone('nostril', '#0c0b0c', '#030303', 9, .1); lamp = k.glow('lamp', '#ff9a2e', 1.0, '#ffd27a', 9); door = k.Mat('doorglow'); q = door.coords((1.9, 0, 1.25)); r = door.node('ShaderNodeVectorMath', operation='DISTANCE'); door.put(r.inputs[0], q); r.inputs[1].default_value = (0, 0, -1.98); door.ch.update(albedo=(.02, .012, .006), emit=door.ramp(r.outputs['Value'], [(.10, k.hexc('#c9742a')), (.45, k.hexc('#6b3110')), (.80, k.hexc('#1e0c04')), (1, k.hexc('#070302'))]), smooth=.1, bevel=0.0)

    def add(o, m=None, c=24): P.append(k.part(o, m, None, 'Mesh_Stairwell', c)); return o

    def stone(size, loc, m, chips=1, jit=.008, b=.012, notch=0): o = add(k.place(hew(k, R, k.box(size, b=0), chips, jit, b), loc), m); return bite(k, R, o, m, notch) if notch else o
    # ------------------------------------------------ steps: two slabs each, hollowed by feet towards the middle
    for i, z in enumerate(TREADS):
        y0, y1 = EDGES[i], EDGES[i + 1]; cut = R.uniform(-.28, .28); lower = TREADS[i + 1] if i < 7 else z - .12
        for x0, x1 in ((-W - .015, cut - .004), (cut + .004, W + .015)):
            tilt = R.uniform(-.008, .008); xs = [x1 + (x0 - x1) * j / 4 for j in range(5)]; top = [(x, z + tilt - .034 * math.exp(-(x / .30) ** 2)) for x in xs]; o = k.prism([(x0, lower - .03), (x1, lower - .03)] + top, y1 - y0 + .035, 0); m = R.choice(step); add(k.place(hew(k, R, o, 0, .004, .014), (0, (y0 + y1) / 2 + .012 + R.uniform(-.006, .006), 0)), m)
    # ------------------------------------------------ walls: rubble-coursed bricks in front of a dark backing, only where the steps leave them visible
    for s in (-1, 1): add(k.box((.03, 1.70, 1.62), (s * .836, 0, -.830), b=0), mortar)
    add(k.box((1.70, .03, 1.62), (0, -.836, -.830), b=0), mortar)
    tread = lambda y: next((TREADS[i] for i in range(8) if y < EDGES[i + 1]), TREADS[-1]); H = .197
    for c in range(8):
        z1 = -.022 - c * H; zc = z1 - H / 2
        for s in (-1, 1):
            y = -.83 - (.17 if c % 2 else 0)
            while y < .80:
                L = R.uniform(.32, .46); a, b = max(y, -.82), min(y + L, .82); y += L
                if b - a > .05 and z1 > tread(b - .02) - .03: stone((.10, b - a - .012, H - .012), (s * (W + .05 + R.uniform(-.010, .008)), (a + b) / 2, zc), R.choice(brick), R.choice((0, 0, 1)), .005, .012)
        # back wall: whole courses above the lintel, jambs beside the doorway
        if c in (2, 3) or z1 < -1.5: continue
        spans = [(-W, -.31), (-.31, .20), (.20, W)] if c % 2 else [(-W, -.12), (-.12, .36), (.36, W)]
        if c > 3: spans = [(-W, -.36), (.36, W)]
        for a, b in spans: stone((b - a - .012, .09, H - .012), ((a + b) / 2, .805 + R.uniform(-.006, .008), zc), R.choice(brick), R.choice((0, 1)), .005, .012)
    # lintel with the tavern's crossed bones, and the lamplit passage behind the doorway
    lz = -.022 - 3 * H; o = stone((1.44, .14, 2 * H - .014), (0, .785, lz), step[0], 1, .006, .018)
    for a in (-24, 24):
        f = [k.tube([(-.20, 0, 0), (-.10, 0, .004), (.10, 0, .004), (.20, 0, 0)], [.022, .017, .017, .022], 6)] + [k.ball(.026, (x, 0, z), 1) for x in (-.205, .205) for z in (-.020, .020)]; add(k.place(k.join(f, 'bones'), (0, .712 - (a > 0) * .016, lz), (0, a, 0)), bone, 60)
    for s in (-1, 1): add(k.box((.03, .15, .80), (s * .372, .915, -1.19), b=0), mortar)
    add(k.box((.80, .16, .03), (0, .915, -.798), b=0), mortar); add(k.box((.73, .02, .80), (0, .984, -1.20), b=0), door)
    # ------------------------------------------------ kerb: big sills round the hole, with a lower threshold worn down where people step over
    for s in (-1, 1):
        y = -1.0
        for i, L in enumerate((.47, .54, .45, .54) if s < 0 else (.52, .46, .55, .47)): stone((.285, L - .012, .17), (s * .855, y + L / 2, .065 + R.uniform(-.006, .006)), R.choice(kerb), 1, .007, .020, R.randint(0, 1)); y += L
    for a, b in ((-.71, -.20), (-.20, .27), (.27, .71)): stone((b - a - .012, .265, .17), ((a + b) / 2, .862, .065 + R.uniform(-.006, .006)), R.choice(kerb), 1, .007, .020, R.randint(0, 1))
    xs = [.705 - 1.41 * j / 8 for j in range(9)]; add(k.place(hew(k, R, k.prism([(-.705, -.24), (.705, -.24)] + [(x, .088 - .045 * math.exp(-(x / .32) ** 2)) for x in xs], .27, 0), 0, .004, .020), (0, -.862, 0)), kerb[0])
    # ------------------------------------------------ doors, built flat (hinge at x = 0, seen side up) and then laid over
    def leaf(flip):
        D = []; d = lambda o, m, c=32: D.append(k.part(o, m, None, 'Mesh_Stairwell', c))
        d(k.box((.79, 1.60, .030), (.395, 0, .012), b=.004, seg=1), plate[1])                                       # backing sheet; the plates overlap its joints
        for i, (x0, x1) in enumerate(((0, .27), (.27, .53), (.53, .79))):
            ys = (-.80, (-.13, .17, -.20)[(i + flip) % 3], .80)
            for j in (0, 1):
                y0, y1 = ys[j], ys[j + 1]; d(k.bevel(k.box((x1 - x0 - .007, y1 - y0 - .007, .022 + R.uniform(-.002, .003)), ((x0 + x1) / 2, (y0 + y1) / 2, .037), b=0), .006, 1), plate[(i + 2 * j + flip) % 3])
                n = max(2, round((y1 - y0) / .135))
                for x in (x0 + .024, x1 - .024):
                    for q in range(n):
                        y = y0 + .035 + (y1 - y0 - .07) * q / (n - 1)
                        if abs(abs(y) - .36) > .078 and abs(y) < .625 and not (abs(y) < .16 and x > .45): d(k.ball(.0125, (x, y, .049), 1, (1, 1, .65)), iron)
        for y in (-.70, .70): d(k.bevel(k.box((.76, .115, .030), (.40, y * .985, .060), b=0), .008, 1), plate[2])                              # stiffening bars across both ends
        d(k.box((.030, 1.63, .070), (.798, 0, .026), b=.006, seg=1), iron)
        for y in (-.36, .36):
            o = k.prism([(-.02, -.045), (.50, -.030), (.56, -.060), (.70, 0), (.56, .060), (.50, .030), (-.02, .045)], .016, .004, 1); d(k.place(o, (0, y, .057), (-90, 0, 0)), iron); d(k.cyl(.030, .17, (-.012, y - .085, .040), (-90, 0, 0), 10, b=.006, seg=1), iron)
            for x in (.09, .24, .39, .575): d(k.ball(.017, (x, y, .066), 1, (1, 1, .7)), iron)
            d(k.box((.085, .13, .018), (-.060, y, .012), b=.004, seg=1), iron)
        for y in (-.70, .70):
            for x in (.10, .30, .50, .70): d(k.ball(.015, (x, y * .985, .080), 1, (1, 1, .7)), iron)
        # the pull ring hangs from an iron boar's snout; face(u, v, h) puts its top towards the hinge
        def face(o, u, v, h=0.0): return k.place(k.place(o, (u, 0, v)), (.600, 0, .050 + h), (-90, 0, 90))
        half = [(.045, -.095), (.080, -.030), (.088, .030), (.125, .105), (.062, .078)]; mask = [(0, -.108)] + half + [(0, .088)] + [(-x, z) for x, z in half[::-1]]
        d(face(k.prism(mask, .022, .005, 1), 0, 0), iron); d(face(k.place(k.cyl(.043, .040, n=9, r2=.034, b=.005, seg=1), rot=(90, 0, 0)), 0, -.048), iron)
        for u in (-1, 1):
            d(face(k.box((.062, .024, .018), (0, -.012, 0), (0, u * 24, 0), .004, 1), u * .040, .034), iron); d(face(k.ball(.0105, (0, -.013, 0), 1), u * .043, .012), bone); d(face(k.cyl(.0085, .003, (0, -.0395, 0), (90, 0, 0), 6), u * .014, -.046), void)
            d(face(k.tube([(u * .036, -.012, -.078), (u * .066, -.024, -.082), (u * .088, -.032, -.055), (u * .092, -.036, -.015)], [.012, .012, .009, .002], 5), 0, 0), bone, 60)
        d(k.torus(.060, .0105, 16, 6, (.695, 0, .073), (0, 8, 0)), iron)
        return D
    for s, x, z, a, yaw in ((1, .862, .176, 13.2, 0), (-1, .858, .180, 8.0, 1.6)):
        for o in leaf(s < 0): k.place(o, (0, 0, 0), (0, a, yaw)); k.place(o, scale=(s, 1, 1)); P.append(k.place(o, (s * x, .02, z)))
    stone((.20, .26, .13), (-1.53, .10, .052), kerb[1], 2, .012, .016)                                              # a loose kerb stone props the left leaf
    # ------------------------------------------------ lantern on a bracket beside the doorway
    lx, ly, lz = LANTERN; add(k.tube([(lx, .775, lz + .20), (lx, .70, lz + .215), (lx, ly, lz + .200), (lx, ly, lz + .165)], .010, 5), iron); add(k.box((.05, .02, .12), (lx, .755, lz + .18), b=.004, seg=1), iron)
    add(k.cyl(.040, .105, (lx, ly, lz - .050), n=8), lamp); add(k.cyl(.060, .018, (lx, ly, lz - .072), n=8, b=.003, seg=1), iron); add(k.cyl(.066, .055, (lx, ly, lz + .055), n=8, r2=.020), iron); add(k.torus(.022, .006, 10, 5, (lx, ly, lz + .135), (90, 0, 0)), iron)
    for i in range(4): t = math.radians(45 + 90 * i); add(k.cyl(.0065, .115, (lx + .050 * math.cos(t), ly + .050 * math.sin(t), lz - .057), n=4), iron)
    k.finish('prop_cellar_stairwell', P, None, (), 2048, ['prop', 'stairs', 'exit', 'tavern'], {'Mesh_Stairwell': {'emissionIntensity': 1.6}}, {'floorCutout': {'min': [-.85, -.85], 'max': [.85, .85]}, 'pivot': 'floor_center'}, bevel_r=.007, ao_dist=.30, cav_dist=.03)

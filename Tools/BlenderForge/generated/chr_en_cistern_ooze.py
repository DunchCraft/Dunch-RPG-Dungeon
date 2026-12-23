"""Cistern Ooze: a chamfered jelly dome with drips and pseudopods, and the remains of its last meals adrift inside."""
import math, random
import numpy as np
from mathutils import Matrix, Vector

LOOSE = {  # contents: rest centre, rest tilt, tilt once the dead ooze has let them sink to the floor
    'skull': ((.13, -.24, .60), (8, -8, 24), (12, 80, 10)), 'ribs': ((-.18, .12, .50), (18, 24, -28), (80, 10, -20)), 'key': ((-.20, -.36, .36), (6, 52, 14), (-90, 0, 34)), 'dagger': ((.31, .16, .46), (14, -28, -30), (-90, 0, -48)),
    'coin_a': ((.02, -.46, .20), (62, 20, 0), (4, 6, 0)), 'coin_b': ((.24, -.36, .13), (24, -30, 40), (-5, 3, 40)), 'coin_c': ((-.36, -.12, .16), (75, 0, 50), (3, -6, 50))}


def jelly_mat(k):
    """Teal gel: deep at the foot, bright at crown and chamfers, with a faint inner light of its own."""
    x = k.Mat('jelly'); z = x.node('ShaderNodeSeparateXYZ'); x.nt.links.new(x.coords(), z.inputs[0]); n = x.noise(4.5, 5, .55); c = x.mix(x.ramp(z.outputs[2], [(.02, 0), (.95, 1)]), k.hexc('#0d7568'), k.hexc('#3ce4bc'))
    c = x.mix(x.ramp(n, [(.35, .45), (.65, 0)]), c, k.hexc('#0f7a74')); c = x.mix(x.math('MULTIPLY', x.edge(.03), .55), c, k.hexc('#b4ffe6')); x.ch['albedo'] = c
    x.ch['emit'] = x.mix(1.0, x.mix(n, k.hexc('#0b5a4c'), k.hexc('#1c9a78')), x.ramp(z.outputs[2], [(0, .75), (.7, .30), (1, .15)]), 'MULTIPLY'); x.ch['smooth'] = 1.0; x.ch['normal'] = x.bump(n, .12, .010); return x


def skull(k):
    """Skull in cranium-radius units, facing -Y: primitives fused by remeshing, then sockets, nose and temples carved out."""
    m = lambda pts: [(-x, y, z) for x, y, z in pts]; A = [k.ball(1, (0, .24, .26), 3, (.76, .94, .70)), k.ball(1, (0, -.24, .26), 3, (.64, .56, .50)), k.ball(1, (0, .22, -.22), 3, (.50, .62, .30)), k.ball(1, (0, -.58, -.52), 3, (.40, .33, .36)), k.tube([(.36, -.52, -.76), (.27, -.80, -.77), (0, -.90, -.78), (-.27, -.80, -.77), (-.36, -.52, -.76)], .10, 8)]   # last: gum ridge for the upper teeth
    A += [k.tube([(-.60, -.50, .06), (-.34, -.74, .16), (0, -.78, .10), (.34, -.74, .16), (.60, -.50, .06)], [.10, .13, .12, .13, .10], 8), k.tube([(0, -.74, .10), (0, -.92, -.14)], [.12, .075], 8)]
    for f in (lambda p: p, m): A += [k.tube(f([(.60, -.50, .06), (.64, -.50, -.24), (.52, -.62, -.42), (.30, -.72, -.62)]), [.10, .11, .15, .12], 8), k.tube(f([(.58, -.54, -.32), (.76, -.20, -.26), (.74, .14, -.16)]), [.10, .065, .08], 7)]
    o = k.join(A, 'skull'); k.remesh(o, .055); k.smooth(o, 3)
    cut = [k.ball(1, (s * .30, -.84, -.12), 3, (.245, .36, .225)) for s in (-1, 1)] + [k.ball(1, (s * 1.00, -.34, .10), 3, (.34, .34, .42)) for s in (-1, 1)] + [k.prism([(-.13, -.17), (0, -.12), (.13, -.17), (.05, .15), (-.05, .15)], .5, .02, 1, (0, -.98, -.36))]
    for c in cut: k.boolean(o, c)
    k.remesh(o, .045); k.smooth(o, 1); k.decimate(o, 1500 / k.tris(o))
    J = [(.66, .06, -.26), (.66, .02, -.62), (.60, -.10, -.94), (.40, -.52, -1.14), (.20, -.78, -1.20), (0, -.84, -1.22)]; r = [.09, .11, .14, .13, .14, .17]; jaw = k.tube(J + m(J[-2::-1]), r + r[-2::-1], 7)
    T = []
    for z, R, n, h in ((-.90, (.33, .34), 10, .15), (-1.04, (.33, .36), 10, .13)):
        for i in range(n): a = math.radians(-78 + 156 * i / (n - 1)); T.append(k.box((.085, .07, h), (R[0] * math.sin(a), -.58 - R[1] * math.cos(a), z), (0, 0, math.degrees(a)), .016, 1))
    pits = [k.ball(.19, (s * .29, -.52, -.12), 2) for s in (-1, 1)] + [k.ball(.12, (0, -.70, -.38), 2)]                      # black plugs deep in the openings
    return o, jaw, k.join(T, 'teeth'), k.join(pits, 'pits')


def build(k):
    R = random.Random(11); P = []; IN = []; jelly = jelly_mat(k); bone = k.bone('bone', '#d8c8a0', '#5a452c', 10, .5); ivory = k.bone('ivory', '#e8dcb8', '#6b5333', 12, .7); pit = k.metal('pit', '#0a0806', '#0a0806', '#050403', .1, 0.0)
    brass = k.metal('brass', '#c1903a', '#f6dc98', '#3a2409', .85, 1.0, 12); rust = k.metal('rust', '#55514b', '#8f8577', '#1d130c', .5, .9, 14, .008, '#7d3f1c'); grip = k.cloth('grip', '#46301f', '#1c120a'); gold = k.metal('gold', '#cfa13c', '#ffe9a6', '#4a3210', .85, 1.0, 16)

    def hold(b, items, s=1.0, pivot=(0, 0, 0)):
        """Bring one drifting object, modelled around its own pivot, to its rest place inside the jelly."""
        c, tilt = LOOSE[b][:2]
        for o, m, cr in items: k.place(o, [-v * s for v in pivot], (0, 0, 0), s); k.place(o, c, tilt); IN.append(k.part(o, m, b, 'Mesh_Inner', cr))

    # ---- contents
    o, jaw, teeth, pits = skull(k); hold('skull', [(o, bone, 70), (jaw, bone, 70), (teeth, ivory, 50), (pits, pit, 80)], .148, (0, .10, -.16))
    I = []
    for i in range(7):                                                                                                       # vertebrae carry a spinous process at the back
        z = .035 + i * .056; I += [(k.cyl(.024, .038, (0, .085 + .012 * math.sin(i * .5), z), (0, 0, i * 9), 8, b=.006, seg=1), bone, 50), (k.box((.014, .045, .020), (0, .118 + .012 * math.sin(i * .5), z + .010), (-24, 0, 0), .004, 1), bone, 50)]
    for i in range(6):
        a = .080 + .034 * math.sin(math.pi * (i + 1.4) / 7.5); z = .345 - i * .054
        for s in (-1, 1):
            end = {(1, 1): 95, (4, -1): 70, (3, 1): 130}.get((i, s), 158 - 7 * i); n = 9 if end > 120 else 6                  # a few ribs are snapped off
            I.append((k.tube([(s * a * math.sin(t), .086 * math.cos(t), z + .018 * math.sin(t) - .040 * (1 - math.cos(t))) for t in (math.radians(8 + (end - 8) * j / (n - 1)) for j in range(n))], [.013] * (n - 1) + [.007 if end < 120 else .012], 5), bone, 80))
    I.append((k.prism([(-.014, 0), (.014, 0), (.020, .10), (.018, .17), (-.018, .17), (-.020, .10)], .016, .005, 1, (0, -.082, .115), (-7, 0, 0)), bone, 50)); hold('ribs', I, 1.18, (0, .01, .19))
    I = [(k.torus(.043, .0115, 14, 6, (0, 0, .150), (90, 0, 0)), brass, 80), (k.cyl(.0115, .225, (0, 0, -.120), n=8), brass, 50)] + [(k.ball(.0185, (.052 * math.cos(a), 0, .150 + .052 * math.sin(a)), 2), brass, 80) for a in (0, math.pi / 2, math.pi)]
    I += [(k.torus(.013, .0075, 10, 5, (0, 0, z)), brass, 80) for z in (.092, .066)] + [(k.box((.058, .013, .020), (.033, 0, z), (0, 0, 0), .003, 1), brass, 50) for z in (-.105, -.062)] + [(k.box((.016, .013, .034), (.054, 0, -.098), (0, 0, 0), .003, 1), brass, 50)]; hold('key', I, 1.25)
    blade = k.tube([(0, 0, z) for z in (0, .05, .17, .235, .275)], [.027, .026, .021, .013, .001], 4); [setattr(v, 'co', (v.co.x, v.co.y * .28, v.co.z)) for v in blade.data.vertices]
    hold('dagger', [(blade, rust, 20), (k.box((.105, .022, .018), (0, 0, -.006), (0, 0, 0), .005, 1), brass, 50), (k.cyl(.0125, .080, (0, 0, -.092), n=8, r2=.0145), grip, 50), (k.ball(.020, (0, 0, -.104), 2), brass, 80)], 1.25, (0, 0, .08))
    for b in ('coin_a', 'coin_b', 'coin_c'): hold(b, [(k.cyl(.040, .009, (0, 0, -.0045), n=12, b=.003, seg=1), gold, 50), (k.lathe([(.024, .0045), (.021, .0068), (0, .0068)], 8), gold, 30)])

    # ---- jelly: blobs fused into one skin, rebuilt as big even quads that follow the lumps, then every edge chamfered so light and refraction catch on it
    pods = [(-90, .68, .26), (-52, .66, .19), (-18, .70, .20), (14, .66, .17), (48, .68, .21), (84, .70, .19), (118, .67, .20), (152, .70, .18), (188, .68, .21), (222, .66, .18)]; A = [k.ball(1, (0, .02, .40), 3, (.67, .64, .56)), k.ball(1, (.03, .05, .74), 3, (.48, .46, .45))]
    A += [k.ball(1, v, 3, s) for v, s in (((-.27, -.12, .80), (.28, .27, .25)), ((.30, .10, .78), (.27, .28, .24)), ((.05, -.32, .66), (.34, .27, .30)), ((-.16, .28, .74), (.28, .24, .28)))]
    for a, r, s in pods:
        c, q = math.cos(math.radians(a)), math.sin(math.radians(a)); A += [k.ball(1, (c * r, q * r, .05), 3, (s, s, .17)), k.tube([(c * .45, q * .45, .34), (c * .60, q * .60, .20), (c * (r + .06), q * (r + .06), .07)], [.22, .17, .09], 8)]
        b = math.radians(a + 17 + R.uniform(-4, 4)); z = R.uniform(.62, .80); e = R.uniform(.26, .40); rr = lambda h: .64 * math.sqrt(max(.05, 1 - ((h - .36) / .84) ** 2)) + .045       # drips run down between the pods
        A += [k.tube([(math.cos(b) * rr(h), math.sin(b) * rr(h), h) for h in (z, (z + e) / 2, e)], [.070, .052, .060], 8), k.ball(.080, (math.cos(b) * rr(e), math.sin(b) * rr(e), e), 2, (1, 1, 1.2))]
    A += [k.ball(r, v, 2) for v, r in (((-.36, -.32, .90), .10), ((.24, -.28, .97), .08), ((.47, -.26, .70), .09), ((-.50, .12, .78), .09), ((.36, .36, .82), .09))]           # blisters
    o = k.join(A, 'ooze'); k.remesh(o, .035); k.smooth(o, 7); k.select([o]); k.bpy.ops.object.quadriflow_remesh(use_mesh_symmetry=False, mode='FACES', target_faces=820, seed=3); k.smooth(o, 2); bm = k.bmesh.new(); bm.from_mesh(o.data); r = k.bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=(0, 0, .004), plane_no=(0, 0, 1), clear_inner=True)
    k.bmesh.ops.holes_fill(bm, edges=[e for e in r['geom_cut'] if isinstance(e, k.bmesh.types.BMEdge)]); bm.to_mesh(o.data); bm.free(); k.bevel(o, .024, 1, 4)
    bm = k.bmesh.new(); bm.from_mesh(o.data); isl = sorted(k.islands(bm), key=len); k.bmesh.ops.delete(bm, geom=[f for i in isl[:-1] for f in i], context='FACES'); bm.to_mesh(o.data); bm.free()          # trimming at the floor leaves paper-thin slivers of drip tips

    ss = lambda v, a, b: k.ease(v, a, b)

    def skin(c):
        """Crown follows `top`; the skirt is shared by direction (cos^2 shares; the front lobe is narrower so only it lashes out) and fades with height, so drips stay on the body; the front lobe hands over to `pod`."""
        up = ss(c.z, .38, 1.10); r = math.hypot(c.x, c.y); o = ss(r, .16, .80) * (1 - up) * (1 - .65 * ss(c.z, .16, .44)); u = c / r if r > 1e-6 else Vector(); q = {'front': max(0, -u.y) ** 5, 'back': max(0, u.y) ** 2, 'left': max(0, u.x) ** 2, 'right': max(0, -u.x) ** 2}
        w = {b: o * v for b, v in q.items()}; p = ss(-c.y, .50, .88); w['pod'] = w['front'] * p; w['front'] *= 1 - p; w['top'] = up; w['body'] = 1 - o - up; return w
    for _ in range(16):                                                                                                        # trapped bubbles; first in the mesh so they draw behind the skin
        a, h = R.uniform(0, 6.28), R.uniform(.14, .98); r = R.uniform(.30, .50) * math.sqrt(max(.1, 1 - (h / 1.12) ** 2)) * 1.05; P.append(k.part(k.weight(k.ball(R.uniform(.014, .036), (r * math.cos(a), r * math.sin(a), h), 2), skin), jelly, None, 'Mesh_Ooze', 80))
    P.append(k.part(k.weight(o, skin), jelly, None, 'Mesh_Ooze', 80))

    B = [('root', (0, 0, 0), (0, 0, .2), None), ('body', (0, 0, 0), (0, 0, .4), 'root'), ('top', (0, 0, .70), (0, 0, 1.1), 'body'), ('front', (0, -.32, .16), (.01, -.55, .18), 'body'), ('pod', (0, -.60, .14), (0, -.88, .14), 'front'),
         ('left', (.32, 0, .16), (.7, 0, .16), 'body'), ('right', (-.32, 0, .16), (-.7, 0, .16), 'body'), ('back', (0, .32, .16), (0, .7, .16), 'body')] + [(b, v[0], Vector(v[0]) + Vector((0, 0, .1)), 'root') for b, v in LOOSE.items()]
    arm = k.rig(B); SHAPE = {b: np.concatenate([[v.co - Vector(LOOSE[b][0]) for v in o.data.vertices] for o in IN if o.vertex_groups[0].name == b]) for b in LOOSE}; E = k.ease; W = k.wave; bump = lambda f, a, b: math.sin(math.pi * min(1, max(0, (f - a) / (b - a)))); parent = {b[0]: b[3] for b in B}

    def moved(p, bone):
        """Model-space deformation matrix of a bone in pose p."""
        if bone is None: return Matrix.Identity(4)
        l, q, s = p.basis(bone); M = arm.data.bones[bone].matrix_local; return moved(p, parent[bone]) @ M @ Matrix.LocRotScale(l, q, s) @ M.inverted()

    def carry(p, t, amp=1.0, settle=0.0, turns=1):
        """Contents hang on root (so they are never squashed) and ride where the jelly around them goes, plus a slow drift."""
        quat = lambda e: k.Euler([math.radians(v) for v in e]).to_quaternion()
        for i, (b, (c, tilt, flat)) in enumerate(LOOSE.items()):
            c = Vector(c); a = amp * (1 - settle); q = Vector((.022 * W(t, turns, i * .23), .018 * W(t, turns, .4 + i * .31), .030 * W(t, turns, .7 * i))) * a
            for j, w in skin(c).items(): q += (moved(p, j) @ c) * w
            M = quat([v * a for v in (9 * W(t, turns, i * .37), 8 * W(t, turns, .2 + i * .29), 12 * W(t, turns, .5 + i * .17))]) @ quat(tilt).slerp(quat(flat), settle) @ quat(tilt).inverted()
            floor = .010 - float((SHAPE[b] @ np.array(M.to_matrix())[2]).min()); q.z = max(floor, q.z + (floor - q.z) * settle); p.set(b, [math.degrees(v) for v in M.to_euler()], q - c)

    def squash(p, z, xy=None): xy = z ** -.5 if xy is None else xy; p.set('body', (0, 0, 0), (0, 0, 0), (xy, z, xy))

    def idle(p, t, f):
        squash(p, 1 + .045 * W(t, 2)); p.set('top', (3 * W(t, 1, .1), 4 * W(t, 1, .35), 0), (.030 * W(t, 1, .3), .025 * W(t), .030 * W(t, 2, -.12)))
        for b, d, ph in (('front', (0, -1), 0), ('left', (1, 0), .3), ('back', (0, 1), .55), ('right', (-1, 0), .8)): v = .022 * W(t, 2, ph - .2) - .010; p.set(b, (0, 0, 4 * W(t, 1, ph)), (d[0] * v, d[1] * v, 0))
        p.set('pod', (0, 0, 7 * W(t, 1, .2)), (0, -.020 * W(t, 2, .1), 0)); carry(p, t)

    def move(p, t, f):
        s = W(t); squash(p, 1 - .085 * s, 1 + .035 * s); p.set('front', (0, 0, 0), (0, -.07 * (.5 + .5 * W(t, 1, .06)), .015 + .015 * W(t, 1, -.25))); p.set('pod', (0, 0, 5 * W(t, 1, .5)), (0, -.10 * (.5 + .5 * W(t, 1, .10)), 0))
        p.set('top', (9 * W(t, 1, -.12), 3 * W(t, 1, .3), 0), (0, -.11 * W(t, 1, -.14), .03 * W(t, 1, .4))); p.set('back', (0, 0, 0), (0, -.10 * (.5 - .5 * W(t, 1, .12)), 0))
        for b, d in (('left', 1), ('right', -1)): p.set(b, (0, 0, 0), (d * .030 * W(t, 1, .2), -.06 * W(t, 1, -.05), 0))
        carry(p, t, .8)

    def slam(p, t, f):
        up = E(f, 0, 11) * (1 - E(f, 13, 17)); hit = E(f, 13, 17) * (1 - E(f, 22, 35)); jolt = bump(f, 17, 25) - .5 * bump(f, 25, 33); squash(p, 1 + .20 * up - .17 * hit - .06 * jolt, 1 - .07 * up + .035 * hit + .03 * jolt)
        p.set('top', (-16 * up + 20 * hit, 0, 0), (0, .16 * up - .26 * hit, .08 * up - .05 * hit)); p.set('front', (-46 * up, 0, 0), (0, -.06 * up - .24 * hit, .26 * up)); p.set('pod', (-38 * up + 6 * bump(f, 12, 17), 0, 0), (0, -.14 * up - .40 * hit, .10 * up), 1 + .28 * up + .34 * hit)
        p.set('back', (0, 0, 0), (0, -.10 * hit + .03 * up, 0)); [p.set(b, (0, 0, 0), (d * (-.05 * up + .03 * hit), -.05 * hit, 0)) for b, d in (('left', 1), ('right', -1))]; carry(p, t, .5)

    def death(p, t, f):
        swell, d = bump(f, 0, 11), E(f, 8, 27); rip = math.exp(-max(0, f - 25) / 5.0) * math.sin(max(0, f - 25) * .9) * (1 - E(f, 38, 45)); squash(p, 1 + .10 * swell - .675 * d + .022 * rip, 1 - .04 * swell - .10 * d - .010 * rip)
        p.set('top', (0, 6 * swell, 0), (.03 * swell, 0, -.05 * d), (1 + .16 * d, 1, 1 + .16 * d)); [p.set(b, (0, 0, 0), (x * .125 * d, y * .125 * d, 0)) for b, x, y in (('front', 0, -1), ('left', 1, 0), ('right', -1, 0), ('back', 0, 1))]; carry(p, t, .6, E(f, 8, 26))

    k.finish('chr_en_cistern_ooze', P + IN, arm, [k.clip(arm, 'idle', 90, idle, True), k.clip(arm, 'move', 40, move, True), k.clip(arm, 'attack_slam', 36, slam), k.clip(arm, 'death', 45, death)], 1024, ['enemy', 'ooze', 'translucent'],
             {'Mesh_Ooze': {'surface': 'transparent', 'alpha': .45, 'ior': 1.33, 'refraction': True, 'emissionIntensity': 2.0}, 'Mesh_Inner': {}}, {'archetype': 'cistern_ooze', 'sockets': {'fx': 'pod'}}, bevel_r=.0025, ao_dist=.10, cav_dist=.014, boost={'Mesh_Inner': 2.6})

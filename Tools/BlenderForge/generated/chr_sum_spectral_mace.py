"""Spiritual Weapon summon: a flanged cathedral war-mace with floating runic rings. Head up, hovering at chest height."""
import math


def build(k):
    gold = k.metal('gold', '#b98a3c', '#f3dba0', '#3a230c', .85, 1.0, 12); steel = k.metal('steel', '#8f8672', '#efe2bd', '#2b2114', .8, .95, 16)
    wrap = k.cloth('wrap', '#4a3320', '#1c120a', .15); aura = k.glow('aura', '#ffcf62', .95, '#fff1c0'); P = []
    add = lambda o, m, b='mace', c=35: P.append(k.part(o, m, b, crease=c)); Z = .62                       # Z = bottom of the pommel
    # haft: octagonal pommel, leather grip with a spiral cord, collared shaft
    add(k.lathe([(0, 0), (.030, .008), (.052, .035), (.052, .060), (.030, .088), (.022, .10)], 8, (0, 0, Z)), gold); add(k.ball(.020, (0, 0, Z - .012), 2), aura)
    add(k.lathe([(.022, .10), (.027, .13), (.029, .22), (.027, .33), (.022, .36)], 12, (0, 0, Z)), wrap)
    add(k.tube([(.029 * math.cos(a * .75), .029 * math.sin(a * .75), Z + .115 + a * .0062) for a in range(38)], .0055, 5), gold)
    add(k.lathe([(.022, .355), (.043, .362), (.046, .380), (.028, .395), (.021, .41), (.021, .70), (.030, .715), (.047, .728), (.050, .748), (.036, .765), (.036, .79)], 12, (0, 0, Z)), steel)
    for z in (.47, .59): add(k.torus(.024, .006, 12, 6, (0, 0, Z + z)), gold)
    # head: eight solid flanges, each pierced by one small lancet window, around a glowing reliquary core, crowned by a spire
    add(k.lathe([(.036, .78), (.052, .80), (.056, .82), (.044, .84), (.044, 1.06), (.056, 1.08), (.052, 1.10), (.030, 1.115), (.034, 1.135), (.020, 1.16), (.012, 1.22), (0, 1.30)], 16, (0, 0, Z)), steel); add(k.lathe([(.0455, .86), (.0475, .95), (.0455, 1.04)], 16, (0, 0, Z)), aura)
    out = [(.040, .800), (.085, .815), (.128, .865), (.150, .930), (.158, .950), (.150, .970), (.128, 1.035), (.085, 1.085), (.040, 1.100)]
    hole = [(.082, .912), (.103, .924), (.112, .950), (.103, .976), (.082, .988)]
    for i in range(8):
        f = k.prism(out, .026, 0); c = k.prism(hole, .06, 0); k.boolean(f, c); k.bevel(f, .004, 2); k.place(f, (0, 0, Z), (0, 0, i * 45)); add(f, gold if i % 2 else steel, c=28)
        a = math.radians(i * 45); add(k.ball(.012, (.158 * math.cos(a), .158 * math.sin(a), Z + .95), 1), gold)
    # rings: thin gold bands carrying raised runes, tilted against each other
    B = [('root', (0, 0, 0), (0, 0, .3), None), ('mace', (0, 0, Z + .5), (0, 0, Z + 1.2), 'root')]
    for r, (R, z, tilt, n) in enumerate(((.265, Z + .95, (14, 0, 0), 12), (.205, Z + .70, (-10, 12, 0), 9), (.155, Z + .42, (8, -14, 0), 7))):
        b = f'ring_{"abc"[r]}'; B.append((b, (0, 0, z), (0, 0, z + .15), 'mace')); g = [k.part(k.torus(R, .0045, 48, 6, squash=4.2), gold, b)]
        for i in range(n): a = i * 360 / n; g.append(k.part(k.place(k.rune(r * 31 + i, .044, .0085, .010), (R * math.sin(math.radians(a)), -R * math.cos(math.radians(a)), 0), (0, 0, a)), aura, b))
        for o in g: k.place(o, (0, 0, z), tilt)
        P += g
    arm = k.rig(B)

    def idle(p, t, f): p.set('mace', (3 * k.wave(t), 3 * k.wave(t, 1, .25), 0), (0, 0, .045 * k.wave(t))); p.set('ring_a', (0, 0, 360 * t)); p.set('ring_b', (0, 0, -360 * t), (0, 0, .015 * k.wave(t, 2))); p.set('ring_c', (0, 0, 720 * t))

    def strike(p, t, f):
        up, down, back = k.ease(t, 0, .34), k.ease(t, .36, .52), k.ease(t, .62, 1); a = -38 * up * (1 - down) + 112 * down * (1 - back)          # wind back, slam toward -Y, recover
        p.set('mace', (a, 0, 0), (0, (.10 * up - .62 * down) * (1 - back), (.22 * up - .34 * down) * (1 - back))); s = 1 + .35 * (down - k.ease(t, .52, .8))
        for b, d in (('ring_a', 360), ('ring_b', -360), ('ring_c', 720)): p.set(b, (0, 0, d * k.ease(t)), (0, 0, 0), s)
    k.finish('chr_sum_spectral_mace', P, arm, [k.clip(arm, 'idle_float', 90, idle, True), k.clip(arm, 'strike', 30, strike)], 1024, ['summon', 'floating'], {'Mesh_Body': {'emissionIntensity': 1.8}}, {'archetype': 'spiritual_weapon', 'sockets': {'fx': 'mace'}}, bevel_r=.0025, ao_dist=.12, cav_dist=.015)

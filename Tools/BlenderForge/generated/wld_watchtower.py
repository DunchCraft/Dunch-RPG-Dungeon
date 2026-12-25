"""A timber watchtower on a two by two tile footprint: splayed legs, a railed deck at four metres and a shingled cap."""
from wld_kit import Site


def build(k):
    s = Site(k, 37)
    legs = [(sx, sy) for sx in (-1, 1) for sy in (-1, 1)]
    for sx, sy in legs:
        s.beam_between((sx * 1.62, sy * 1.62, 0), (sx * 1.22, sy * 1.22, 4.1), .24, s.log)
        s.box((.46, .46, .2), (sx * 1.62, sy * 1.62, .08), s.stone, b=.05)
    for a, b in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
        at = lambda c, z: (c[0] * (1.62 - .4 * z / 4.1), c[1] * (1.62 - .4 * z / 4.1), z)
        if not (a[1] == -1 and b[1] == -1):
            s.beam_between(at(a, .5), at(b, 2.5), .1, s.beam); s.beam_between(at(b, .5), at(a, 2.5), .1, s.beam)
        s.beam_between(at(a, 2.65), at(b, 2.65), .14, s.beam); s.beam_between(at(a, 4.0), at(b, 4.0), .16, s.beam)
    for i in range(13): s.box((2.9 / 13 - .015, 2.9, .08), (-1.45 + (i + .5) * 2.9 / 13, 0, 4.14 + s.R.uniform(-.008, .008)), s.plank, b=.012)
    for a, b in (((-1.38, -1.38), (1.38, -1.38)), ((1.38, -1.38), (1.38, 1.38)), ((1.38, 1.38), (-1.38, 1.38)), ((-1.38, 1.38), (-1.38, -1.38))):
        for z in (4.62, 5.0): s.beam_between((a[0], a[1], z), (b[0], b[1], z), .09, s.beam)
        for t in (.25, .5, .75): s.box((.08, .08, .82), (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, 4.58), s.log)
    for sx, sy in legs: s.box((.16, .16, 2.0), (sx * 1.36, sy * 1.36, 5.15), s.log)
    s.add(k.place(k.cyl(2.28, 1.25, n=4, r2=.06), (0, 0, 6.1), (0, 0, 45)), s.shingle[0])
    for i in range(1, 5):
        r = 2.28 * (1 - i / 5.4)
        s.add(k.place(k.cyl(r + .045, .07, n=4, r2=r), (0, 0, 6.1 + 1.25 * i / 5.4), (0, 0, 45)), s.shingle[i % 3])
    s.add(k.ball(.11, (0, 0, 7.4), 2), s.iron)
    for x in (-.24, .24): s.beam_between((x, -2.02, 0), (x, -1.4, 4.2), .08, s.beam)
    for i in range(1, 14):
        t = i / 14; s.box((.56, .06, .05), (0, -2.02 + .62 * t, 4.2 * t), s.plank, b=.008)
    s.finish('wld_watchtower', ['tower', 'camp'], 2048)

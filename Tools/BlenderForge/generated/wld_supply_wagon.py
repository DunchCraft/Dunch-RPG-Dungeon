"""A covered supply wagon two tiles long: plank bed, spoked wheels, canvas tilt and a resting pole."""
import math
from wld_kit import Site


def build(k):
    s = Site(k, 83)
    canvas = k.cloth('canvas', '#c0ad86', '#77664a', .08)
    for i in range(5): s.box((2.7, .26, .07), (0, -.56 + i * .28, .86), s.plank, b=.012)
    for y in (-.72, .72):
        for z in (1.02, 1.26): s.box((2.75, .07, .2), (0, y, z + s.R.uniform(-.01, .01)), s.plank, b=.012)
        for x in (-1.32, -.44, .44, 1.32): s.box((.08, .1, .62), (x, y * 1.04, 1.12), s.beam)
    for x in (-1.34, 1.34): s.box((.07, 1.45, .42), (x, 0, 1.13), s.plank, b=.012)
    for x in (-.95, .95):
        s.add(k.cyl(.06, 1.9, (x, .95, .56), (90, 0, 0), 8), s.beam)
        for y in (-.89, .89):
            s.add(k.torus(.52, .055, 20, 6, (x, y, .56), (90, 0, 0), 1.3), s.beam)
            s.add(k.torus(.575, .02, 20, 5, (x, y, .56), (90, 0, 0), 2.2), s.iron)
            s.add(k.cyl(.11, .2, (x, y + .1, .56), (90, 0, 0), 10), s.iron)
            for j in range(8):
                a = j * math.pi / 4
                s.beam_between((x, y, .56), (x + .5 * math.cos(a), y, .56 + .5 * math.sin(a)), .055, s.cut)
    arc = [(-.74 * math.cos(math.pi * i / 10), .9 * math.sin(math.pi * i / 10)) for i in range(11)]
    for x in (-1.25, -.42, .42, 1.25):
        s.add(k.tube([(x, y, 1.36 + z) for y, z in arc], .03, 6), s.beam)
    for i in range(10):
        (y0, z0), (y1, z1) = arc[i], arc[i + 1]
        s.box((2.55 + s.R.uniform(-.03, .03), math.hypot(y1 - y0, z1 - z0) * 1.08, .035), (0, (y0 + y1) / 2 * 1.02, 1.36 + (z0 + z1) / 2 * 1.02), canvas, (math.degrees(math.atan2(z1 - z0, y1 - y0)), 0, 0), .008)
    s.beam_between((1.35, 0, .7), (2.0, 0, .1), .1, s.beam)
    s.box((.5, .4, .34), (-1.05, .1, 1.08), s.cut); s.add(k.ball(.22, (-.55, -.2, 1.06), 2, (1, 1, .8)), s.rope)
    s.finish('wld_supply_wagon', ['wagon', 'blocks_los', 'cover_full'], 2048)

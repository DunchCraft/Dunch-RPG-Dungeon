"""A stone guild hall on four by three tiles: tall coursed walls, buttresses, a broad door and a slate roof."""
from wld_kit import Site


def build(k):
    s = Site(k, 67)
    w, d = 7.2, 5.0
    s.stone_course(w + .2, d + .2, .35, 0, .8, .35, .4)
    s.stone_course(w, d, 3.1, .35, .66, .31, .36)
    for x in (-w / 2 + .2, -1.25, 1.25, w / 2 - .2):
        for y in (-d / 2 - .12, d / 2 + .12):
            for i, (h, depth) in enumerate(((1.6, .5), (1.2, .36))):
                s.box((.44, depth, h), (x, y - (.02 if y < 0 else -.02) * i, .35 + (0 if i == 0 else 1.6) + h / 2), s.stone, b=.06)
    s.door(0, -d / 2 - .05, 1.5, 2.25, .1)
    for i in range(7):
        import math
        a = math.pi * i / 6
        s.box((.3, .24, .24), (-.95 * math.cos(a), -d / 2 - .08, 2.55 + .55 * math.sin(a)), s.stone, (0, math.degrees(a) - 90, 0), .04)
    for x in (-2.3, 2.3): s.window(x, -d / 2 - .06, 2.2, .66, 1.15, shutters=False)
    for x in (-2.3, 0, 2.3): s.window(x, d / 2 + .06, 2.2, .66, 1.15, 1, False)
    s.box((w + .25, d + .25, .2), (0, 0, 3.52), s.stone, b=.05)
    s.gable_roof(w, d, 3.6, 2.0, s.slate, .3, 9)
    for i in range(3): s.box((2.3 - i * .35, .35, .12), (0, -d / 2 - .5 + i * .14, .06 + i * .1), s.stone, b=.03)
    s.finish('wld_stone_hall', ['building', 'blocks_los', 'cover_full'], 2048)

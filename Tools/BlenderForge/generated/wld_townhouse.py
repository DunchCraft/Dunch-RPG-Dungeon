"""A two storey town house on four by three tiles: stone ground floor, jettied timber floor above, slate roof and a hung sign."""
from wld_kit import Site


def build(k):
    s = Site(k, 53)
    w, d = 7.4, 5.2
    s.stone_course(w, d, 2.5, 0, .62, .31, .34)
    s.door(-1.9, -d / 2 - .04, 1.15, 2.05)
    for x in (.55, 2.35): s.window(x, -d / 2 - .04, 1.45, .8, .85)
    for x in (-2.0, 0, 2.0): s.window(x, d / 2 + .04, 1.45, .7, .8, 1)
    for i in range(8): s.box((.18, .34, .2), (-w / 2 + .25 + i * (w - .5) / 7, -d / 2 - .1, 2.56), s.beam)
    s.box((w + .3, d + .35, .16), (0, -.02, 2.7), s.beam)
    s.timber_frame(w + .2, d + .25, 2.1, 2.78)
    for x in (-2.4, -.8, .8, 2.4): s.window(x, -(d + .25) / 2 - .02, 3.85, .72, .85)
    for x in (-1.6, 1.6): s.window(x, (d + .25) / 2 + .02, 3.85, .72, .85, 1)
    s.gable_roof(w + .2, d + .25, 4.88, 1.9, s.slate, .35, 9)
    s.beam_between((-.65, -d / 2, 2.35), (-.65, -d / 2 - .75, 2.35), .08, s.iron)
    for x in (-.2, .2): s.box((.02, .02, .2), (-.65, -d / 2 - .55 + x, 2.24), s.iron, b=0)
    s.box((.07, .62, .48), (-.65, -d / 2 - .55, 1.9), s.cut, b=.02)
    for x in (-.69, -.61): s.add(k.torus(.13, .028, 14, 6, (x, -d / 2 - .55, 1.9), (0, 90, 0)), s.iron)
    s.box((1.5, .55, .14), (-1.9, -d / 2 - .34, .06), s.stone, b=.04)
    s.finish('wld_townhouse', ['building', 'blocks_los', 'cover_full'], 2048)

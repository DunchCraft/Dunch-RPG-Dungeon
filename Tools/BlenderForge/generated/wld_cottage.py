"""A village cottage on three by two tiles: fieldstone footing, timber frame and plaster, shingled gable and a chimney."""
from wld_kit import Site


def build(k):
    s = Site(k, 41)
    w, d = 5.5, 3.5
    s.stone_course(w + .1, d + .1, .5, 0, .55, .25, .26)
    s.timber_frame(w, d, 2.0, .5)
    s.door(-.9, -d / 2 - .02, .95, 1.78, .1)
    s.window(1.15, -d / 2 - .02, 1.55); s.window(-.2, d / 2 + .02, 1.55, face=1); s.window(1.7, d / 2 + .02, 1.55, face=1)
    s.gable_roof(w, d, 2.5, 1.55, s.shingle, .3, 8)
    for i in range(9):
        z = .2 + i * .46
        s.box((.62 + (.03 if i % 2 else 0), .52, .43), (w / 2 + .12, .5, z), s.stone, b=.05)
    s.box((.76, .66, .14), (w / 2 + .12, .5, 4.4), s.dark, b=.03)
    s.box((1.25, .5, .14), (-.9, -d / 2 - .32, .06), s.stone, b=.04)
    s.finish('wld_cottage', ['building', 'blocks_los', 'cover_full'], 2048)

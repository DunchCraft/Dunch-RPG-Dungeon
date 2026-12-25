"""A camp gate two tiles wide: tall posts, a lintel with a skull, and both leaves standing open."""
from wld_kit import Site


def build(k):
    s = Site(k, 23)
    for side in (-1, 1):
        s.log_post(side * 1.82, 0, 3.35, .21)
        s.log_post(side * 1.5, .02, 2.45, .14)
        s.beam_between((side * 1.82, 0, 2.5), (side * 1.25, 0, 3.0), .12, s.beam)
        # the leaf swung back against the inside of the wall
        x = side * 1.6
        for i in range(6): s.box((.09, .2, 2.3 - s.R.uniform(0, .12)), (x, .2 + i * .21, 1.2 - s.R.uniform(0, .02)), s.plank, b=.012)
        for z in (.55, 1.85): s.box((.14, 1.24, .12), (x - side * .03, .72, z), s.beam)
        for z in (.55, 1.85): s.box((.15, .3, .07), (x - side * .035, .22, z), s.iron, b=.008)
    s.beam_between((-2.0, 0, 3.05), (2.0, 0, 3.05), .24, s.beam)
    for x in (-1.82, 1.82): s.add(k.torus(.23, .035, 12, 5, (x, 0, 3.05), (0, 0, 0), 1.5), s.rope)
    bone = k.bone('skull', '#cdbb95', '#6a4f33')
    s.add(k.ball(.17, (0, -.17, 3.06), 2, (1, .85, 1.05)), bone); s.add(k.box((.18, .12, .1), (0, -.22, 2.9), (0, 0, 0), .02, 1), bone)
    for x in (-.065, .065): s.add(k.ball(.045, (x, -.305, 3.07), 1), s.dark)
    for side in (-1, 1): s.add(k.tube([(side * .1, -.16, 3.17), (side * .32, -.17, 3.27), (side * .42, -.18, 3.5)], [.05, .035, .006], 6), bone)
    s.finish('wld_palisade_gate', ['palisade', 'gate'])

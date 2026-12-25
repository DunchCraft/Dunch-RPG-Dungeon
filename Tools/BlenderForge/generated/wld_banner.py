"""A camp war banner: a tall pole on a cairn with a torn pennon."""
from wld_kit import Site


def build(k):
    s = Site(k, 97)
    red = k.cloth('banner', '#6e1c1c', '#2a0809'); mark = k.cloth('mark', '#c3a25c', '#6a5226', .25)
    for i in range(7):
        s.add(k.displace(k.ball(s.R.uniform(.13, .21), (s.R.uniform(-.22, .22), s.R.uniform(-.22, .22), .08), 1, (1.1, 1, .75)), .04, 7, i, 1), s.stone)
    s.add(k.cyl(.055, 3.35, n=8, r2=.045), s.log)
    s.box((1.02, .07, .07), (0, -.06, 3.12), s.beam)
    s.add(k.prism([(-.44, 3.08), (-.44, 1.55), (-.24, 1.8), (-.05, 1.45), (.16, 1.78), (.3, 1.62), (.44, 1.9), (.44, 3.08)], .035, .006, loc=(0, -.1, 0)), red)
    s.add(k.torus(.2, .035, 18, 5, (0, -.125, 2.42), (90, 0, 0), .5), mark); s.box((.07, .03, .56), (0, -.125, 2.42), mark, b=.006)
    s.add(k.cyl(.07, .24, (0, 0, 3.34), (0, 0, 45), 4, .004), s.iron)
    s.finish('wld_banner', ['banner', 'camp', 'deco'])

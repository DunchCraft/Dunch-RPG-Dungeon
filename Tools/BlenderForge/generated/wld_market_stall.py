"""A market stall two tiles wide: plank counter, striped awning and goods laid out."""
from wld_kit import Site


def build(k):
    s = Site(k, 71)
    red = k.cloth('red', '#8a2622', '#3a0e0c'); cream = k.cloth('cream', '#cbbd97', '#7a6c4a')
    for x in (-1.7, 1.7):
        for y, h in ((-.62, 2.05), (.68, 2.45)): s.box((.11, .11, h), (x, y, h / 2), s.log)
    for i in range(10):
        x = -1.85 + (i + .5) * .37
        s.box((.355, 1.72, .045), (x, 0, 2.27 + s.R.uniform(-.006, .006)), red if i % 2 else cream, (16.5, 0, 0), .006)
        s.box((.32, .04, .2), (x, -.82, 1.92), red if i % 2 else cream, (0, 0, 0), .008)
    for i in range(5): s.box((3.5, .15, .06), (0, -.55 + i * .16, .98), s.plank, b=.012)
    for z in (.3, .58, .82): s.box((3.45, .05, .2), (0, -.62, z), s.plank, b=.012)
    for x in (-1.7, 1.7): s.box((.07, .8, .1), (x, -.22, .9), s.beam)
    apple = k.cloth('apple', '#9b3a22', '#47150b', .5); loaf = k.wood('bread', '#b9813f', '#6d4019', axis=0, scale=18); pot = k.stone('clay', '#8a5434', '#4a2a19', '#b97a52', 9, cracks=False)
    for cx, mat in ((-1.15, apple), (1.2, apple)):
        s.box((.72, .5, .14), (cx, -.22, 1.08), s.beam)
        for i in range(14): s.add(k.ball(.07, (cx + s.R.uniform(-.27, .27), -.22 + s.R.uniform(-.17, .17), 1.18 + s.R.uniform(0, .07)), 1), mat)
    for i in range(3): s.add(k.ball(.13, (-.4 + i * .3, -.2 + .08 * (i % 2), 1.08), 2, (1, .65, .6)), loaf)
    for x, r in ((.45, .14), (.72, .1)): s.add(k.lathe([(0, 0), (r * .7, 0), (r, r * .9), (r * .55, r * 1.7), (r * .65, r * 2), (0, r * 2)], 12, (x, -.05, 1.01)), pot)
    s.finish('wld_market_stall', ['market', 'cover_half'])

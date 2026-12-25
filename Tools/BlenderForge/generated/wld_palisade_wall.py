"""One tile of palisade: sharpened logs lashed to two rails. Runs side by side make a wall."""
from wld_kit import Site


def build(k):
    s = Site(k, 11)
    for i in range(7):
        s.log_post(-1.0 + (i + .5) * 2 / 7, s.R.uniform(-.025, .025), s.R.uniform(2.3, 2.62), .143)
    for z in (.72, 1.9):
        s.beam_between((-1.0, .19, z), (1.0, .19, z + s.R.uniform(-.03, .03)), .13, s.beam)
        for i in (1, 3, 5):
            x = -1.0 + (i + .5) * 2 / 7
            s.add(k.torus(.165, .022, 10, 5, (x, .02, z), (0, 0, 0), 1.6), s.rope)
    s.finish('wld_palisade_wall', ['palisade', 'blocks_los', 'cover_full'])

"""Track B: bespoke modelled, rigged and baked assets that replace the TypeScript game's procedural kitbashes.

  blender --background --factory-startup --python forge_generated.py -- [--only id,id] [--shard i/n]
Each generated/<asset_id>.py exposes build(k), where k is forge_kit.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import forge_kit as k
import importlib.util, traceback, time

IDS = ['chr_en_treasure_mimic', 'chr_en_cistern_ooze', 'chr_en_blade_swarm', 'chr_en_gloom_wisp', 'chr_sum_spectral_mace', 'prop_waygate_act2', 'prop_soul_brazier', 'prop_cellar_stairwell', 'ui_tabletop_d20',
       'wld_palisade_wall', 'wld_palisade_gate', 'wld_watchtower', 'wld_cottage', 'wld_townhouse', 'wld_stone_hall', 'wld_market_stall', 'wld_supply_wagon', 'wld_banner']


def main():
    o = k.args(); ids = o['only'].split(',') if 'only' in o else IDS; bad = 0; ids = k.shard(ids, o.get('shard'))
    for i in ids:
        t = time.time(); k.reset(); k.REG.clear()
        try:
            s = importlib.util.spec_from_file_location(i, os.path.join(k.HERE, 'generated', i + '.py')); m = importlib.util.module_from_spec(s); s.loader.exec_module(m); m.build(k); k.log('ok', i, f'{time.time() - t:.1f}s')
        except Exception: bad += 1; k.log('FAIL', i); traceback.print_exc()
    k.log(f'done {len(ids) - bad}/{len(ids)}')
    if bad: sys.exit(1)


main()

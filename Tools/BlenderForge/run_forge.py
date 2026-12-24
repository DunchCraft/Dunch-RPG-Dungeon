"""One entry point for the whole forge. Plain Python 3 (no Blender needed to start it).

  python Tools/BlenderForge/run_forge.py all                    sync, build, catalog, sheet, verify
  python Tools/BlenderForge/run_forge.py build [--jobs 4] [--missing] [--cats arch,props] [--only id,id]
  python Tools/BlenderForge/run_forge.py sync | catalog | sheet | verify

The vault is only ever read: `sync` copies what the forge needs into Library/AetherfallForgeCache/vault.
"""
import argparse, glob, json, os, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(os.path.dirname(HERE)); CACHE = os.path.join(ROOT, 'Library', 'AetherfallForgeCache'); LOGS = os.path.join(CACHE, 'logs'); FRAG = os.path.join(CACHE, 'catalog')
VAULT = os.environ.get('AETHERFALL_VAULT', r'G:\My Drive\Dunch Website\Assets for Claude\Assets for Claude')
BLENDER = os.environ.get('BLENDER', r'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe')
CATALOG = os.path.join(ROOT, 'Assets', '_Aetherfall', 'Art', 'asset-catalog.json')
MESHY = {'chr_npc_death_knight': 'chars', 'w_death_knight_runeblade': 'weapons'}    # written by meshy_char.py, kept when the catalog is remade
SYNC = [('Animations', 'Animations')] + [(os.path.join('Assets', p), os.path.join('Assets', p)) for p in ('Fantastic Dungeon Pack', 'Fantastic Interior Pack', 'PolysplitGames', 'Story Wildlands Bundle')]


def blender(script, *a, log):
    os.makedirs(LOGS, exist_ok=True); f = open(os.path.join(LOGS, log + '.log'), 'w', encoding='utf-8')
    return subprocess.Popen([BLENDER, '--background', '--factory-startup', '--python', os.path.join(HERE, script), '--', *a], stdout=f, stderr=subprocess.STDOUT)


def wait(procs):
    """Wait for named processes, then print each worker's failures. Returns the number of failed workers."""
    bad = 0
    for name, p in procs:
        code = p.wait(); txt = open(os.path.join(LOGS, name + '.log'), encoding='utf-8', errors='replace').read(); fails = [l for l in txt.splitlines() if l.startswith('[forge] FAIL') or l.startswith('Error:') or 'Traceback' in l]
        done = [l for l in txt.splitlines() if l.startswith('[forge] done')]; ok = code == 0 and bool(done) and not fails; bad += not ok
        print(f'{name}: {done[-1][8:] if done else "no summary"}' + ('' if ok else f'  <-- exit {code}, see {os.path.join(LOGS, name + ".log")}'), *fails[:12], sep='\n  ' if fails else ' ', flush=True)
    return bad


def sync():
    """Mirror the needed vault folders into the cache. robocopy exit codes below 8 mean success."""
    for src, dst in [(os.path.join(VAULT, s), d) for s, d in SYNC]:
        if not os.path.isdir(src): sys.exit(f'missing source folder: {src}')
        r = subprocess.run(['robocopy', src, os.path.join(CACHE, 'vault', dst), '/E', '/MT:16', '/R:2', '/W:2', '/NFL', '/NDL', '/NJH', '/NJS', '/NP'], stdout=subprocess.DEVNULL)
        if r.returncode >= 8: sys.exit(f'robocopy failed for {src}: {r.returncode}')
        print('synced', src)
    return 0


def expected():
    out = subprocess.run([BLENDER, '--background', '--factory-startup', '--python', os.path.join(HERE, 'remaster_packs.py'), '--', '--list'], capture_output=True, text=True).stdout
    a = [tuple(l.split()) for l in out.splitlines() if l.split() and l.split()[0] in ('shared', 'arch', 'props', 'wild', 'chars', 'weapons', 'headwear', 'anims') and len(l.split()) == 2]
    return a, sorted(os.path.splitext(os.path.basename(f))[0] for f in glob.glob(os.path.join(HERE, 'generated', '*.py')))


def build(o):
    a, g = expected(); todo = [i for c, i in a if (not o.cats or c in o.cats.split(','))]; gen = g if not o.cats or 'generated' in o.cats.split(',') else []
    if o.only: s = set(o.only.split(',')); todo = [i for i in todo if i in s]; gen = [i for i in gen if i in s]
    if o.missing: have = {os.path.splitext(f)[0] for f in os.listdir(FRAG)}; todo = [i for i in todo if i not in have]; gen = [i for i in gen if i not in have]
    heavy = lambda i: 0 if i.startswith(('chr_', 'dng_', 'wld_')) else 1; todo.sort(key=lambda i: (heavy(i), i)); t = time.time(); n = max(1, o.jobs); procs = []
    for k in range(n):
        ids = todo[k::n]
        if ids: procs.append((f'remaster_{k}', blender('remaster_packs.py', '--only', ','.join(ids), log=f'remaster_{k}')))
    bad = wait(procs)
    bad += wait([(f'generated_{k}', blender('forge_generated.py', '--only', ','.join(gen[k::n]), log=f'generated_{k}')) for k in range(n) if gen[k::n]])
    print(f'built {len(todo)} remastered + {len(gen)} generated in {time.time() - t:.0f}s, {bad} failed workers'); return bad


def catalog():
    """Merge the per-asset fragments into one sorted file. Only ids the current recipes know are allowed in."""
    a, g = expected(); known = {i: c for c, i in a}; known.update({i: 'generated' for i in g}); known.update(MESHY); cfg = json.load(open(os.path.join(HERE, 'curated-remaster.json'), encoding='utf-8')); items = {}; missing = []
    for i in sorted(known):
        p = os.path.join(FRAG, i + '.json')
        if os.path.exists(p): f = json.load(open(p, encoding='utf-8')); f.pop('id', None); f['category'] = known[i]; items[i] = f
        else: missing.append(i)
    arch = cfg['archetypes']; refs = [(k, v.get('asset')) for k, v in arch.items() if isinstance(v, dict)] + [(k, x) for k, v in arch.items() if isinstance(v, dict) for x in (v.get('gear') or {}).values()]
    dangling = [r for r in refs if r[1] and r[1] not in items] + [(i, m) for i, f in items.items() if f.get('kind') == 'static' for m in f.get('materials', []) if isinstance(m, str) and m not in items] + [(i, w) for i, f in items.items() for w in (f.get('gear') or {}).values() if w not in items]
    if wait([('grips', blender('grips.py', log='grips'))]): return 1
    counts = {}
    for f in items.values(): counts[f['category']] = counts.get(f['category'], 0) + 1
    data = {'version': 1, 'conventions': {'units': 'metres', 'tileSize': 2.0, 'forward': '+Z', 'up': '+Y', 'maskMap': 'R metallic, G occlusion, B cavity, A smoothness', 'metallicMax': 0.65, 'smoothnessRange': [0.18, 0.48], 'normalMap': 'OpenGL (+Y)'},
            'counts': dict(sorted(counts.items())), 'grips': json.load(open(os.path.join(CACHE, 'grips.json'), encoding='utf-8')), 'archetypes': arch, 'assets': items}
    os.makedirs(os.path.dirname(CATALOG), exist_ok=True)
    with open(CATALOG, 'w', encoding='utf-8', newline='\n') as f: json.dump(data, f, indent=1, sort_keys=False); f.write('\n')
    print('catalog', len(items), 'assets', data['counts'], '| missing', missing, '| dangling', dangling); return len(missing) + len(dangling)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); p.add_argument('step', choices=['all', 'sync', 'build', 'catalog', 'sheet', 'verify']); p.add_argument('--jobs', type=int, default=4); p.add_argument('--missing', action='store_true'); p.add_argument('--cats'); p.add_argument('--only'); o = p.parse_args(); bad = 0
    if o.step in ('all', 'sync'): bad += sync()
    if o.step in ('all', 'build'): bad += build(o)
    if o.step in ('all', 'catalog'): bad += catalog()
    if o.step in ('all', 'sheet'): n = max(1, o.jobs); bad += wait([(f'sheet_{k}', blender('render_catalog.py', '--shard', f'{k}/{n}', log=f'sheet_{k}')) for k in range(n)]) + subprocess.run([sys.executable, os.path.join(HERE, 'compose_sheet.py')]).returncode
    if o.step in ('all', 'verify'): bad += wait([(f'verify_{k}', blender('verify_outputs.py', '--shard', f'{k}/{o.jobs}', log=f'verify_{k}')) for k in range(o.jobs)])
    sys.exit(1 if bad else 0)


if __name__ == '__main__': main()

"""walks.json for the perf evidence: one entry per walk run in temp/perf-raw (run dir/high)."""
import csv, json, os, re, sys
R = os.path.dirname(os.path.abspath(__file__))
def run(name, label):
    d = os.path.join(R, name, 'high')
    fr = list(csv.DictReader(open(os.path.join(d, 'walk-frames.csv'))))
    res = json.load(open(os.path.join(d, 'results.json')))
    log = open(os.path.join(R, name + '.log'), encoding='utf-8', errors='replace').read()
    gov = re.search(r'CPU governor: job tree capped at (.*?); node (\w+)', log)
    host = re.search(r'ran on (\S+) \(([^)]+)\)', log)
    for extra in (name + '-high.keeper.log', name + '-high.keeper2.log'):
        if os.path.exists(os.path.join(R, extra)): log += open(os.path.join(R, extra), encoding='utf-8', errors='replace').read()
    pl = re.search(r'player \d+: (\S+ 0x[0-9A-F]+)(?: -> (\S+ 0x[0-9A-F]+))?', log)
    slots = sorted(set(m for m in re.findall(r'slots held: \[([^\]]*)\]', log) if m))
    ms = sorted(float(r['frame_ms']) for r in fr)
    n = len(ms)
    q = lambda p: round(ms[min(n - 1, int(p * n))], 2)
    loads = [i for i, r in enumerate(fr) if int(r['tile_loads']) > 0]
    tiles = [{'x': round(float(fr[i]['x'])), 'maxMs': round(max(float(fr[k]['frame_ms']) for k in range(max(0, i - 2), min(n, i + 6))), 1)} for i in loads]
    notes = res.get('routeNotes', {})
    num = lambda k: float(notes[k]) if k in notes else None
    cpuf = os.path.join(d, 'walk-cpu.csv'); others = None
    if os.path.exists(cpuf):
        o = sorted(float(c['system_pct']) - float(c['process_pct']) for c in csv.DictReader(open(cpuf)))
        if o: others = {'mean': round(sum(o) / len(o), 1), 'p90': round(o[int(0.9 * len(o))], 1), 'max': round(o[-1], 1)}
    slow = [{'x': round(float(r['x'])), 'ms': round(float(r['frame_ms']), 1), 'worst': r.get('worst_system', ''), 'worstMs': float(r.get('worst_system_ms') or 0)} for r in fr if float(r['frame_ms']) > 20]
    return {
        'run': name, 'label': label, 'machine': host.group(1) if host else None, 'gpu': host.group(2) if host else None,
        'commit': res['build']['info']['commit'][:7], 'development': res['build']['development'],
        'cpuCap': gov.group(1) if gov else None, 'priority': gov.group(2) if gov else None,
        'jobWorkers': notes.get('jobWorkersActive'),
        'playerAsStarted': pl.group(1) if pl else None, 'playerDuringWalk': (pl.group(2) or pl.group(1)) if pl else None,
        'slotsHeldDuringRun': slots if pl else None,
        'frames': n, 'p50': q(0.5), 'p95': q(0.95), 'p99': q(0.99), 'max': round(ms[-1], 2),
        'over10': sum(1 for x in ms if x > 10), 'over20': sum(1 for x in ms if x > 20), 'over33': sum(1 for x in ms if x > 33.3),
        'cpuSystemMeanPct': num('walk.cpuSystemMeanPct'), 'cpuSystemMaxPct': num('walk.cpuSystemMaxPct'),
        'cpuProcessMeanPct': num('walk.cpuProcessMeanPct'), 'cpuProcessMaxPct': num('walk.cpuProcessMaxPct'),
        'cpuOthersPct': others,
        'skyRefreshes': num('walk.skyRefreshes'), 'tileLoads': tiles, 'framesOver20': slow,
    }
if __name__ == '__main__':
    out = sys.argv[1]
    pairs = [a.split('=', 1) for a in sys.argv[2:]]
    data = {'schema': 'opencity-unity-perf-walks/1', 'route': '--city --walk --offscreen, HIGH, 2560x1440, x -230 to 600 at 20 m/s',
            'runs': [run(name, label) for name, label in pairs]}
    json.dump(data, open(out, 'w'), indent=1)
    for r in data['runs']:
        print(f"{r['run']:13s} {r['gpu'] or '':28s} {r['commit']} {r['priority'] or '':11s} {r['playerDuringWalk'] or '':20s} p50 {r['p50']:5} p99 {r['p99']:6} max {r['max']:6} >20 {r['over20']:3} sys {r['cpuSystemMeanPct']}/{r['cpuSystemMaxPct']} proc {r['cpuProcessMeanPct']}/{r['cpuProcessMaxPct']} sky {r['skyRefreshes']}")

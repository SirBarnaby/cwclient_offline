#!/usr/bin/env python3
"""Ranks Contract Wars guns from easiest to hardest to get a kill with, for the gun game's
"Easy to hard" path. Reads the backend's getWeaponsEn.json; prints the ranking and the 32 levels.

The score is the time an average player needs for one kill at three ranges:
shots needed against 130 effective health (100 plus light armour), the chance each shot lands
(accuracy, recoil, automatic fire, pellet spread), the rate of fire a hand can keep up, damage
falloff with range, time to bring a scope up, and reloads when one magazine is not enough."""
import json, math, sys

HEALTH = 130.0
RANGES = ((8.0, 0.35), (20.0, 0.40), (35.0, 0.25))
THOR = 92

def falloff(w, r):
    lo, hi = w.get('damageReduceDistanceMin', 50), w.get('damageReduceDistanceMax', 100)
    floor = w.get('distanceReducerE2', 0.35) or 0.35
    if r <= lo: return 1.0
    if r >= hi: return floor
    return 1.0 + (floor - 1.0) * (r - lo) / max(1.0, hi - lo)

def kill_time(w, r):
    nature = w.get('weaponNature', '')
    auto = bool(w.get('autoMode'))
    rof = float(w.get('firerateProc', 50))
    acc = float(w.get('accuracyProc', 60)) / 100.0
    rec = float(w.get('recoilProc', 50)) / 100.0
    mag = max(1, int(w.get('magSize', 10)))
    dmg = float(w.get('damageProc', 30)) * falloff(w, r)
    near = max(0.0, min(1.0, (35.0 - r) / 27.0))      # 1 at 8 m, 0 at 35 m
    overhead = 0.0
    bolt = rof < 1.0

    if bolt: rpm = 42.0
    elif nature == 'shotgun' and rof <= 5: rpm = 62.0
    elif auto: rpm = rof * 10.0
    else: rpm = min(rof * 10.0, 330.0) / (1.0 + rec / 2.5)

    if nature == 'shotgun':
        p = 0.55 + 0.30 * near
        dmg *= (0.22 + 0.55 * near) * (0.85 + 0.3 * acc)       # pellets that land
    elif nature == 'sniper_rifle':
        p = (0.40 + 0.12 * (1.0 - near)) * (0.7 + 0.4 * acc)
        overhead = 0.45 if bolt else 0.3
        if auto: p *= 1.0 - 0.15 * min(rec, 1.0)
    else:
        p = (0.36 + 0.26 * near) * (0.6 + 0.5 * acc)
        p *= 1.0 - (0.28 if auto else 0.10) * min(rec, 1.5)
        if auto: p *= 1.08                                  # a spray can be walked onto the target
    p = max(0.08, min(0.85, p))

    need = math.ceil(HEALTH / max(1.0, dmg))
    shots = need / p
    t = overhead + (shots - 1.0) * 60.0 / rpm
    reload = 6.0 if w.get('isBelt') else 3.6 - 2.0 * float(w.get('reloadSpeedProc', 60)) / 100.0
    if w.get('UseShotGunReload'): reload = 0.6 * min(mag, need)
    t += reload * math.floor(shots / mag)
    return t

def score(w):
    """Players pick their fights: most of the score is the gun at its best range, the rest the
    average over all three. A heavy gun that cannot keep up or get away costs a little more."""
    times = [kill_time(w, r) for r, _ in RANGES]
    mean = sum(t * wt for t, (_, wt) in zip(times, RANGES))
    slow = 1.0 + 0.25 * (1.0 - float(w.get('mobilityProc', 60)) / 100.0)
    return (0.55 * min(times) + 0.45 * mean) * slow

def main(path):
    guns = json.load(open(path, encoding='utf-8'))['weapons']
    ranked = sorted(((score(w), i) for i, w in enumerate(guns) if i != THOR))
    for t, i in ranked:
        w = guns[i]
        print('%5.2f s  %3d  %-22s %s' % (t, i, w.get('ShortName'), w.get('weaponNature')))
    # 32 levels spread evenly from the easiest gun to the hardest, both ends included.
    n = len(ranked)
    picks = [ranked[round(k * (n - 1) / 31.0)][1] for k in range(32)]
    print('levels:', ', '.join(str(p) for p in picks))
    print('names :', ', '.join(guns[p].get('ShortName', '?') for p in picks))

if __name__ == '__main__':
    main(sys.argv[1])

"""How evenly things move in a CW Kex self-test recording (-kexonly=record: motion.csv).

The game draws a frame, then the self-test notes where the view and every player
stood. A player the game moves smoothly covers about the same ground every frame
while running; one moved only when a network update arrives stands still for some
frames and jumps on others, which a person sees as stutter even at a high frame
rate. Measured for each player, worst first:

  frames     how evenly the frames came (median, 99th percentile, hitches), for the
             whole recording and apart for the stretch the clip was filmed (reading
             the picture back costs frames of its own)
  held       frames a running player did not move at all (moved only on updates)
  jitter     how far each frame's step strays from the steps around it
  kinks      sharp turns from one frame to the next while running
  jumps      a step over 3 m in one frame (a respawn or a teleport)
  updates    how often a player's position changed, when it is not every frame

The view is measured only while the local soldier ("me") is alive: the death camera
is not a player's view. The record stage turns the soldier's view at a steady rate,
so the view's turn speed should be the same every frame; how far it strays is the
view's judder.

Usage: cw_motion.py motion.csv [--json out.json]   (reads motion.csv.notes.txt if there)
"""
import argparse
import csv
import json
import warnings
from collections import defaultdict

import numpy as np


def load(path):
    rows = list(csv.DictReader(open(path)))
    frames = {}
    things = defaultdict(dict)
    for r in rows:
        f = int(r['frame'])
        frames[f] = float(r['t'])
        key = r['what'] if r['what'] == 'view' else f"{r['what']} {r['id']}"
        things[key][f] = (float(r['x']), float(r['y']), float(r['z']), float(r['pitch']), float(r['yaw']),
                          float(r['roll']), float(r['fov']), r['dead'] == '1')
    order = sorted(frames)
    return order, np.array([frames[f] for f in order]), things


def read_notes(path):
    """The recording's notes: (seconds, what) for the clip's end, deaths and spawns; [] if there are none."""
    notes = []
    try:
        for line in open(path + '.notes.txt'):
            at, _, what = line.strip().partition(' ')
            notes.append((float(at), what))
    except OSError:
        pass
    return notes


def pacing(t, keep=None):
    """
    How evenly the frames came; `keep` limits it to the frames that end in the chosen stretch.
    A hitch is a frame over twice the whole run's median (and over 25 ms), so the parts of a run
    add up to the whole.
    """
    dt = np.diff(t) * 1000
    whole = float(np.median(dt)) if len(dt) else 0.0
    if keep is not None:
        dt = dt[keep[1:]]
    if len(dt) < 2:
        return {'frames': int(len(dt))}
    med = float(np.median(dt))
    hitches = int(((dt > 2 * whole) & (dt > 25)).sum())
    return {'frames': int(len(dt) + 1), 'seconds': round(float(dt.sum() / 1000), 1), 'median ms': round(med, 2),
            'p99 ms': round(float(np.percentile(dt, 99)), 1), 'longest ms': round(float(dt.max()), 1),
            'hitches (over 2x median and 25 ms)': hitches}


def walk(order, t, track, moving=0.5):
    """One thing's steps frame to frame, alive and present in both frames."""
    steps = []
    for k in range(1, len(order)):
        a, b = track.get(order[k - 1]), track.get(order[k])
        if a is None or b is None or a[7] or b[7]:
            continue
        d = np.array(b[:3]) - np.array(a[:3])
        steps.append((k, t[k] - t[k - 1], d))
    if len(steps) < 10:
        return None
    ks = np.array([s[0] for s in steps])
    dt = np.array([s[1] for s in steps])
    d = np.array([s[2] for s in steps])
    flat = d.copy()
    flat[:, 1] = 0  # on the ground: up and down is jumps and stairs
    dist = np.linalg.norm(flat, axis=1)
    speed = dist / np.maximum(dt, 1e-4)
    # running: the speed over about a quarter of a second, so a held frame inside a run still counts as running
    win = 15
    pad = np.pad(dist, win // 2, mode='edge')
    padt = np.pad(dt, win // 2, mode='edge')
    smooth = np.convolve(pad, np.ones(win), 'valid') / np.maximum(np.convolve(padt, np.ones(win), 'valid'), 1e-4)
    run = smooth > moving
    out = {'frames seen': int(len(steps)), 'running frames': int(run.sum())}
    jumps = [(round(float(t[ks[i]]), 2), round(float(np.linalg.norm(d[i])), 2)) for i in np.where(np.linalg.norm(d, axis=1) > 3)[0]]
    out['jumps over 3 m (s, m)'] = jumps[:6]
    if run.sum() < 10:
        return out
    held = run & (dist < 0.001)
    out['held while running %'] = round(float(held.sum() / run.sum() * 100), 1)
    # each running frame's speed against its speed over the quarter second around it
    stray = np.abs(speed - smooth) / np.maximum(smooth, 0.1)
    out['speed jitter median %'] = round(float(np.median(stray[run]) * 100), 1)
    out['speed jitter p95 %'] = round(float(np.percentile(stray[run], 95) * 100), 1)
    # turns between one frame's step and the next while running fast
    turns = []
    for i in range(1, len(d)):
        if run[i] and run[i - 1] and dist[i] > 0.01 and dist[i - 1] > 0.01 and smooth[i] > 1.0:
            c = np.dot(flat[i], flat[i - 1]) / (dist[i] * dist[i - 1])
            turns.append(np.degrees(np.arccos(np.clip(c, -1, 1))))
    if turns:
        turns = np.array(turns)
        out['turn per frame p95 deg'] = round(float(np.percentile(turns, 95)), 1)
        out['kinks over 30 deg'] = int((turns > 30).sum())
    # a beat: a running frame that moves under half as far as the frames either side of it (say,
    # the frame a network update arrives in), how often it comes and how far that frame moves
    near = np.r_[np.nan, (dist[:-2] + dist[2:]) / 2, np.nan]
    slow = np.where(run & (near > 0.03) & (dist < 0.5 * near))[0]
    if len(slow) > 5:
        spacing = np.diff(t[ks[slow]])
        spacing = spacing[spacing < 0.25]
        out['slow frames %'] = round(float(len(slow) / run.sum() * 100), 1)
        if len(spacing):
            out['slow frame every ms (median)'] = round(float(np.median(spacing) * 1000), 1)
        out['a slow frame moves % of its run speed'] = round(float(np.median(speed[slow] / np.maximum(smooth[slow], 1e-3)) * 100), 1)
    # how often the position changes, when it does not change every frame
    moved = np.where(run & (dist >= 0.001))[0]
    if len(moved) > 5 and held.sum() > 0:
        gaps = np.diff(t[ks[moved]])
        out['updates: median gap ms'] = round(float(np.median(gaps) * 1000), 1)
    out['worst'] = float(out.get('held while running %', 0)) + float(out['speed jitter p95 %']) / 10
    return out


def view_motion(order, t, track, alive=None):
    """The view: how its turn and its place change frame to frame (only where `alive` is true, if given)."""
    def at(f, k):
        return track[f][k] if f in track and (alive is None or alive.get(f, False)) else np.nan
    yaw = np.array([at(f, 4) for f in order])
    pitch = np.array([at(f, 3) for f in order])
    fov = np.array([at(f, 6) for f in order])
    pos = np.array([track[f][:3] if f in track and (alive is None or alive.get(f, False)) else (np.nan,) * 3 for f in order])
    dyaw = (np.diff(yaw) + 180) % 360 - 180
    dpitch = (np.diff(pitch) + 180) % 360 - 180
    turn = np.hypot(dyaw, dpitch)
    move = np.linalg.norm(np.diff(pos, axis=0), axis=1)
    ok = ~np.isnan(turn)
    out = {'turn per frame p50/p99 deg': (round(float(np.nanmedian(turn)), 3), round(float(np.nanpercentile(turn, 99)), 2)),
           'step per frame p50/p99 m': (round(float(np.nanmedian(move)), 4), round(float(np.nanpercentile(move, 99)), 3)),
           'fov range': (round(float(np.nanmin(fov)), 1), round(float(np.nanmax(fov)), 1))}
    # a jerk: the turn rate changes by a lot from one frame to the next
    dt = np.diff(t)
    rate = np.where(ok, turn / np.maximum(dt, 1e-4), np.nan)
    jerk = np.abs(np.diff(rate))
    out['turn rate jumps over 90 deg/s'] = int(np.nansum(jerk > 90))
    out['cuts over 2 m'] = [round(float(t[i + 1]), 2) for i in np.where(move > 2)[0][:6]]
    # a steady turn: each frame's yaw speed against the median of the 7 around it
    yrate = np.where(ok, np.abs(dyaw) / np.maximum(dt, 1e-4), np.nan)
    turning = ~np.isnan(yrate)
    if turning.sum() > 20 and np.nanmedian(yrate) > 5:
        with warnings.catch_warnings():
            warnings.simplefilter('ignore', RuntimeWarning)  # a window wholly in the death camera
            ref = np.array([np.nanmedian(yrate[max(0, i - 3):i + 4]) for i in range(len(yrate))])
        stray = np.abs(yrate - ref) / np.maximum(ref, 1.0)
        out['yaw speed median deg/s'] = round(float(np.nanmedian(yrate)), 1)
        out['yaw speed jitter median/p95 %'] = (round(float(np.nanmedian(stray) * 100), 1), round(float(np.nanpercentile(stray, 95) * 100), 1))
        out['frames the turn stalled'] = int(np.nansum(yrate < 0.2 * np.nanmedian(yrate)))
    out['frames measured'] = int(ok.sum())
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('csv')
    ap.add_argument('--json')
    args = ap.parse_args()
    order, t, things = load(args.csv)
    notes = read_notes(args.csv)
    res = {'frames': pacing(t)}
    clip_end = next((at for at, what in notes if what == 'clip ended'), None)
    if clip_end is not None:
        res['frames while filming'] = pacing(t, t <= clip_end)
        res['frames after the clip'] = pacing(t, t > clip_end)
    if notes:
        res['notes'] = {'died at s': [at for at, what in notes if what == 'died'],
                        'spawned at s': [at for at, what in notes if what == 'spawned'],
                        'clip ended at s': clip_end}
    me = next((track for key, track in things.items() if key.startswith('me ')), None)
    alive = {f: not v[7] for f, v in me.items()} if me is not None else None
    if 'view' in things:
        res['view'] = view_motion(order, t, things['view'], alive)
    players = {}
    for key, track in things.items():
        if key == 'view':
            continue
        w = walk(order, t, track)
        if w is not None:
            players[key] = w
    res['players'] = dict(sorted(players.items(), key=lambda kv: -kv[1].get('worst', 0)))
    for name, r in res.items():
        print(f'== {name}')
        if name == 'players':
            for key, w in r.items():
                print(f'  {key}: ' + ', '.join(f'{k} {v}' for k, v in w.items() if k != 'worst'))
        else:
            for k, v in r.items():
                print(f'  {k}: {v}')
    if args.json:
        json.dump(res, open(args.json, 'w'), indent=1)


if __name__ == '__main__':
    main()

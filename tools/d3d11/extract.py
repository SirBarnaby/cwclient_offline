#!/usr/bin/env python3
"""Collects every compiled shader text from the game's bundles.

  extract.py <game Cache folder> <out folder>

Reads each *.unity3d bundle (UnityWeb, LZMA), finds the ShaderLab texts in it and writes each unique
one as <out>/sh/<sha1, 16 hex>.shader. <out>/index.json says which bundles hold which text. Needs
only Python's standard library. It can be stopped and started again: <out>/done.txt lists the
bundles that are finished. build_pack.py takes <out>/sh as its input.
"""
import glob
import hashlib
import json
import lzma
import os
import struct
import sys
import time


def unpack(path):
    b = open(path, 'rb').read()
    i = b.find(b'UnityWeb\0')
    if i < 0 or i > 16:
        j = b.find(b'UnityRaw\0')
        return b[j:] if 0 <= j <= 16 else None
    b = b[i:]
    p = 9 + 4                      # signature, stream version
    p = b.index(b'\0', p) + 1      # player version
    p = b.index(b'\0', p) + 1      # engine version
    p += 4                         # smallest stream size
    header_size = struct.unpack('>i', b[p:p + 4])[0]
    return lzma.LZMADecompressor(format=lzma.FORMAT_ALONE).decompress(b[header_size:])


def shaders_in(data):
    pos = 0
    while True:
        k = data.find(b'Shader "', pos)
        if k < 0:
            return
        pos = k + 8
        if k < 4:
            continue
        size = struct.unpack('<I', data[k - 4:k])[0]
        if size < 20 or size > 8_000_000 or k + size > len(data):
            continue
        text = data[k:k + size]
        if not text.rstrip().endswith(b'}'):
            continue
        yield text
        pos = k + size


def main():
    cache, out = sys.argv[1], sys.argv[2]
    os.makedirs(out + '/sh', exist_ok=True)
    state_file, done_file = out + '/index.json', out + '/done.txt'
    index = json.load(open(state_file)) if os.path.exists(state_file) else {}
    done = set(open(done_file).read().split('\n')) if os.path.exists(done_file) else set()
    files = sorted(glob.glob(cache + '/*.unity3d'))
    t0 = time.time()
    for n, f in enumerate(files):
        base = os.path.basename(f)
        if base in done:
            continue
        try:
            data = unpack(f)
        except Exception as e:
            print('ERR', base, e, flush=True)
            data = None
        count = 0
        for text in shaders_in(data) if data else ():
            sha = hashlib.sha1(text).hexdigest()[:16]
            name = text[8:text.index(b'"', 8)].decode('latin1')
            index.setdefault(sha, {'name': name, 'bundles': []})['bundles'].append(base)
            fn = out + '/sh/' + sha + '.shader'
            if not os.path.exists(fn):
                open(fn, 'wb').write(text)
            count += 1
        done.add(base)
        open(done_file, 'a').write(base + '\n')
        if n % 10 == 0:
            json.dump(index, open(state_file, 'w'))
            print(n, len(files), base, count, len(index), int(time.time() - t0), flush=True)
    json.dump(index, open(state_file, 'w'))
    print('FINISHED', len(files), len(index), flush=True)


if __name__ == '__main__':
    main()

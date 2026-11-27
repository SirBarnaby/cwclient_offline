#!/usr/bin/env python3
"""Builds the Direct3D 11 shader pack for CW Kex.

  build_pack.py <shader text dir> <work dir> <out dir> [--only <sha prefix>]

Input: every unique compiled shader text found in the game's bundles (tools/d3d11/extract.py makes
that folder). For each shader that has Direct3D 9 programs but no Direct3D 11 ones, every Direct3D 9
program is translated to HLSL (sm3hlsl.py), compiled with Microsoft's compiler (hlslc, run through
Wine here), and written back as a shader text that holds only Direct3D 11 programs. CW Kex loads
those at run time when the game runs on Direct3D 11 and hands them to the materials that use the
shader. Nothing is written into the game's own files.
"""
import hashlib
import json
import os
import re
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sm3hlsl
from sm3hlsl import Header, Program, Emitter, Interp, Unsupported, encode_dxbc

HLSLC = os.environ.get('HLSLC', '/root/d3d11/tool/hlslc')

# Shaders the pack builds from their Direct3D 9 programs although the game ships Direct3D 11 ones.
# The bullet smoke trail's fade runs below zero; Direct3D 9 cuts a vs_2_0 colour off at 0 and the
# game's Direct3D 11 program does not, which drew black streaks on an HDR picture.
# The three FXAA shaders' Direct3D 11 pixel programs read the picture position from the slot where
# their vertex programs put the screen position, so maps that ship those builds (lighthouse, site
# and seven more) drew the view upside down at quarter size.
FORCE = {'Custom/TracerSmoke', 'Hidden/FXAA Preset 2', 'Hidden/FXAA Preset 3', 'Hidden/FXAA II'}


class Sub:
    def __init__(self, api, header, profile, body):
        self.api, self.header, self.profile, self.body = api, header, profile, body


class Block:
    """A Program "vp" or "fp" block and where it sits."""

    def __init__(self, kind, subs, start, end, pass_start):
        self.kind, self.subs, self.start, self.end, self.pass_start = kind, subs, start, end, pass_start

    def of(self, api):
        return [s for s in self.subs if s.api == api]


def parse_blocks(text):
    blocks = []
    pos = 0
    pass_starts = [m.start() for m in re.finditer(r'^\s*Pass\s*\{', text, re.M)]
    for m in re.finditer(r'^Program "(vp|fp)" \{\n', text, re.M):
        kind = m.group(1)
        p = m.end()
        subs = []
        while text.startswith('SubProgram "', p):
            e = text.index('"', p + 12)
            api = text[p + 12:e].strip()
            p = text.index('{\n', e) + 2
            header = []
            while not text.startswith('"', p):
                nl = text.index('\n', p)
                header.append(text[p:nl])
                p = nl + 1
            q = text.index('"', p + 1)
            profile, _, body = text[p + 1:q].partition('\n')
            p = q + 1
            while text[p] in ' \r\n':
                p += 1
            if text[p] != '}':
                raise ValueError('sub program does not close at %d' % p)
            p += 1
            while text[p] in ' \r\n':
                p += 1
            subs.append(Sub(api, header, profile, body))
        if text[p] != '}':
            raise ValueError('program block does not close at %d: %r' % (p, text[p:p + 40]))
        end = p + 1
        ps = max([s for s in pass_starts if s < m.start()] or [-1])
        blocks.append(Block(kind, subs, m.start(), end, ps))
    return blocks


def alpha_test_of(text, block):
    """The fixed-function alpha test in force for a pass (Direct3D 11 has none, the pixel program does it)."""
    scope = text[block.pass_start:block.start] if block.pass_start >= 0 else ''
    m = re.search(r'^\s*AlphaTest\s+(\w+)(?:\s+(\[?[\w.]+\]?))?', scope, re.M)
    if not m and block.pass_start >= 0:
        sub = text.rfind('SubShader', 0, block.pass_start)
        first_pass = re.search(r'^\s*(Pass|UsePass|GrabPass)\b', text[sub:], re.M)
        head = text[sub:sub + first_pass.start()] if first_pass else ''
        m = re.search(r'^\s*AlphaTest\s+(\w+)(?:\s+(\[?[\w.]+\]?))?', head, re.M)
    if not m or m.group(1) in ('Off', 'Always') or not m.group(2):
        return None
    return m.group(1), m.group(2).strip('[]')


def fog_of(text, pass_start):
    """How a pass is fogged: None (not at all), 'global' (the scene's fog colour) or its own (r, g, b)."""
    if pass_start < 0:
        return None
    body = text[pass_start:_match(text, text.index('{', pass_start)) + 1]
    body = re.sub(r'^Program "(?:vp|fp)" \{.*?^\}', '', body, flags=re.S | re.M)
    found = re.findall(r'^\s*Fog\s*\{([^}]*)\}', body, re.M)
    if not found:
        sub = text.rfind('SubShader', 0, pass_start)
        first_pass = re.search(r'^\s*(Pass|UsePass|GrabPass)\b', text[sub:], re.M)
        found = re.findall(r'^\s*Fog\s*\{([^}]*)\}', text[sub:sub + first_pass.start()] if first_pass else '', re.M)
    fog = 'global'
    for f in found:
        if re.search(r'Mode\s+Off', f):
            return None
        m = re.search(r'Color\s*\(([^)]*)\)', f)
        if m:
            fog = tuple(float(x) for x in m.group(1).split(',')[:3])
    return fog


def properties_of(text):
    m = re.search(r'Properties\s*\{(.*?)\n\}', text, re.S)
    return sorted(set(re.findall(r'^\s*(\w+)\s*\(', m.group(1), re.M))) if m else []


# Fallbacks the player resolves itself: shaders that ship inside the engine. Every other fallback
# names another shader of the game, which the engine cannot look up for a shader made from text
# (its log says "fallback shader ... not found"), so those are written into the shader instead.
ENGINE_FALLBACKS = {'Diffuse', 'Specular', 'VertexLit', 'Reflective/VertexLit', 'Reflective/Bumped Diffuse',
                    'Self-Illumin/VertexLit', 'Transparent/Cutout/Diffuse', 'Transparent/Cutout/VertexLit',
                    'Transparent/Diffuse', 'Transparent/VertexLit', 'Nature/Terrain/Diffuse',
                    'Hidden/TerrainEngine/Splatmap/Lightmap-AddPass'}


def _match(text, i):
    """Index of the brace that closes the one at i (quoted text is skipped)."""
    depth = 0
    while True:
        c = text[i]
        if c == '"':
            i = text.index('"', i + 1)
        elif c == '{':
            depth += 1
        elif c == '}':
            depth -= 1
            if depth == 0:
                return i
        i += 1


def outline(text):
    """The top-level SubShader blocks of a shader text and its Fallback line: ([(start, end)], (start, end, name) or None)."""
    subs, fallback = [], None
    i = text.index('{', text.index('"', 8) + 1) + 1
    while i < len(text):
        c = text[i]
        if c == '"':
            i = text.index('"', i + 1) + 1
        elif c == '{':
            i = _match(text, i) + 1
        elif text.startswith('SubShader', i) and not text[i - 1].isalnum():
            e = _match(text, text.index('{', i)) + 1
            subs.append((i, e))
            i = e
        elif text.startswith('Fallback', i) and not text[i - 1].isalnum():
            e = text.find('\n', i)
            e = len(text) if e < 0 else e
            fallback = (i, e, text[i + 8:e].strip().strip('"'))
            i = e
        else:
            i += 1
    return subs, fallback


def only_d3d11(text):
    """A game shader that already has Direct3D 11 programs, with the programs of the other renderers left out."""
    res, pos = [], 0
    for b in parse_blocks(text):
        res.append(text[pos:b.start])
        pos = b.end
        res.append('Program "%s" {\n' % b.kind)
        for s in b.of('d3d11'):
            res.append('SubProgram "d3d11 " {\n%s\n"%s\n%s"\n}\n' % ('\n'.join(s.header), s.profile, s.body))
        res.append('}')
    res.append(text[pos:])
    return ''.join(res)


def inline_fallbacks(name, texts, done, chain=()):
    """The text of shader `name` with every fallback to another game shader written out as sub shaders."""
    if name in done:
        return done[name]
    text = texts[name]
    subs, fallback = outline(text)
    if fallback and fallback[2] in texts and fallback[2] not in ENGINE_FALLBACKS and fallback[2] not in chain and fallback[2] != name:
        inner = inline_fallbacks(fallback[2], texts, done, chain + (name,))
        isubs, ifallback = outline(inner)
        add = ''.join(inner[a:b] + '\n' for a, b in isubs)
        tail = 'Fallback "%s"' % ifallback[2] if ifallback and ifallback[2] != 'Off' else 'Fallback Off'
        text = text[:fallback[0]] + add + tail + text[fallback[1]:]
    done[name] = text
    return text


def convert(text, sha, work, jobs, report, force=False):
    """Returns a function that, once the jobs are compiled, gives the Direct3D 11 shader text."""
    blocks = parse_blocks(text)
    by_pass = {}
    for b in blocks:
        by_pass.setdefault(b.pass_start, []).append(b)
    plans = []  # (block, [(header lines, profile, dxbc path)] or None to keep native)
    fog_off = {}  # start of the first program block of each pass whose fog the programs do themselves
    for ps, group in sorted(by_pass.items()):
        need = any(b.of('d3d9') and (force or not b.of('d3d11')) for b in group)
        if not need:
            for b in group:
                plans.append((b, None))
            continue
        interp = Interp()
        interp.fog = fog_of(text, ps)
        if ps >= 0:
            fog_off[min(b.start for b in group)] = True
        progs = {}
        for b in group:
            for s in b.of('d3d9'):
                try:
                    pr = Program(Header(s.header), s.profile, s.body)
                except Unsupported as e:
                    report.append('%s: %s' % (sha, e))
                    continue
                progs[id(s)] = pr
                interp.used |= pr.reads | pr.writes
        for b in group:
            out = []
            at = alpha_test_of(text, b) if b.kind == 'fp' else None
            for s in b.of('d3d9'):
                pr = progs.get(id(s))
                if pr is None:
                    continue
                layout = repr(pr.header.params) + repr(at) + repr(interp.fog)
                cb = 'Kex%s%s' % ('V' if pr.is_vs else 'P', hashlib.md5(layout.encode()).hexdigest()[:8])
                em = Emitter(pr, interp, cb, at, 'SHADOWS_NATIVE' in pr.header.keyword_set())
                try:
                    src = em.hlsl()
                except Unsupported as e:
                    report.append('%s: %s' % (sha, e))
                    continue
                h = hashlib.sha1(src.encode()).hexdigest()[:20]
                target = 'vs_4_0' if pr.is_vs else 'ps_4_0'
                jobs[h] = (src, target)
                out.append((em.header_lines(), target, h))
            plans.append((b, out))

    def finish(compiled):
        res = []
        pos = 0
        missing = 0
        for b, out in sorted(plans, key=lambda x: x[0].start):
            res.append(text[pos:b.start])
            pos = b.end
            if b.start in fog_off:
                res.append('Fog { Mode Off }\n')
            res.append('Program "%s" {\n' % b.kind)
            if out is None:
                for s in b.of('d3d11'):
                    res.append('SubProgram "d3d11 " {\n%s\n"%s\n%s"\n}\n' % ('\n'.join(s.header), s.profile, s.body))
            else:
                for header, target, h in out:
                    data = compiled.get(h)
                    if data is None:
                        missing += 1
                        continue
                    res.append('SubProgram "d3d11 " {\n%s\n"%s\n%s"\n}\n' % ('\n'.join(header), target, encode_dxbc(data)))
            res.append('}')
        res.append(text[pos:])
        return ''.join(res), missing

    return finish


def compile_jobs(jobs, work):
    os.makedirs(work, exist_ok=True)
    compiled = {}
    todo = []
    for h, (src, target) in jobs.items():
        bin_path = os.path.join(work, h + '.dxbc')
        if os.path.exists(bin_path) and os.path.getsize(bin_path) > 0:
            compiled[h] = open(bin_path, 'rb').read()
            continue
        open(os.path.join(work, h + '.hlsl'), 'w').write(src)
        todo.append('C %s.hlsl main %s %s.dxbc' % (h, target, h))
    errors = ''
    if todo:
        open(os.path.join(work, 'jobs.txt'), 'w').write('\n'.join(todo) + '\n')
        r = subprocess.run([HLSLC, 'jobs.txt'], cwd=work, capture_output=True, text=True)
        errors = r.stdout + r.stderr
        for line in todo:
            h = line.split()[1][:-5]
            bin_path = os.path.join(work, h + '.dxbc')
            if os.path.exists(bin_path) and os.path.getsize(bin_path) > 0:
                compiled[h] = open(bin_path, 'rb').read()
    return compiled, errors


def main():
    src_dir, work, out_dir = sys.argv[1:4]
    only = sys.argv[sys.argv.index('--only') + 1] if '--only' in sys.argv else None
    index_path = os.path.join(os.path.dirname(src_dir.rstrip('/')), 'index.json')
    bundles = json.load(open(index_path)) if os.path.exists(index_path) else {}
    os.makedirs(out_dir, exist_ok=True)
    jobs, report, finishers, natives, forced = {}, [], {}, [], set()

    def row(text, file, sha):
        name = re.match(r'Shader "([^"]*)"', text).group(1)
        fallback = '1' if re.search(r'^\s*Fallback\s+"', text, re.M) else '0'
        return '\t'.join([name, file, fallback, str(len(bundles.get(sha, {}).get('bundles', []))),
                          str(len(re.findall(r'^\s*Pass\s*\{', text, re.M))), ','.join(properties_of(text))])
    for fn in sorted(os.listdir(src_dir)):
        sha = fn.split('.')[0]
        if only and not sha.startswith(only):
            continue
        text = open(os.path.join(src_dir, fn), encoding='latin1').read()
        if 'SubProgram "d3d9 ' not in text:
            continue
        blocks = parse_blocks(text)
        force = re.match(r'Shader "([^"]*)"', text).group(1) in FORCE
        if not force and not any(b.of('d3d9') and not b.of('d3d11') for b in blocks):
            if any(b.of('d3d11') for b in blocks):
                natives.append(row(text, '-', sha))
            continue
        if force:
            forced.add(sha)
        finishers[sha] = (text, convert(text, sha, work, jobs, report, force))
    compiled, errors = compile_jobs(jobs, work)
    rows = list(natives)
    total_missing = 0
    made = {}  # sha -> (name, Direct3D 11 text)
    for sha, (text, finish) in sorted(finishers.items()):
        new_text, missing = finish(compiled)
        total_missing += missing
        made[sha] = (re.match(r'Shader "([^"]*)"', text).group(1), new_text)
        rows.append(row(text, ('!' if sha in forced else '') + sha + '.shader', sha))

    # What a fallback or dependency name stands for: the pack's build of that shader (the one in
    # most bundles when there are several), else the game's own build when that has Direct3D 11
    # programs or needs none.
    by_name = {}
    for sha, (name, new_text) in made.items():
        score = len(bundles.get(sha, {}).get('bundles', []))
        if name not in by_name or score > by_name[name][0]:
            by_name[name] = (score, new_text)
    texts = {name: t for name, (score, t) in by_name.items()}
    game = {}
    for fn in sorted(os.listdir(src_dir)):
        text = open(os.path.join(src_dir, fn), encoding='latin1').read()
        name = re.match(r'Shader "([^"]*)"', text).group(1)
        if name not in texts and ('SubProgram "d3d11 ' in text or 'SubProgram "' not in text):
            game.setdefault(name, (fn.split('.')[0], only_d3d11(text)))
    for name, (sha, text) in game.items():
        texts[name] = text
    done = {}
    inlined = 0
    needs = {}
    extra = {}
    for sha, (name, new_text) in sorted(made.items()):
        texts_for = dict(texts)
        texts_for[name] = new_text
        out = inline_fallbacks(name, texts_for, {k: v for k, v in done.items() if k != name})
        inlined += out != new_text
        if texts.get(name) is new_text:
            done[name] = out
        # Shaders this one names as a dependency (terrain extra layers, tree billboards). CW Kex
        # loads those first; the ones the game already has for Direct3D 11 come along as "+" rows.
        deps = [d for d in re.findall(r'^\s*Dependency\s+"\w+"\s*=\s*"([^"]*)"', new_text, re.M) if d in texts and d != name]
        needs[sha] = deps
        for d in deps:
            if d in game:
                extra[d] = game[d]
        open(os.path.join(out_dir, sha + '.shader'), 'w', encoding='latin1', newline='\n').write(out)
    for name, (sha, text) in sorted(extra.items()):
        open(os.path.join(out_dir, sha + '.shader'), 'w', encoding='latin1', newline='\n').write(inline_fallbacks(name, texts, done))
        rows.append('\t'.join([name, '+' + sha + '.shader', '0', '0', '0', '']))
    rows = [r + '\t' + '|'.join(needs.get(r.split('\t')[1].lstrip('!+').split('.')[0], [])) for r in rows]
    # name, file ("-": the game's own build of it already has Direct3D 11 programs; "!file": use the
    # pack's build although the game's own has Direct3D 11 programs; "+file": the
    # game's own Direct3D 11 build, shipped only so that a pack shader's dependency can find it),
    # has a fallback, bundles it is in, passes, property names, dependencies ("|" between names).
    # CW Kex reads this to pick the right build of a shader.
    open(os.path.join(out_dir, 'index.tsv'), 'w', newline='\n').write('\n'.join(sorted(rows)) + '\n')
    print('%d fallbacks written out, %d dependency shaders added' % (inlined, len(extra)))
    print('%d shaders, %d programs, %d compiled, %d missing' % (len(finishers), len(jobs), len(compiled), total_missing))
    for r in sorted(set(report))[:60]:
        print('  not translated:', r)
    errs = [l for l in errors.split('\n') if 'ERR' in l or 'error' in l]
    for l in errs[:60]:
        print('  ', l[:300])
    print('%d compile messages' % len(errs))


if __name__ == '__main__':
    main()

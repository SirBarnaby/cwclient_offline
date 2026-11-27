#!/usr/bin/env python3
"""Builds CW Kex's own shaders (tools/d3d11/fx/*.shader.in): Direct3D 11, and Direct3D 9 where asked.

  build_fx.py <work dir> <out dir>

A .shader.in file is a ShaderLab text with the programs written as HLSL: "@VS" stands for the
shared full-screen vertex program ("@VSFAR" for the one that draws at the far plane), "@PS <name>" opens a pixel program whose HLSL sits between
<<< and >>> after its header lines. Each is compiled with Microsoft's compiler (see build_pack.py)
and written as a Direct3D 11 sub-program, the way Unity 4 stores them.

"@VS9" stands for the same vertex program for both Direct3D 11 and Direct3D 9, and "@PS9 <name>" opens
a Direct3D 9 pixel program (HLSL for ps_2_0). Unity 4 stores Direct3D 9 programs as assembly text, so
those are compiled and then written out again as assembly.
"""
import hashlib
import os
import re
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_pack import compile_jobs, HLSLC
from sm3hlsl import encode_dxbc

VS = '''cbuffer UnityPerDraw : register(b0) { float4x4 glstate_matrix_mvp; }
struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
v2f main(float4 vertex : POSITION, float2 texcoord : TEXCOORD0)
{
    v2f o;
    o.pos = mul(glstate_matrix_mvp, vertex);
    o.uv = texcoord;
    return o;
}
'''
VS_FAR = '''struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
v2f main(float4 vertex : POSITION, float2 texcoord : TEXCOORD0)
{
    v2f o;
    o.pos = float4(vertex.xy * 2 - 1, 1, 1);
    o.uv = texcoord;
    return o;
}
'''
VS9 = '''row_major float4x4 mvp : register(c0);
struct v2f { float4 pos : POSITION; float2 uv : TEXCOORD0; };
v2f main(float4 vertex : POSITION, float2 texcoord : TEXCOORD0)
{
    v2f o;
    o.pos = mul(mvp, vertex);
    o.uv = texcoord;
    return o;
}
'''
VS9_HEADER = 'Bind "vertex" Vertex\nBind "texcoord" TexCoord0\nMatrix 0 [glstate_matrix_mvp]'
VS_FAR_HEADER = 'Bind "vertex" Vertex\nBind "texcoord" TexCoord0'
VS_HEADER = 'Bind "vertex" Vertex\nBind "texcoord" TexCoord0\nConstBuffer "UnityPerDraw" 336\nMatrix 0 [glstate_matrix_mvp]\nBindCB "UnityPerDraw" 0'


def key(src):
    return hashlib.sha1(src.encode()).hexdigest()[:20]


def assembly(compiled, work):
    """Direct3D 9 programs as the assembly text Unity 4 keeps: {key: text} for the compiled {key: bytes}."""
    lines = []
    for h in compiled:
        open(os.path.join(work, h + '.dxbc'), 'wb').write(compiled[h])
        lines.append('D %s.dxbc %s.asm' % (h, h))
    if not lines:
        return {}
    open(os.path.join(work, 'jobs9.txt'), 'w').write('\n'.join(lines) + '\n')
    subprocess.run([HLSLC, 'jobs9.txt'], cwd=work, capture_output=True, text=True)
    out = {}
    for h in compiled:
        path = os.path.join(work, h + '.asm')
        if not os.path.exists(path):
            continue
        keep = []
        for l in open(path, encoding='latin1').read().replace('\r', '').split('\n'):
            l = l.split('//')[0].strip()
            if l:
                # the game's own programs name the index ("dcl_position0"); kept the same
                keep.append(re.sub(r'^(dcl_(?:position|texcoord|color|normal))( v\d+)$', r'\g<1>0\2', l))
        out[h] = '\n'.join(keep)
    return out


def main():
    work, out_dir = sys.argv[1:3]
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'fx')
    jobs = {key(VS): (VS, 'vs_4_0'), key(VS_FAR): (VS_FAR, 'vs_4_0')}
    texts = {}
    for fn in sorted(os.listdir(here)):
        if not fn.endswith('.shader.in'):
            continue
        text = open(os.path.join(here, fn)).read()
        text = re.sub(r'^\s*//.*\n', '', text, flags=re.M)
        for m in re.finditer(r'@PS \w+\n(.*?)<<<\n(.*?)>>>\n', text, re.S):
            jobs[key(m.group(2))] = (m.group(2), 'ps_4_0')
        for m in re.finditer(r'@PS9 \w+\n(.*?)<<<\n(.*?)>>>\n', text, re.S):
            jobs[key(m.group(2))] = (m.group(2), 'ps_2_0')
        if '@VS9' in text:
            jobs[key(VS9)] = (VS9, 'vs_2_0')
        texts[fn[:-3]] = text
    compiled, errors = compile_jobs(jobs, work)
    bad = [l for l in errors.split('\n') if 'ERR' in l or 'error' in l]
    for l in bad:
        print('  ', l[:300])
    asm = assembly({h: compiled[h] for h, (src, target) in jobs.items() if target.endswith('2_0') and h in compiled}, work)
    for name, text in texts.items():
        def sub9(header, src):
            code = asm.get(key(src))
            if code is None:
                raise SystemExit('%s: a Direct3D 9 program did not compile' % name)
            return 'SubProgram "d3d9 " {\n%s\n"%s\n"\n}\n' % (header.strip('\n'), code)

        def sub(header, target, src):
            data = compiled.get(key(src))
            if data is None:
                raise SystemExit('%s: a program did not compile' % name)
            return 'SubProgram "d3d11 " {\n%s\n"%s\n%s"\n}\n' % (header.strip('\n'), target, encode_dxbc(data))
        text = text.replace('@VSFAR', '\n' + sub(VS_FAR_HEADER, 'vs_4_0', VS_FAR))
        text = text.replace('@VS9', '\n' + sub9(VS9_HEADER, VS9) + sub(VS_HEADER, 'vs_4_0', VS))
        text = text.replace('@VS', '\n' + sub(VS_HEADER, 'vs_4_0', VS))
        text = re.sub(r'@PS9 \w+\n(.*?)<<<\n(.*?)>>>\n', lambda m: sub9(m.group(1), m.group(2)), text, flags=re.S)
        text = re.sub(r'@PS \w+\n(.*?)<<<\n(.*?)>>>\n', lambda m: '\n' + sub(m.group(1), 'ps_4_0', m.group(2)), text, flags=re.S)
        open(os.path.join(out_dir, name), 'w', newline='\n').write(text)
        print('%s: %d bytes' % (name, len(text)))


if __name__ == '__main__':
    main()

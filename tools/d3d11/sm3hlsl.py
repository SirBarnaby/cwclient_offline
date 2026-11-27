"""Direct3D 9 shader assembly (vs_2_0, vs_3_0, ps_2_0, ps_3_0, as Unity 4 stores it in a compiled
shader) to HLSL for Direct3D 11 (vs_4_0, ps_4_0).

The game's shaders were built without Direct3D 11 programs, so on Direct3D 11 the engine drops to
its fallbacks. Their Direct3D 9 programs are complete, though, and every instruction in them has an
exact HLSL counterpart. This module does that translation, one program at a time.

Layout decisions (the engine side is in CW.Kex's ShaderPack):
  * constants keep their register numbers: register cN lives at byte 16*N of one constant buffer;
  * a matrix parameter covers four registers. Direct3D 9 gets it as rows, Direct3D 11 as columns,
    so the rows are rebuilt from the four columns;
  * texture unit N is texture register tN and sampler register sN;
  * all programs of a pass share one interpolator struct (see Interp), so any vertex program of
    the pass links with any pixel program of the pass.
"""
import re

SWZ = {'r': 'x', 'g': 'y', 'b': 'z', 'a': 'w'}
FLAGS = ('pp', 'sat', 'centroid')


class Unsupported(Exception):
    pass


class Header:
    """The lines Unity writes above a program: keywords, vertex channels, constants, textures."""

    def __init__(self, lines):
        self.keywords = ''
        self.binds = []
        self.params = []     # (kind, register, name)
        self.textures = []   # (unit, name, dim)
        for l in lines:
            l = l.strip()
            if not l:
                continue
            t = l.split()
            if t[0] == 'Keywords':
                self.keywords = l
            elif t[0] == 'Bind':
                self.binds.append(l)
            elif t[0] in ('Matrix', 'Vector', 'Float'):
                self.params.append((t[0], int(t[1]), t[2].strip('[]')))
            elif t[0] == 'SetTexture':
                self.textures.append((int(t[1]), t[2].strip('[]'), t[3]))
            else:
                raise Unsupported('header line: ' + l)

    def keyword_set(self):
        return set(re.findall(r'"([^"]+)"', self.keywords))


class Operand:
    __slots__ = ('neg', 'name', 'index', 'rel', 'absolute', 'swz', 'raw')

    def __init__(self, text):
        self.raw = text
        m = re.match(r'^(-)?([A-Za-z]+?)(\d*)(\[[^\]]*\])?(_abs)?(?:\.([xyzwrgba]{1,4}))?$', text)
        if not m:
            raise Unsupported('operand: ' + text)
        self.neg = bool(m.group(1))
        self.name = m.group(2)
        self.index = int(m.group(3)) if m.group(3) else None
        self.rel = m.group(4)
        self.absolute = bool(m.group(5))
        s = m.group(6)
        self.swz = ''.join(SWZ.get(ch, ch) for ch in s) if s else None

    def full_swizzle(self):
        s = self.swz or 'xyzw'
        return s + s[-1] * (4 - len(s))

    def mask(self):
        return self.swz or 'xyzw'


class Interp:
    """The values a pass hands from its vertex programs to its pixel programs."""
    ORDER = ['t%d' % i for i in range(8)] + ['d0', 'd1']
    SEM = dict([('t%d' % i, 'TEXCOORD%d' % i) for i in range(8)] + [('d0', 'COLOR0'), ('d1', 'COLOR1')])

    def __init__(self):
        self.used = set()
        self.fog = None      # None, 'global' (the scene's fog colour) or the pass's own (r, g, b)

    def fields(self):
        return [f for f in self.ORDER if f in self.used]

    def struct(self):
        body = ''.join('  float4 %s : %s;\n' % (f, self.SEM[f]) for f in self.fields())
        if self.fog is not None:
            body += '  float kfog : KEXFOG;\n'
        return 'struct V2F {\n  float4 pos : SV_POSITION;\n' + body + '};\n'


VS_IN_SEM = {'position': 'POSITION', 'normal': 'NORMAL', 'tangent': 'TANGENT', 'color': 'COLOR',
             'texcoord': 'TEXCOORD', 'blendweight': 'BLENDWEIGHT', 'blendindices': 'BLENDINDICES'}


def split_op(word):
    parts = word.split('_')
    flags = set()
    while len(parts) > 1 and parts[-1] in FLAGS:
        flags.add(parts.pop())
    return '_'.join(parts), flags


class Program:
    """One Direct3D 9 program: parsed far enough to know what it reads and writes."""

    def __init__(self, header, profile, asm):
        self.header = header
        self.profile = profile
        self.is_vs = profile.startswith('vs')
        self.sm3 = profile.endswith('3_0')
        self.defs = {}       # 'c24' -> (floats)
        self.defi = {}
        self.vs_in = {}      # register number -> (usage, index)
        self.reg_sem = {}    # ps_3_0 input / vs_3_0 output register number -> field ('t0', 'd0', 'pos', 'fog', 'vpos', 'vface')
        self.samplers = {}   # unit -> dim
        self.code = []       # (op, flags, operands)
        self.reads = set()   # interpolator fields a pixel program reads
        self.writes = set()  # interpolator fields a vertex program writes
        for raw in asm.split('\n'):
            line = raw.split(';')[0].strip()
            if not line:
                continue
            word, _, rest = line.partition(' ')
            args = [a.strip() for a in rest.split(',')] if rest.strip() else []
            if word == 'def':
                self.defs[args[0]] = tuple(float(a) for a in args[1:5])
            elif word == 'defi':
                self.defi[args[0]] = tuple(int(float(a)) for a in args[1:5])
            elif word == 'defb':
                raise Unsupported('defb')
            elif word.startswith('dcl'):
                self._dcl(word, args[0])
            else:
                op, flags = split_op(word)
                self.code.append((op, flags, [Operand(a) for a in args]))
        self._scan()

    def _dcl(self, word, arg):
        word, _ = split_op(word)
        o = Operand(arg)
        usage = word[4:] if word.startswith('dcl_') else ''
        if o.name == 's':
            self.samplers[o.index] = {'2d': '2D', 'cube': 'CUBE', 'volume': '3D'}[usage]
            return
        m = re.match(r'^([a-z]+?)(\d*)$', usage)
        u, ui = (m.group(1), int(m.group(2) or 0)) if m else ('', 0)
        if self.is_vs and o.name == 'v':
            self.vs_in[o.index] = (u, ui)
        elif o.name in ('vPos', 'vFace'):
            pass
        elif (self.is_vs and o.name == 'o') or (not self.is_vs and self.sm3 and o.name == 'v'):
            if u == 'texcoord':
                f = 't%d' % ui
            elif u == 'color':
                f = 'd%d' % ui
            elif u == 'position':
                f = 'pos'
            elif u in ('fog', 'psize'):
                f = 'fog'
            else:
                raise Unsupported('semantic ' + usage)
            self.reg_sem[o.index] = f
        elif not self.is_vs and o.name in ('t', 'v'):
            pass  # ps_2_0: the register name says it all
        else:
            raise Unsupported('dcl ' + word + ' ' + arg)

    def field(self, o):
        """The interpolator field an operand names, or None."""
        if self.is_vs:
            if o.name == 'oT':
                return 't%d' % o.index
            if o.name == 'oD':
                return 'd%d' % o.index
            if o.name == 'o':
                f = self.reg_sem.get(o.index)
                return f if f and f[0] in 'td' else None
            return None
        if o.name == 't':
            return 't%d' % o.index
        if o.name == 'v':
            if self.sm3:
                f = self.reg_sem.get(o.index)
                return f if f and f[0] in 'td' else None
            return 'd%d' % o.index
        return None

    def _scan(self):
        for op, flags, ops in self.code:
            for n, o in enumerate(ops):
                f = self.field(o)
                if f:
                    (self.writes if self.is_vs else self.reads).add(f)


class Emitter:
    def __init__(self, prog, interp, cb_name, alpha_test=None, native_shadows=False):
        self.p = prog
        self.interp = interp
        self.cb_name = cb_name
        self.alpha_test = alpha_test      # (function, value or property name)
        self.native_shadows = native_shadows
        self.lines = []
        self.temps = set()
        self.consts = set()
        self.uses_rel = False
        self.uses_vpos = self.uses_vface = self.uses_depth = False
        self.indent = 1
        self.extra_params = []            # (kind, register, name) added by us (alpha test reference, fog)

    def free_reg(self):
        """A constant register neither the program nor an earlier addition of ours uses."""
        p = self.p
        return max([r + (4 if k == 'Matrix' else 1) for k, r, n in p.header.params + self.extra_params] + [0]
                   + [int(k[1:]) + 1 for k in p.defs])

    # ---- operands

    def base(self, o):
        p = self.p
        n = o.name
        if n == 'r':
            self.temps.add(o.index)
            return 'r%d' % o.index
        if n == 'c':
            if o.rel:
                self.uses_rel = True
                m = re.match(r'^\[\s*(a0|aL)(?:\.([xyzw]))?\s*(?:\+\s*(\d+))?\s*\]$', o.rel)
                if not m:
                    raise Unsupported('address ' + o.raw)
                idx = m.group(1) if m.group(1) == 'aL' else 'a0.' + (m.group(2) or 'x')
                return 'cc[%s + %d]' % (idx, int(m.group(3) or 0) + (o.index or 0))
            self.consts.add(o.index)
            return 'c%d' % o.index
        if p.is_vs:
            if n == 'v':
                return 'i.v%d' % o.index
            if n == 'oPos':
                return 'o.pos'
            if n in ('oFog', 'oPts'):
                return 'ofog'
            if n in ('oT', 'oD'):
                return 'o.' + p.field(o)
            if n == 'o':
                f = p.reg_sem.get(o.index)
                if f is None:
                    raise Unsupported('undeclared output ' + o.raw)
                return 'ofog' if f == 'fog' else 'o.' + f
            if n == 'a':
                return 'a0'
        else:
            if n in ('t', 'v'):
                f = p.field(o)
                if f is None:
                    raise Unsupported('undeclared input ' + o.raw)
                return 'i.' + f
            if n == 'oC':
                if o.index:
                    raise Unsupported('second colour target')
                return 'oc0'
            if n == 'oDepth':
                self.uses_depth = True
                return 'odepth'
            if n == 'vPos':
                self.uses_vpos = True
                return 'vpos'
            if n == 'vFace':
                self.uses_vface = True
                return 'vface'
        if n == 'aL':
            return 'aL'
        raise Unsupported('register ' + o.raw)

    def src(self, o, mask):
        """Source operand, reduced to the components the destination mask selects."""
        b = self.base(o)
        full = o.full_swizzle()
        sel = ''.join(full['xyzw'.index(m)] for m in mask)
        e = '%s.%s' % (b, sel)
        if o.absolute:
            e = 'abs(%s)' % e
        if o.neg:
            e = '(-%s)' % e
        return e

    def scalar(self, o):
        return self.src(o, 'x')

    def vec(self, o, n):
        return self.src(o, 'xyzw'[:n])

    def emit(self, text):
        self.lines.append('  ' * self.indent + text)

    def assign(self, dst, flags, expr):
        if 'sat' in flags:
            expr = 'saturate(%s)' % expr
        self.emit('%s.%s = %s;' % (self.base(dst), dst.mask(), expr))

    # ---- textures

    def sample(self, op, dst, flags, ops):
        coord, samp = ops[1], ops[2]
        unit = samp.index
        dim = self.p.samplers.get(unit)
        if dim is None:
            raise Unsupported('sampler s%d not declared' % unit)
        n = {'2D': 2, 'CUBE': 3, '3D': 3}[dim]
        c = self.base(coord)
        full = coord.full_swizzle()
        cx = '%s.%s' % (c, full[:n])
        cw = '%s.%s' % (c, full[3])
        cz = '%s.%s' % (c, full[2])
        t, s = 't%d' % unit, 's%d' % unit
        name = dict((u, nm) for u, nm, d in self.p.header.textures).get(unit, '')
        if self.native_shadows and name == '_ShadowMapTexture' and dim == '2D' and op in ('texld', 'texldp'):
            self.shadow_units.add(unit)
            if op == 'texldp':
                e = '%s.SampleCmpLevelZero(%s, %s / %s, %s / %s)' % (t, s, cx, cw, cz, cw)
            else:
                e = '%s.SampleCmpLevelZero(%s, %s, %s)' % (t, s, cx, cz)
            e = '(%s).xxxx' % e
        elif op == 'texld':
            e = '%s.Sample(%s, %s)' % (t, s, cx) if not self.p.is_vs else '%s.SampleLevel(%s, %s, 0)' % (t, s, cx)
        elif op == 'texldp':
            e = '%s.Sample(%s, %s / %s)' % (t, s, cx, cw)
        elif op == 'texldb':
            e = '%s.SampleBias(%s, %s, %s)' % (t, s, cx, cw)
        elif op == 'texldl':
            e = '%s.SampleLevel(%s, %s, %s)' % (t, s, cx, cw)
        elif op == 'texldd':
            e = '%s.SampleGrad(%s, %s, %s, %s)' % (t, s, cx, self.vec(ops[3], n), self.vec(ops[4], n))
        else:
            raise Unsupported(op)
        if self.flow_depth and op in ('texld', 'texldp', 'texldb') and not self.p.is_vs:
            # Inside a branch or loop Direct3D 11 has no screen derivatives to pick a mip level from;
            # Direct3D 9 left the result undefined there. Take them from the coordinate before the branch.
            self.grad_in_flow = True
        m = dst.mask()
        self.emit('%s.%s = (%s).%s;' % (self.base(dst), m, e, m))

    # ---- instructions

    def run(self):
        self.shadow_units = set()
        self.flow_depth = 0
        self.grad_in_flow = False
        for op, flags, ops in self.p.code:
            self.instr(op, flags, ops)

    def instr(self, op, flags, ops):
        A = self.assign
        if op in ('texld', 'texldp', 'texldb', 'texldl', 'texldd'):
            return self.sample(op, ops[0], flags, ops)
        if op == 'texkill':
            return self.emit('clip(%s.%s);' % (self.base(ops[0]), ops[0].mask()))
        if op.startswith('if_') or op.startswith('break_'):
            cmp = {'gt': '>', 'lt': '<', 'ge': '>=', 'le': '<=', 'eq': '==', 'ne': '!='}[op.split('_')[1]]
            cond = '%s %s %s' % (self.scalar(ops[0]), cmp, self.scalar(ops[1]))
            if op.startswith('if_'):
                self.emit('if (%s) {' % cond)
                self.indent += 1
                self.flow_depth += 1
            else:
                self.emit('if (%s) break;' % cond)
            return
        if op == 'else':
            self.indent -= 1
            self.emit('} else {')
            self.indent += 1
            return
        if op in ('endif', 'endloop', 'endrep'):
            self.indent -= 1
            self.flow_depth -= 1
            self.emit('}')
            if op == 'endloop':
                self.indent -= 1
                self.emit('}')
            return
        if op == 'loop':
            count, start, step = self.p.defi[ops[1].raw][:3]
            self.emit('{ int aL = %d;' % start)
            self.indent += 1
            self.emit('for (int n%d = 0; n%d < %d; n%d++, aL += %d) {' % (self.flow_depth, self.flow_depth, count, self.flow_depth, step))
            self.indent += 1
            self.flow_depth += 1
            return
        if op == 'rep':
            count = self.p.defi[ops[0].raw][0]
            self.emit('for (int n%d = 0; n%d < %d; n%d++) {' % (self.flow_depth, self.flow_depth, count, self.flow_depth))
            self.indent += 1
            self.flow_depth += 1
            return
        if op == 'break':
            return self.emit('break;')
        d = ops[0]
        m = d.mask()
        s = lambda k: self.src(ops[k], m)
        if op == 'mov':
            return A(d, flags, s(1))
        if op == 'mova':
            return self.emit('a0.%s = (int)floor(%s + 0.5);' % (m, s(1)))
        if op == 'add':
            return A(d, flags, '%s + %s' % (s(1), s(2)))
        if op == 'sub':
            return A(d, flags, '%s - %s' % (s(1), s(2)))
        if op == 'mul':
            return A(d, flags, '%s * %s' % (s(1), s(2)))
        if op == 'mad':
            return A(d, flags, '%s * %s + %s' % (s(1), s(2), s(3)))
        if op == 'dp3':
            return A(d, flags, 'dot(%s, %s)' % (self.vec(ops[1], 3), self.vec(ops[2], 3)))
        if op == 'dp4':
            return A(d, flags, 'dot(%s, %s)' % (self.vec(ops[1], 4), self.vec(ops[2], 4)))
        if op == 'rsq':
            return A(d, flags, 'rsqrt(abs(%s))' % self.scalar(ops[1]))
        if op == 'rcp':
            return A(d, flags, '1.0 / %s' % self.scalar(ops[1]))
        if op == 'pow':
            return A(d, flags, 'pow(abs(%s), %s)' % (self.scalar(ops[1]), self.scalar(ops[2])))
        if op == 'log':
            return A(d, flags, 'log2(abs(%s))' % s(1))
        if op in ('exp', 'expp'):
            return A(d, flags, 'exp2(%s)' % s(1))
        if op == 'frc':
            return A(d, flags, 'frac(%s)' % s(1))
        if op == 'abs':
            return A(d, flags, 'abs(%s)' % s(1))
        if op == 'sgn':
            return A(d, flags, 'sign(%s)' % s(1))
        if op == 'max':
            return A(d, flags, 'max(%s, %s)' % (s(1), s(2)))
        if op == 'min':
            return A(d, flags, 'min(%s, %s)' % (s(1), s(2)))
        if op == 'slt':
            return A(d, flags, '(%s < %s) ? 1.0 : 0.0' % (s(1), s(2)))
        if op == 'sge':
            return A(d, flags, '(%s >= %s) ? 1.0 : 0.0' % (s(1), s(2)))
        if op == 'cmp':
            return A(d, flags, '(%s >= 0.0) ? %s : %s' % (s(1), s(2), s(3)))
        if op == 'lrp':
            return A(d, flags, 'lerp(%s, %s, %s)' % (s(3), s(2), s(1)))
        if op == 'nrm':
            return A(d, flags, '(normalize(%s)).%s' % (self.vec(ops[1], 3) + '', m.replace('w', 'z')))
        if op == 'crs':
            return A(d, flags, '(cross(%s, %s).xyzz).%s' % (self.vec(ops[1], 3), self.vec(ops[2], 3), m))
        if op == 'sincos':
            a = self.scalar(ops[1])
            parts = {'x': 'cos(%s)' % a, 'y': 'sin(%s)' % a}
            if any(ch not in parts for ch in m):
                raise Unsupported('sincos mask ' + m)
            e = parts[m] if len(m) == 1 else 'float2(%s, %s)' % (parts['x'], parts['y'])
            return A(d, flags, e)
        if op in ('dsx', 'dsy'):
            return A(d, flags, '%s(%s)' % ('ddx' if op == 'dsx' else 'ddy', s(1)))
        if op == 'nop':
            return
        raise Unsupported('instruction ' + op)

    # ---- the whole program

    # The texture matrices are only kept up to date in the engine's own buffer of them on
    # Direct3D 11 ("UnityPerDrawTexMatrices", 768 bytes, the first at byte 512). Asked for in any
    # other buffer they hold something else, and a whole-screen effect that runs its picture
    # position through one (noise, sun on glass, SSAO) drew the frame small and upside down.
    TEX_MATRIX = re.compile(r'^glstate_matrix_texture([0-3])$')

    def cb_layout(self):
        """Registers that come from the engine: {register: ('row', base, row) | ('texrow', first float4, row) | ('vec',)} and the buffer size."""
        regs = {}
        top = 0
        for kind, reg, name in self.p.header.params + self.extra_params:
            tex = self.TEX_MATRIX.match(name) if kind == 'Matrix' else None
            if tex:
                for k in range(4):
                    regs[reg + k] = ('texrow', 32 + 4 * int(tex.group(1)), k)
            elif kind == 'Matrix':
                for k in range(4):
                    regs[reg + k] = ('row', reg, k)
                top = max(top, reg + 4)
            else:
                regs[reg] = ('vec', name)
                top = max(top, reg + 1)
        return regs, top

    def hlsl(self):
        p = self.p
        self.run()
        if self.alpha_test and not p.is_vs:
            func, ref = self.alpha_test
            if not re.match(r'^[0-9.+-]+$', ref):
                reg = self.free_reg()
                self.extra_params.append(('Float', reg, ref))
                self.consts.add(reg)
                ref = 'c%d.x' % reg
            test = {'Greater': '>', 'GEqual': '>=', 'Less': '<', 'LEqual': '<=', 'Equal': '==', 'NotEqual': '!='}.get(func)
            if test:
                self.lines.append('  if (!(oc0.w %s %s)) discard;' % (test, ref))
        if p.is_vs and not p.sm3:
            # Direct3D 9 keeps the two colours of a vs_2_0 program between 0 and 1 on their way to the
            # pixel program; Direct3D 11 does not. Without this a fade that runs below zero (the
            # bullet smoke trail) draws black on an HDR picture.
            for f in ('d0', 'd1'):
                if f in p.writes:
                    self.lines.append('  o.%s = saturate(o.%s);' % (f, f))
        fog = self.interp.fog
        if fog is not None and p.is_vs:
            self.lines.append('  o.kfog = o.pos.z;')
        elif fog is not None:
            # Fog is worked out here and the pass says "Fog { Mode Off }": the engine's own Direct3D 11
            # fog rewrites the compiled program, and on these programs that turned the picture black.
            # The plug-in feeds the two values each frame; all zeros means no fog.
            reg = self.free_reg()
            self.extra_params.append(('Vector', reg, '_KexFogParams'))
            self.consts.add(reg)
            if fog == 'global':
                self.extra_params.append(('Vector', reg + 1, '_KexFogColor'))
                self.consts.add(reg + 1)
                colour = 'c%d.xyz' % (reg + 1)
            else:
                colour = 'float3(%s)' % ', '.join(repr(float(x)) for x in fog)
            self.lines.append('  float kd = i.kfog;')
            self.lines.append('  float kf = exp2(-kd * c%d.x) * exp2(-(kd * c%d.y) * (kd * c%d.y)) * saturate(1.0 + kd * c%d.z + c%d.w);'
                              % (reg, reg, reg, reg, reg))
            self.lines.append('  oc0.xyz = lerp(%s, oc0.xyz, kf);' % colour)
        regs, top = self.cb_layout()
        out = []
        if top:
            out.append('cbuffer KexCB : register(b0) { float4 C[%d]; };\n' % top)
        if any(v[0] == 'texrow' for v in regs.values()):
            out.append('cbuffer KexTex : register(b1) { float4 T[48]; };\n')
        for unit, dim in sorted(p.samplers.items()):
            ttype = {'2D': 'Texture2D', 'CUBE': 'TextureCube', '3D': 'Texture3D'}[dim]
            stype = 'SamplerComparisonState' if unit in self.shadow_units else 'SamplerState'
            out.append('%s t%d : register(t%d); %s s%d : register(s%d);\n' % (ttype, unit, unit, stype, unit, unit))
        out.append(self.interp.struct())
        if p.is_vs:
            out.append('struct VI {\n')
            for reg, (u, ui) in sorted(p.vs_in.items()):
                sem = VS_IN_SEM.get(u)
                if sem is None:
                    raise Unsupported('vertex input ' + u)
                if u == 'texcoord' and ui == 2 and any('"tangent" TexCoord2' in b for b in p.header.binds):
                    sem, ui = 'TANGENT', 0
                out.append('  float4 v%d : %s%s;\n' % (reg, sem, ui if sem == 'TEXCOORD' else ('' if ui == 0 else ui)))
            out.append('};\n')
            out.append('V2F main(VI i) {\n  V2F o = (V2F)0;\n  float4 ofog = 0;\n  int4 a0 = 0;\n')
        else:
            sig = 'V2F i'
            if self.uses_vface:
                sig += ', bool isfront : SV_IsFrontFace'
            if self.uses_depth:
                sig += ', out float odepth_out : SV_Depth'
            out.append('float4 main(%s) : SV_Target {\n  float4 oc0 = 0;\n' % sig)
            if self.uses_vpos:
                out.append('  float4 vpos = float4(i.pos.xy - 0.5, 0, 0);\n')
            if self.uses_vface:
                out.append('  float4 vface = isfront ? 1.0 : -1.0;\n')
            if self.uses_depth:
                out.append('  float4 odepth = 0;\n')
        screen = [reg for k, reg, name in p.header.params if name == '_ScreenParams']
        consts = set(self.consts)
        if self.uses_rel:
            consts |= set(range(top)) | set(int(k[1:]) for k in p.defs)
        for reg in sorted(consts):
            key = 'c%d' % reg
            if key in p.defs:
                out.append('  const float4 %s = float4(%s);\n' % (key, ', '.join(repr(float(x)) for x in p.defs[key])))
            elif reg in regs and regs[reg][0] in ('row', 'texrow'):
                kind, b, k = regs[reg]
                ch = 'xyzw'[k]
                a = 'T' if kind == 'texrow' else 'C'
                out.append('  float4 %s = float4(%s[%d].%s, %s[%d].%s, %s[%d].%s, %s[%d].%s);\n' % (key, a, b, ch, a, b + 1, ch, a, b + 2, ch, a, b + 3, ch))
            elif reg in regs:
                if p.is_vs and reg in screen:
                    # Direct3D 9 builds add half a pixel when they work out screen positions (this
                    # parameter's z and w are 1 + 1/size). Direct3D 11 needs none.
                    out.append('  float4 %s = float4(C[%d].xy, 1.0, 1.0);\n' % (key, reg))
                else:
                    out.append('  float4 %s = C[%d];\n' % (key, reg))
            else:
                out.append('  const float4 %s = 0;\n' % key)
        if self.uses_rel:
            n = max(consts) + 1 if consts else 1
            out.append('  float4 cc[%d] = { %s };\n' % (n, ', '.join(('c%d' % k) if k in consts else 'float4(0,0,0,0)' for k in range(n))))
        for t in sorted(self.temps):
            out.append('  float4 r%d = 0;\n' % t)
        out.extend(l + '\n' for l in self.lines)
        if p.is_vs:
            out.append('  return o;\n}\n')
        else:
            if self.uses_depth:
                out.append('  odepth_out = odepth.x;\n')
            out.append('  return oc0;\n}\n')
        return ''.join(out)

    def header_lines(self):
        """The Direct3D 11 header for the translated program."""
        p = self.p
        h = []
        if p.header.keywords:
            h.append(p.header.keywords)
        h.extend(p.header.binds)
        for unit, name, dim in p.header.textures:
            h.append('SetTexture %d [%s] %s %d' % (unit, name, dim, unit))
        regs, top = self.cb_layout()
        params = p.header.params + self.extra_params
        tex = [(int(self.TEX_MATRIX.match(name).group(1)), name) for kind, reg, name in params
               if kind == 'Matrix' and self.TEX_MATRIX.match(name)]
        if top:
            h.append('ConstBuffer "%s" %d' % (self.cb_name, top * 16))
            for kind, reg, name in params:
                if not (kind == 'Matrix' and self.TEX_MATRIX.match(name)):
                    h.append('%s %d [%s]' % (kind, reg * 16, name))
        if tex:
            h.append('ConstBuffer "UnityPerDrawTexMatrices" 768')
            for i, name in sorted(set(tex)):
                h.append('Matrix %d [%s]' % (512 + 64 * i, name))
        if top:
            h.append('BindCB  "%s" 0' % self.cb_name)
        if tex:
            h.append('BindCB  "UnityPerDrawTexMatrices" 1')
        return h


def encode_dxbc(data):
    """Unity writes Direct3D 11 bytecode as text: two letters a to p for each byte, 64 to a line."""
    s = ''.join(chr(97 + (b >> 4)) + chr(97 + (b & 15)) for b in data)
    return '\n'.join(s[i:i + 64] for i in range(0, len(s), 64))


def decode_dxbc(text):
    s = ''.join(text.split())
    return bytes(((ord(s[i]) - 97) << 4) | (ord(s[i + 1]) - 97) for i in range(0, len(s), 2))

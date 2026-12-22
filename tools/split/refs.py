"""Reference graph between MainForm members (code tokens only).

An identifier counts as a reference to member X when it is a code token
equal to X's name (word-boundary by construction: whole tokens), not a
member access on another object ('.X' unless the left side is 'this' or
the class name), and not shadowed by a parameter/local of the same name in
the referencing member (then only 'this.X' counts).
"""
import collections
import re

KEYWORDS = set('''abstract as base break case catch checked class const continue
default delegate do else enum event explicit extern false finally fixed for
foreach goto if implicit in interface internal is lock namespace new null
operator out override params private protected public readonly ref return
sealed sizeof stackalloc static struct switch this throw true try typeof
unchecked unsafe using virtual volatile while yield await async var get set
add remove value where partial'''.split())
TYPE_KW = set('bool byte char decimal double float int long object sbyte short string uint ulong ushort void'.split())


def closes_generic(src, gt, floor):
    """True when sig[gt] == '>' closes a type argument list 'Name<...>'."""
    depth = 0
    q = gt
    while q > floor:
        v = src.v(q)
        if v == '>':
            depth += 1
        elif v == '<':
            depth -= 1
            if depth == 0:
                break
        elif v in (';', '{', '}', '(', ')', '=', '&&', '||'):
            return False
        q -= 1
    if q <= floor or src.v(q) != '<' or src.sig[q - 1].kind != 'ident':
        return False
    return src.skip_generic(q, gt + 2) == gt


def plain_regex_counts(src, members, names):
    """The literal method: \\bname\\b over each member's code text with
    comments and string/char literals blanked out."""
    out = []
    pats = {n: re.compile(r'\b' + re.escape(n) + r'\b') for n in names}
    for m in members:
        lo, hi = src.sig[m['a']].start, src.sig[m['b']].end
        buf = []
        for t in src.toks:
            if t.end <= lo or t.start >= hi:
                continue
            buf.append(' ' * len(t.text) if t.kind in ('comment', 'str', 'chr', 'pp') else t.text)
        code = ''.join(buf)
        c = collections.Counter()
        for n, p in pats.items():
            k = len(p.findall(code))
            if k:
                c[n] = k
        out.append(c)
    return out


def more_declarators(src, k, b, names):
    """After a declarator name at k, collect 'T a = x, b, c = y;' siblings."""
    j = k + 1
    while j < b:
        v = src.v(j)
        if v in ('(', '[', '{'):
            j = src.match[j] + 1
            continue
        if v in (';', ')', '}'):
            return
        if v == ',':
            if (j + 2 <= b and src.sig[j + 1].kind == 'ident'
                    and src.v(j + 2) in ('=', ',', ';', ')')):
                names.add(src.v(j + 1))
                j += 2
                continue
            return          # a parameter list or an argument list: stop
        j += 1


def local_names(src, a, b):
    """Parameter and local names declared inside member tokens a..b."""
    names = set()
    for k in range(a + 1, b):
        t = src.sig[k]
        if t.kind != 'ident' or t.text in KEYWORDS and t.text != 'value':
            continue
        nxt = src.v(k + 1) if k + 1 <= b else ''
        prev = src.sig[k - 1]
        # lambda single param:  x => ...
        if nxt == '=>' and prev.text not in ('.',):
            names.add(t.text)
            continue
        if nxt not in ('=', ';', ',', ')', 'in', '=>'):
            continue
        # declared after a type: ident / keyword type / '>' / ']' / '?'
        declared = False
        if prev.kind == 'ident':
            if prev.text in KEYWORDS and prev.text not in ('var',) and prev.text not in TYPE_KW:
                if prev.text not in ('out', 'ref', 'params'):
                    continue
            if prev.text in ('out', 'ref'):
                continue        # 'out x' in C# 5 is an argument, not a declaration
            declared = True
        elif prev.text == '>' and closes_generic(src, k - 1, a):
            declared = True                     # 'List<int> x'
        elif prev.text == ']' and all(src.v(x) == ',' for x in range(src.match[k - 1] + 1, k - 1)):
            declared = True                     # 'int[] x', 'int[,] x'
        elif prev.text == '?' and k >= 2 and src.sig[k - 2].kind == 'ident':
            declared = True                     # 'int? x'
        if declared:
            names.add(t.text)
            if nxt in ('=', ','):
                more_declarators(src, k, b, names)
    # lambda parameter lists: ( a , b ) =>
    for k in range(a, b):
        if src.v(k) == '=>' and src.v(k - 1) == ')':
            o = src.match[k - 1]
            for x in range(o + 1, k - 1):
                if src.sig[x].kind == 'ident' and src.v(x + 1) in (',', ')'):
                    names.add(src.v(x))
    return names


def build(src, members, cname, names=None):
    """refs[i][name] = count of references from member i to member name.

    names: the names to look for, when they are another file's members (the
    members of MainForm declared in Program.cs, looked for from Shell.cs);
    by default the names of members themselves."""
    name_to_idx = collections.defaultdict(list)
    for i, m in enumerate(members):
        for n in m['names']:
            name_to_idx[n].append(i)
    if names is not None:
        name_to_idx = dict((n, []) for n in names)
    refs = []
    writes = []
    assign_ops = {'=', '+=', '-=', '*=', '/=', '%=', '&=', '|=', '^=', '<<=', '++', '--'}
    for i, m in enumerate(members):
        own = set(m['names'])
        shadow = local_names(src, m['a'], m['b']) - own if m['kind'] in (
            'method', 'ctor', 'property', 'extern-method', 'static-ctor', 'operator', 'indexer') else set()
        c = collections.Counter()
        wr = collections.Counter()
        writes.append(wr)
        for k in range(m['a'], m['b'] + 1):
            t = src.sig[k]
            if t.kind != 'ident' or t.text not in name_to_idx:
                continue
            if t.text in own and m['kind'] not in ('method', 'ctor', 'property'):
                continue            # a field's own declarator
            prev = src.v(k - 1) if k > 0 else ''
            qualified = False
            if prev == '.':
                left = src.v(k - 2)
                if left not in ('this', cname):
                    continue
                qualified = True
            if t.text in shadow and not qualified:
                continue
            # the declaring name of a method itself
            if t.text in own and k < m['term'] and m['kind'] in ('method', 'ctor', 'property'):
                continue
            c[t.text] += 1
            nxt = src.v(k + 1) if k + 1 <= m['b'] else ''
            before = src.v(k - 3) if qualified else prev
            if nxt in assign_ops or before in ('++', '--', 'ref', 'out'):
                wr[t.text] += 1
        refs.append(c)
    build.writes = writes
    return name_to_idx, refs

"""Member map of src/Program.cs for the MainForm partial-class split.

usage: python -X utf8 members.py <path-to-Program.cs> <out-dir> [label]

Writes: members.tsv, MAP.md, gaps.tsv, fieldrefs.tsv, refdiffs.tsv, review.txt,
check.txt. Read-only on the source file.

parse() and integrity() are shared with split_mainform.py and check_split.py:
one parser, one set of checks, so the map, the split and the proof read the
file the same way.
"""
import collections
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from csparse import Source, ParseError, MODIFIERS, TYPE_KEYWORDS  # noqa: E402

TRAILING_PP = re.compile(r'^\s*#\s*(pragma\s+warning\s+restore|endregion|endif)\b')
FORM_BASE = re.compile(r':\s*(?:System\.Windows\.Forms\.)?Form\b')


# ------------------------------------------------------------------ helpers
def collapse(src, a_off, b_off):
    """Source text in [a_off, b_off) without comments/pp, whitespace collapsed."""
    parts = []
    for t in src.toks:
        if t.end <= a_off or t.start >= b_off:
            continue
        if t.kind in ('comment', 'pp'):
            parts.append(' ')
            continue
        if t.kind in ('ws', 'nl'):
            parts.append(' ')
            continue
        parts.append(t.text)
    return re.sub(r'\s+', ' ', ''.join(parts)).strip()


def line_flags(src):
    n = len(src.line_starts)
    has_code = [False] * (n + 2)
    has_comment = [False] * (n + 2)
    pp = [None] * (n + 2)
    for t in src.toks:
        if t.kind in ('ws', 'nl'):
            continue
        l1 = src.line_of(t.start)
        l2 = src.line_of(max(t.start, t.end - 1))
        if t.kind == 'comment':
            for l in range(l1, l2 + 1):
                has_comment[l] = True
        elif t.kind == 'pp':
            pp[l1] = t.text
        else:
            for l in range(l1, l2 + 1):
                has_code[l] = True
    return has_code, has_comment, pp


def skip_type(src, k, hi):
    if k >= hi or not src.is_ident(k):
        return None
    k += 1
    while k < hi:
        if src.v(k) == '<':
            g = src.skip_generic(k, hi)
            if g is None:
                break
            k = g + 1
            continue
        if src.v(k) in ('.', '::') and k + 1 < hi and src.is_ident(k + 1):
            k += 2
            continue
        break
    while k < hi and src.v(k) in ('?', '*'):
        k += 1
    while k < hi and src.v(k) == '[':
        k = src.match[k] + 1
    return k


def describe(src, a, b, class_name, nested):
    """Kind, names, signature, param count of member tokens a..b inclusive."""
    k = a
    while src.v(k) == '[':
        k = src.match[k] + 1
    first = k
    j, term = k, None
    while j <= b:
        t = src.sig[j]
        if t.kind == 'punct' and t.text in ('(', '['):
            j = src.match[j] + 1
            continue
        if t.kind == 'punct' and t.text in ('{', ';', '=', '=>'):
            term = j
            break
        if t.text == '<' and j > first and src.is_ident(j - 1):
            g = src.skip_generic(j, b + 1)
            if g is not None:
                j = g + 1
                continue
        j += 1
    if term is None:
        raise ParseError('no header end for member at line %d' % src.line_of(src.sig[a].start))
    mods = []
    m = first
    while m < term and src.is_ident(m) and src.v(m) in MODIFIERS:
        mods.append(src.v(m))
        m += 1
    head_idents = [src.v(x) for x in range(m, term) if src.is_ident(x)]
    names, params = [], ''
    sig_end_off = src.sig[term].start
    r0 = src.v(m)

    # top-level '(' in the header
    paren = None
    x = m
    while x < term:
        if src.v(x) == '(':
            paren = x
            break
        if src.v(x) == '[':
            x = src.match[x] + 1
            continue
        if src.v(x) == '<' and x > m and src.is_ident(x - 1):
            g = src.skip_generic(x, term)
            if g is not None:
                x = g + 1
                continue
        x += 1

    def count_params(open_idx):
        close = src.match[open_idx]
        if close == open_idx + 1:
            return 0
        return len(src.split_top_commas(open_idx + 1, close))

    def name_before(p):
        q = p - 1
        if src.v(q) == '>':
            # generic method: walk back to the matching '<'
            depth = 0
            while q > m:
                if src.v(q) == '>':
                    depth += 1
                elif src.v(q) == '<':
                    depth -= 1
                    if depth == 0:
                        break
                q -= 1
            q -= 1
        parts = [src.v(q)]
        while q - 2 >= m and src.v(q - 1) == '.' and src.is_ident(q - 2):
            parts.insert(0, src.v(q - 2))
            q -= 2
        return '.'.join(parts), q

    if r0 in TYPE_KEYWORDS:
        kind = ('nested-' if nested else '') + r0
        names = [src.v(m + 1)]
        sig_end_off = src.sig[term].start
    elif r0 == 'delegate':
        kind = ('nested-' if nested else '') + 'delegate'
        nm, _ = name_before(paren)
        names = [nm]
        params = count_params(paren)
    elif 'event' in mods:
        kind = 'event'
        if src.v(term) == '{':
            names = [head_idents[-1]]
        else:
            te = skip_type(src, m, b)
            for (p0, p1) in src.split_top_commas(te, b):
                names.append(src.v(p0))
    elif 'const' in mods:
        kind = 'const'
        te = skip_type(src, m, b)
        for (p0, p1) in src.split_top_commas(te, b):
            names.append(src.v(p0))
    elif 'operator' in head_idents:
        kind = 'operator'
        oi = [x for x in range(m, term) if src.v(x) == 'operator'][0]
        names = ['operator' + ''.join(src.v(x) for x in range(oi + 1, paren))]
        params = count_params(paren)
    elif any(src.v(x) == 'this' and x + 1 < term and src.v(x + 1) == '[' for x in range(m, term)):
        kind = 'indexer'
        ti = [x for x in range(m, term) if src.v(x) == 'this' and src.v(x + 1) == '['][0]
        names = ['this[]']
        close = src.match[ti + 1]
        params = len(src.split_top_commas(ti + 2, close)) if close > ti + 2 else 0
    elif paren is not None:
        nm, q = name_before(paren)
        if q - 1 >= m and src.v(q - 1) == '~':
            kind = 'destructor'
            nm = '~' + nm
        elif nm == class_name and q == m:
            kind = 'static-ctor' if 'static' in mods else 'ctor'
        else:
            kind = 'extern-method' if 'extern' in mods else 'method'
        names = [nm]
        params = count_params(paren)
    elif src.v(term) == '{':
        kind = 'property'
        names = [head_idents[-1]]
    else:
        kind = 'field'
        te = skip_type(src, m, b)
        if te is None:
            raise ParseError('cannot read field type at line %d' % src.line_of(src.sig[a].start))
        for (p0, p1) in src.split_top_commas(te, b):
            names.append(src.v(p0))

    # signature
    if kind in ('field', 'const') or (kind == 'event' and src.v(term) != '{'):
        te = skip_type(src, m, b)
        prefix = collapse(src, src.sig[first].start, src.sig[te].start)
        decls = src.split_top_commas(te, b)
        sig = prefix + ' ' + ', '.join(src.v(p0) for (p0, p1) in decls)
        if len(decls) == 1 and decls[0][1] > decls[0][0] + 1:
            init = collapse(src, src.sig[decls[0][0] + 1].start, src.sig[b].start)
            sig += ' ' + (init if len(init) <= 70 else init[:67] + '...')
        elif any(p1 > p0 + 1 for (p0, p1) in decls):
            sig += ' (with initializers)'
    else:
        sig = collapse(src, src.sig[first].start, sig_end_off)
    return {
        'kind': kind, 'names': names, 'mods': mods, 'sig': sig,
        'params': params, 'first': first, 'term': term,
    }


# ----------------------------------------------------------------- parsing
def find_namespace_body(src):
    for k, t in enumerate(src.sig):
        if t.kind == 'ident' and t.text == 'namespace':
            j = k + 1
            while src.v(j) != '{':
                j += 1
            return j, src.match[j]
    raise ParseError('no namespace')


def attach_lines(src, spans, floor_line, ceil_line, flags):
    """Turn token spans into line ranges with leading comments/attributes."""
    has_code, has_comment, pp = flags
    out = []
    prev_end = floor_line
    for (a, b) in spans:
        L = src.line_of(src.sig[a].start)
        s = L
        while s - 1 > prev_end and not has_code[s - 1] and (
                has_comment[s - 1] or (pp[s - 1] is not None and not TRAILING_PP.match(pp[s - 1]))):
            s -= 1
        E = src.line_of(src.sig[b].end - 1)
        for t in src.toks:
            if t.kind == 'comment' and src.line_of(t.start) == E and src.line_of(t.end - 1) > E:
                E = src.line_of(t.end - 1)
        while E + 1 < ceil_line and pp[E + 1] is not None and TRAILING_PP.match(pp[E + 1]) \
                and not has_code[E + 1]:
            E += 1
        out.append((s, E, L))
        prev_end = E
    return out


def byte_lines(data):
    """The file's lines as bytes, each with its own line ending."""
    blines = re.split(b'(?<=\n)', data)
    if blines and blines[-1] == b'':
        blines = blines[:-1]
    return blines


class Parsed(object):
    """One C# file holding exactly one class derived from Form, read down to
    that class's members and their line ranges (1-based, inclusive, leading
    comment/attribute/#pragma lines included)."""

    def __init__(self, data):
        self.data = data
        self.text = data.decode('utf-8')
        self.src = src = Source(self.text)
        self.flags = line_flags(src)
        self.blines = byte_lines(data)
        self.nlines = len(src.line_starts) - (1 if self.text.endswith('\n') else 0)

        self.ns_open, self.ns_close = find_namespace_body(src)
        top_spans = src.split_members(self.ns_open + 1, self.ns_close)
        top_lines = attach_lines(src, top_spans, src.line_of(src.sig[self.ns_open].start),
                                 src.line_of(src.sig[self.ns_close].start), self.flags)
        self.top = []
        for (a, b), (s, e, L) in zip(top_spans, top_lines):
            d = describe(src, a, b, None, False)
            self.top.append(dict(d, start=s, end=e, code_start=L, a=a, b=b))

        forms = [t for t in self.top if t['kind'] == 'class' and FORM_BASE.search(t['sig'])]
        if len(forms) != 1:
            raise ParseError('expected one Form class, found %d' % len(forms))
        self.form = form = forms[0]
        self.cname = form['names'][0]
        k = form['first']
        while src.v(k) != '{':
            k += 1
        self.c_open, self.c_close = k, src.match[k]
        # the class keyword of the Form class, for the 'partial' edit
        k = form['first']
        while src.v(k) != 'class':
            k += 1
        self.class_kw = k
        self.decl_line = src.line_of(src.sig[k].start)
        self.open_line = src.line_of(src.sig[self.c_open].start)
        self.close_line = src.line_of(src.sig[self.c_close].start)
        self.body_first = self.open_line + 1
        self.body_last = self.close_line - 1

        mspans = src.split_members(self.c_open + 1, self.c_close)
        mlines = attach_lines(src, mspans, self.open_line, self.close_line, self.flags)
        self.members = []
        for (a, b), (s, e, L) in zip(mspans, mlines):
            d = describe(src, a, b, self.cname, True)
            self.members.append(dict(d, start=s, end=e, code_start=L, a=a, b=b))

    def lines(self, a, b):
        """Bytes of lines a..b inclusive (1-based)."""
        return b''.join(self.blines[a - 1:b])

    def is_partial(self):
        return 'partial' in self.form['mods']


def parse(data):
    return Parsed(data)


def part_members(data, cname):
    """Another file's part of the partial class cname (Shell.cs, Page.*.cs:
    'partial class MainForm', no base named): (src, members), the members as
    describe() gives them plus their token spans a, b. (None, []) when the
    file holds no such part."""
    src = Source(data.decode('utf-8'))
    ns_open, ns_close = find_namespace_body(src)
    out = []
    for (a, b) in src.split_members(ns_open + 1, ns_close):
        d = describe(src, a, b, None, False)
        if d['kind'] != 'class' or d['names'] != [cname] or 'partial' not in d['mods']:
            continue
        k = d['first']
        while src.v(k) != '{':
            k += 1
        for (ma, mb) in src.split_members(k + 1, src.match[k]):
            out.append(dict(describe(src, ma, mb, cname, True), a=ma, b=mb))
    return (src, out) if out else (None, [])


def member_key(m):
    """The name a member is mapped by: the first declarator of a field
    statement, the shared name of an overload group."""
    return m['names'][0]


# ----------------------------------------------------------------- checks
PP_PAIRS = [(re.compile(r'^\s*#\s*if\b'), re.compile(r'^\s*#\s*endif\b')),
            (re.compile(r'^\s*#\s*region\b'), re.compile(r'^\s*#\s*endregion\b')),
            (re.compile(r'^\s*#\s*pragma\s+warning\s+disable\b'),
             re.compile(r'^\s*#\s*pragma\s+warning\s+restore\b'))]


def pp_groups(p):
    """The #if/#region/#pragma warning pairs of the class body, matched in
    member order. Returns (groups, unbalanced): groups is
    [(first member index, last member index, opener line)] for every pair that
    opens in one member and closes in a later one - a run of members a split
    must keep whole, in one file and in order, or the pair would be cut;
    unbalanced lists the lines of closers without an opener and of openers
    never closed."""
    has_code, has_comment, pp = p.flags
    groups, unbalanced = [], []
    for (opener, closer) in PP_PAIRS:
        stack = []
        for i, m in enumerate(p.members):
            for l in range(m['start'], m['end'] + 1):
                if pp[l] is None:
                    continue
                if opener.match(pp[l]):
                    stack.append((i, l))
                elif closer.match(pp[l]):
                    if not stack:
                        unbalanced.append(l)
                        continue
                    i0, l0 = stack.pop()
                    if i0 != i:
                        groups.append((i0, i, l0))
        unbalanced.extend(l for (_, l) in stack)
    groups.sort(key=lambda g: g[2])
    return groups, sorted(unbalanced)


def groups_parted(p, targets):
    """The pp groups (pp_groups) whose members would land in more than one
    file under targets (one file name per member, in member order)."""
    groups, _ = pp_groups(p)
    out = []
    for (a, b, line) in groups:
        files = sorted(set(targets[a:b + 1]))
        if len(files) > 1:
            out.append('the pair opening at line %d spans %s..%s, which would go to %s'
                       % (line, member_key(p.members[a]), member_key(p.members[b]), ', '.join(files)))
    return out


def integrity(p):
    """The checks a split may rely on. Returns [(label, ok, detail)].

    The byte-for-byte rebuild alone proves little about boundaries (any
    ordered partition of the lines passes it); what carries the weight is
    that no code and no preprocessor line lies outside a member, that every
    significant token of the class is inside one, that each member's text
    parses on its own as the same one member, and that every #if/#region/
    #pragma pair is balanced - one that spans several members is a group
    (pp_groups) the split keeps whole in one file (groups_parted)."""
    src = p.src
    has_code, has_comment, pp = p.flags
    out = []

    # 1. ordered, non-overlapping, inside the class body
    ok, prev, bad = True, p.body_first - 1, ''
    for m in p.members:
        if not (m['start'] > prev and m['end'] >= m['start']):
            ok, bad = False, '%s %d-%d (previous ends %d)' % (m['names'][0], m['start'], m['end'], prev)
            break
        prev = m['end']
    if p.members and p.members[-1]['end'] > p.body_last:
        ok, bad = False, 'the last member runs past the class body'
    out.append(('member ranges are ordered, apart and inside the class body %d-%d'
                % (p.body_first, p.body_last), ok, bad))

    # 2. every significant token of the body is inside exactly one member span
    total = p.c_close - p.c_open - 1
    inside = sum(m['b'] - m['a'] + 1 for m in p.members)
    out.append(('significant tokens of the class body inside member spans: %d of %d' % (inside, total),
                inside == total, ''))

    # 3. byte-for-byte reconstruction, member texts fetched by name key
    by_key = collections.OrderedDict()
    occ = collections.Counter()
    for m in p.members:
        key = (member_key(m), occ[member_key(m)])
        occ[member_key(m)] += 1
        by_key[key] = p.lines(m['start'], m['end'])
    parts = [p.lines(1, p.body_first - 1)]
    cursor = p.body_first
    occ2 = collections.Counter()
    gap_lines = []
    for m in p.members:
        if m['start'] > cursor:
            parts.append(p.lines(cursor, m['start'] - 1))
            gap_lines.extend(range(cursor, m['start']))
        key = (member_key(m), occ2[member_key(m)])
        occ2[member_key(m)] += 1
        parts.append(by_key[key])
        cursor = m['end'] + 1
    if cursor <= p.body_last:
        parts.append(p.lines(cursor, p.body_last))
        gap_lines.extend(range(cursor, p.body_last + 1))
    parts.append(p.lines(p.body_last + 1, len(p.blines)))
    out.append(('byte-for-byte reconstruction from the member texts', b''.join(parts) == p.data, ''))

    # 4. outside the members: blank lines and comments only
    code = [l for l in gap_lines if has_code[l]]
    pps = [l for l in gap_lines if pp[l] is not None]
    out.append(('lines of the class body outside every member hold no code (%d) and no #directive (%d)'
                % (len(code), len(pps)), not code and not pps,
                ', '.join(str(l) for l in (code + pps)[:10])))

    # 5. #if/#region/#pragma warning pairs are balanced; a pair that spans
    #    several members makes them a group the split may not part
    groups, unbalanced = pp_groups(p)
    out.append(('every #if/#region/#pragma warning pair is balanced; %d span several members '
                '(groups a split keeps whole)%s' % (
                    len(groups), (': ' + '; '.join('%s..%s' % (member_key(p.members[a]), member_key(p.members[b]))
                                                   for (a, b, _) in groups)) if groups else ''),
                not unbalanced, ', '.join(str(l) for l in unbalanced[:10])))

    # 6. each member's text alone is one member of the same kind and names
    bad = []
    for m in p.members:
        snippet = p.lines(m['start'], m['end']).decode('utf-8')
        try:
            s2 = Source(snippet)
            spans = s2.split_members(0, len(s2.sig))
            if len(spans) != 1:
                bad.append('%s: %d members' % (member_key(m), len(spans)))
                continue
            d = describe(s2, spans[0][0], spans[0][1], p.cname, True)
            if d['kind'] != m['kind'] or d['names'] != m['names']:
                bad.append('%s: re-parsed as %s %s' % (member_key(m), d['kind'], d['names']))
        except Exception as e:  # noqa: BLE001
            bad.append('%s: %s' % (member_key(m), e))
    out.append(('each member text parses alone as the same one member (%d)' % len(p.members),
                not bad, '; '.join(bad[:10])))
    return out


def integrity_ok(p):
    rows = integrity(p)
    return all(ok for (_, ok, _) in rows), rows


def main():
    import themes  # the map's outputs; split_mainform.py does not need them
    path, outdir = sys.argv[1], sys.argv[2]
    themes.LABEL = sys.argv[3] if len(sys.argv) > 3 else ''
    p = parse(open(path, 'rb').read())
    for (label, ok, detail) in integrity(p):
        print('%s %s%s' % ('PASS' if ok else 'FAIL', label, (' - ' + detail) if detail else ''))
    os.makedirs(outdir, exist_ok=True)
    themes.run(p.src, p.data, p.text, p.nlines, p.top, p.form, p.cname, p.c_open, p.c_close,
               p.members, p.flags, outdir)


if __name__ == '__main__':
    main()

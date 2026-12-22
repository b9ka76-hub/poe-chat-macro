"""Splits the MainForm class out of src\\Program.cs into partial files, by the map.

usage: python -X utf8 split_mainform.py <poe-chat-macro folder> [--map <tsv>] [--dry-run]

Code moved only. Each member's text - with the blank and comment lines above
it, which travel with the member below them - is cut out of Program.cs and
written, byte for byte and in its original order, into the file the map names
(by default mainform-map.tsv beside this script). Program.cs keeps everything
else where it was; its MainForm declaration gains 'partial'. A new file is
Program.cs's using block and namespace line, the same class declaration, the
members and the two closing braces: UTF-8 with a BOM when Program.cs has one,
with Program.cs's own line endings.

A member that is not in the map stays where it is: that is how a branch cut
before the split is carried across - run this on it, then merge.
Deterministic, and idempotent: on a tree that is already split nothing moves
and nothing is written.

Exit codes: 0 done (or nothing to do); 2 refused, Program.cs does not parse
into members that rebuild it byte for byte (members.integrity), its header
cannot be copied, or the map would part the members a #pragma/#if/#region
pair spans (members.pp_groups); 3 refused, a file it would create exists already; 4 the
written files did not read back as the same members - everything was put
back as it was.
"""
import argparse
import collections
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import members as mm  # noqa: E402

PROGRAM = 'src\\Program.cs'
PART = re.compile(r'^src\\MainForm\.[A-Za-z]+\.cs$')
BOM = b'\xef\xbb\xbf'


def native(rel):
    return rel.replace('\\', os.sep)


def load_map(path):
    rows = collections.OrderedDict()
    with open(path, encoding='utf-8') as f:
        lines = f.read().splitlines()
    if not lines or lines[0].split('\t') != ['member', 'file']:
        raise SystemExit('%s: the first line must be "member<TAB>file"' % path)
    for ln, line in enumerate(lines[1:], 2):
        if not line.strip():
            continue
        parts = line.split('\t')
        if len(parts) != 2:
            raise SystemExit('%s line %d: two columns expected' % (path, ln))
        name, fn = parts
        if name in rows:
            raise SystemExit('%s line %d: %s is listed twice' % (path, ln, name))
        if fn != PROGRAM and not PART.match(fn):
            raise SystemExit('%s line %d: %s is not Program.cs or src\\MainForm.<Part>.cs' % (path, ln, fn))
        rows[name] = fn
    return rows


def strip_bom(b):
    return b[len(BOM):] if b.startswith(BOM) else b


def is_blank(line):
    return line.strip() == b''


def header_lines(p):
    """Program.cs's using block through the namespace's opening brace line:
    what every new part starts with. Refuses anything but using directives
    before the namespace (an [assembly: ...] copied twice would not build)."""
    src = p.src
    k, first_using = 0, None
    while src.v(k) != 'namespace':
        if src.v(k) != 'using':
            raise SystemExit('refused: something other than using directives precedes the namespace '
                             '(line %d)' % src.line_of(src.sig[k].start))
        if first_using is None:
            first_using = k
        while src.v(k) != ';':
            k += 1
        k += 1
    if first_using is None:
        raise SystemExit('refused: Program.cs has no using block to copy')
    a = src.line_of(src.sig[first_using].start)
    b = src.line_of(src.sig[p.ns_open].start)
    return a, b


def class_head(p):
    """The class declaration's lines (after any attribute lines) through its
    opening brace, with 'partial' in front of 'class'."""
    src = p.src
    a = src.line_of(src.sig[p.form['first']].start)
    head = []
    for l in range(a, p.open_line + 1):
        line = p.blines[l - 1]
        if l == p.decl_line and not p.is_partial():
            # offsets count characters of the decoded text, a BOM included
            text = line.decode('utf-8')
            col = src.sig[p.class_kw].start - src.line_starts[l - 1]
            line = (text[:col] + 'partial ' + text[col:]).encode('utf-8')
        head.append(strip_bom(line))
    return b''.join(head)


def plan(p, mp):
    """Which member goes where, as chunks: a member with the gap lines above it."""
    targets, unknown = [], []
    for m in p.members:
        fn = mp.get(mm.member_key(m))
        if fn is None:
            unknown.append(mm.member_key(m))
            fn = PROGRAM
        targets.append(fn)
    chunks = []
    cursor = p.body_first
    for m in p.members:
        chunks.append((cursor, m['end']))
        cursor = m['end'] + 1
    tail = (cursor, p.body_last)
    return targets, unknown, chunks, tail


def build(p, targets, chunks, tail):
    """The new Program.cs and the new parts, as bytes."""
    bom = BOM if p.data.startswith(BOM) else b''
    ha, hb = header_lines(p)
    header = strip_bom(p.lines(ha, hb))
    head = class_head(p)
    footer = strip_bom(p.lines(p.close_line, p.close_line)) + \
        p.lines(p.src.line_of(p.src.sig[p.ns_close].start), p.src.line_of(p.src.sig[p.ns_close].start))

    kept, parts = [], collections.OrderedDict()
    for (a, b), fn in zip(chunks, targets):
        if fn == PROGRAM:
            kept.append(p.lines(a, b))
        else:
            parts.setdefault(fn, []).append(p.lines(a, b))
    if tail[0] <= tail[1]:
        kept.append(p.lines(tail[0], tail[1]))

    # Program.cs: everything before the class head, the head with 'partial',
    # the members it keeps, and everything from the class's closing brace on
    first_head = p.src.line_of(p.src.sig[p.form['first']].start)
    program = (p.lines(1, first_head - 1) + (bom if first_head == 1 else b'') + head
               + b''.join(kept) + p.lines(p.close_line, len(p.blines)))

    files = collections.OrderedDict()
    for fn in sorted(parts):
        body = b''.join(parts[fn])
        # the first chunk's blank lines would only push the first member down
        lines = mm.byte_lines(body)
        while lines and is_blank(lines[0]):
            lines.pop(0)
        files[fn] = bom + header + head + b''.join(lines) + footer
    return program, files


def read_back(p_old, targets, program, files):
    """The written texts must parse, pass the same checks, and hold exactly
    the members the plan put in them, byte for byte and in order."""
    problems = []
    want = collections.defaultdict(list)
    for m, fn in zip(p_old.members, targets):
        want[fn].append(p_old.lines(m['start'], m['end']))
    for fn, data in [(PROGRAM, program)] + list(files.items()):
        try:
            q = mm.parse(data)
        except Exception as e:  # noqa: BLE001
            problems.append('%s does not parse: %s' % (fn, e))
            continue
        ok, rows = mm.integrity_ok(q)
        if not ok:
            problems.extend('%s: %s %s' % (fn, label, detail) for (label, good, detail) in rows if not good)
        got = [q.lines(m['start'], m['end']) for m in q.members]
        if got != want[fn]:
            problems.append('%s holds %d member texts, the plan %d (or another order or text)'
                            % (fn, len(got), len(want[fn])))
    return problems


def main():
    ap = argparse.ArgumentParser(description='Split MainForm into partial files by the map.')
    ap.add_argument('folder', help='a poe-chat-macro folder (the one holding src\\Program.cs)')
    ap.add_argument('--map', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), 'mainform-map.tsv'))
    ap.add_argument('--dry-run', action='store_true', help='say what would move; write nothing')
    args = ap.parse_args()

    prog_path = os.path.join(args.folder, native(PROGRAM))
    data = open(prog_path, 'rb').read()
    try:
        p = mm.parse(data)
    except Exception as e:  # noqa: BLE001
        print('refused: %s does not parse: %s' % (prog_path, e))
        return 2
    ok, rows = mm.integrity_ok(p)
    for (label, good, detail) in rows:
        print('%s %s%s' % ('PASS' if good else 'FAIL', label, (' - ' + detail) if detail else ''))
    if not ok:
        print('refused: the members of %s do not rebuild it; nothing was written' % prog_path)
        return 2

    mp = load_map(args.map)
    targets, unknown, chunks, tail = plan(p, mp)
    parted = mm.groups_parted(p, targets)
    if parted:
        print('refused: the map would cut a #pragma/#if/#region pair; nothing was written:')
        for x in parted:
            print('  ' + x)
        return 2
    known = set(mm.member_key(m) for m in p.members)
    absent = [n for n in mp if n not in known]
    if unknown:
        print('not in the map, staying where they are (%d): %s' % (len(unknown), ', '.join(unknown)))
    if absent:
        print('in the map but not in Program.cs (%d) - moved already, or gone on this branch' % len(absent))

    moving = collections.Counter(fn for fn in targets if fn != PROGRAM)
    if not moving:
        print('nothing to move: no file written')
        return 0
    try:
        program, files = build(p, targets, chunks, tail)
    except SystemExit as e:
        print(e)
        return 2
    there = [fn for fn in files if os.path.exists(os.path.join(args.folder, native(fn)))]
    if there:
        print('refused: %s exist(s) already, and Program.cs still holds members the map sends there. '
              'Nothing was written.' % ', '.join(there))
        return 3

    problems = read_back(p, targets, program, files)
    if problems:
        print('refused: the split would not read back as the same members:')
        for x in problems:
            print('  ' + x)
        return 4

    for fn in [PROGRAM] + list(files):
        n = moving[fn] if fn != PROGRAM else targets.count(PROGRAM)
        out = program if fn == PROGRAM else files[fn]
        print('%-28s %5d lines  %3d members%s' % (fn, out.count(b'\n'), n,
                                                  ' (kept)' if fn == PROGRAM else ''))
    if args.dry_run:
        print('dry run: nothing written')
        return 0

    written = []
    try:
        for fn, out in files.items():
            path = os.path.join(args.folder, native(fn))
            with open(path + '.split-tmp', 'wb') as f:
                f.write(out)
            os.replace(path + '.split-tmp', path)
            written.append(path)
        with open(prog_path + '.split-tmp', 'wb') as f:
            f.write(program)
        os.replace(prog_path + '.split-tmp', prog_path)
    except Exception:
        for path in written:
            os.remove(path)
        with open(prog_path, 'wb') as f:
            f.write(data)
        raise

    # read what is on disk, not what was meant to be
    on_disk = collections.OrderedDict((fn, open(os.path.join(args.folder, native(fn)), 'rb').read()) for fn in files)
    problems = read_back(p, targets, open(prog_path, 'rb').read(), on_disk)
    if problems:
        for path in written:
            os.remove(path)
        with open(prog_path, 'wb') as f:
            f.write(data)
        print('the written files did not read back; Program.cs restored, the parts removed:')
        for x in problems:
            print('  ' + x)
        return 4
    print('split: %d members moved into %d files' % (sum(moving.values()), len(files)))
    return 0


if __name__ == '__main__':
    sys.exit(main())

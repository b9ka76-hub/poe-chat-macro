"""Proves a MainForm split moved code and changed nothing else.

usage: python -X utf8 check_split.py <old Program.cs> <poe-chat-macro folder> [--map <tsv>]

<old Program.cs> is the file before the split (git show <commit>:poe-chat-macro/src/Program.cs).
Compared with src\\Program.cs and every src\\MainForm.*.cs of the folder:

 1. each file parses, and its members rebuild it byte for byte (members.integrity);
 2. every member text of the old file occurs exactly once across the new files,
    byte-identical, and the new files hold no other member;
 3. each member sits where the map says (a member it does not name: Program.cs),
    and within each file in the old order;
 4. walking the old class body chunk by chunk (a member with the blank and comment
    lines above it), every chunk is found whole, in order, in its file - the one
    allowance being blank lines dropped above a new file's first member;
 5. Program.cs outside the moved chunks is the old file, but for 'partial ' put in
    front of 'class' in the MainForm declaration (no change at all when the old
    declaration had it already);
 6. a new file is the old using block and namespace line, the old class
    declaration with 'partial', the members, the old class and namespace closing
    lines - and nothing else (BOM and line endings as the old file's);
 7. without the parser: the old file's lines, as a multiset, are exactly the new
    files' lines minus the shells and the 'partial' edit, plus the dropped blanks;
 8. without the parser: a line diff of old and new Program.cs only deletes lines,
    but for the one declaration line it changes (none when it was partial already);
 9. every #if/#region/#pragma pair of the old file that spans several members
    (members.pp_groups) is found whole - its lines from the first member to the
    last, byte for byte - in exactly one new file.
Exit 0 when every check passes.
"""
import argparse
import collections
import difflib
import glob
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import members as mm  # noqa: E402

PROGRAM = 'src\\Program.cs'
BOM = b'\xef\xbb\xbf'
results = []


def check(label, ok, detail=''):
    results.append((label, bool(ok), detail))
    print('%s %s%s' % ('PASS' if ok else 'FAIL', label, (' - ' + detail) if detail else ''))
    return ok


def load_map(path):
    mp = {}
    lines = open(path, encoding='utf-8').read().splitlines()
    for line in lines[1:]:
        if line.strip():
            name, fn = line.split('\t')
            mp[name] = fn
    return mp


def is_blank(b):
    return b.strip() == b''


def chunks_of(p):
    """(gap lines + member lines) per member, then the tail of the body."""
    out, cursor = [], p.body_first
    for m in p.members:
        out.append((mm.member_key(m), p.lines(cursor, m['end'])))
        cursor = m['end'] + 1
    tail = p.lines(cursor, p.body_last) if cursor <= p.body_last else b''
    return out, tail


def drop_leading_blanks(b):
    lines = mm.byte_lines(b)
    while lines and is_blank(lines[0]):
        lines.pop(0)
    return b''.join(lines)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('old')
    ap.add_argument('folder')
    ap.add_argument('--map', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), 'mainform-map.tsv'))
    args = ap.parse_args()

    old_data = open(args.old, 'rb').read()
    new_paths = collections.OrderedDict()
    new_paths[PROGRAM] = os.path.join(args.folder, 'src', 'Program.cs')
    for path in sorted(glob.glob(os.path.join(args.folder, 'src', 'MainForm.*.cs'))):
        new_paths['src\\' + os.path.basename(path)] = path
    new_data = collections.OrderedDict((fn, open(path, 'rb').read()) for fn, path in new_paths.items())
    mp = load_map(args.map)

    # 1 ---------------------------------------------------------------
    old = mm.parse(old_data)
    ok, rows = mm.integrity_ok(old)
    check('1. the old Program.cs parses into %d members that rebuild it' % len(old.members), ok,
          '; '.join(l for (l, g, d) in rows if not g))
    new = collections.OrderedDict()
    for fn, data in new_data.items():
        q = mm.parse(data)
        ok, rows = mm.integrity_ok(q)
        check('1. %s parses into %d members that rebuild it' % (fn, len(q.members)), ok,
              '; '.join(l for (l, g, d) in rows if not g))
        new[fn] = q

    # 2 ---------------------------------------------------------------
    old_texts = collections.Counter(old.lines(m['start'], m['end']) for m in old.members)
    new_texts = collections.Counter()
    where = {}
    for fn, q in new.items():
        for m in q.members:
            t = q.lines(m['start'], m['end'])
            new_texts[t] += 1
            where.setdefault(t, []).append(fn)
    once = all(new_texts[t] == 1 for t in old_texts) and all(c == 1 for c in old_texts.values())
    check('2. every one of the %d old member texts occurs exactly once across the new files, byte-identical'
          % sum(old_texts.values()), once)
    check('2. the new files hold no member text the old file did not (%d new, %d old)'
          % (sum(new_texts.values()), sum(old_texts.values())), new_texts == old_texts)

    # 3 ---------------------------------------------------------------
    misplaced = []
    want_order = collections.defaultdict(list)
    for m in old.members:
        t = old.lines(m['start'], m['end'])
        want = mp.get(mm.member_key(m), PROGRAM)
        want_order[want].append(t)
        if where.get(t) != [want]:
            misplaced.append('%s in %s, map says %s' % (mm.member_key(m), where.get(t), want))
    check('3. each member is in the file the map names', not misplaced, '; '.join(misplaced[:5]))
    order_bad = [fn for fn, q in new.items()
                 if [q.lines(m['start'], m['end']) for m in q.members] != want_order[fn]]
    check('3. inside each file the members keep their old order', not order_bad, ', '.join(order_bad))

    # 4 ---------------------------------------------------------------
    old_chunks, old_tail = chunks_of(old)
    queues = {}
    tails = {}
    for fn, q in new.items():
        ch, tl = chunks_of(q)
        queues[fn] = collections.deque(ch)
        tails[fn] = tl
    first_seen = set()
    walk_bad, dropped_blank_lines = [], 0
    for key, text in old_chunks:
        fn = None
        for cand, qd in queues.items():
            if qd and qd[0][0] == key:
                fn = cand
                break
        if fn is None:
            walk_bad.append('no file has %s next' % key)
            break
        nkey, ntext = queues[fn].popleft()
        if ntext == text:
            ok = True
        elif fn != PROGRAM and fn not in first_seen and ntext == drop_leading_blanks(text):
            ok = True
            dropped_blank_lines += len(mm.byte_lines(text)) - len(mm.byte_lines(ntext))
        else:
            ok = False
        if not ok:
            walk_bad.append('%s differs in %s' % (key, fn))
        first_seen.add(fn)
    left = sum(len(qd) for qd in queues.values())
    check('4. the old class body, chunk by chunk, is found whole and in order in the new files '
          '(blank lines dropped above a file\'s first member: %d)' % dropped_blank_lines,
          not walk_bad and left == 0, '; '.join(walk_bad[:5]) + ('' if left == 0 else '; %d chunks left over' % left))
    check('4. the lines after the last member stay in Program.cs as they were', tails[PROGRAM] == old_tail
          and all(tails[fn] == b'' for fn in new if fn != PROGRAM))

    # 5 ---------------------------------------------------------------
    q = new[PROGRAM]
    old_outside = old.lines(1, old.body_first - 1) + old.lines(old.body_last + 1, len(old.blines))
    new_outside = q.lines(1, q.body_first - 1) + q.lines(q.body_last + 1, len(q.blines))
    old_decl = old.blines[old.decl_line - 1]
    new_decl = q.blines[q.decl_line - 1]
    already = old.is_partial()
    if already:
        decl_ok = new_decl == old_decl
    else:
        decl_ok = (new_decl == old_decl.replace(b' class MainForm', b' partial class MainForm', 1)
                   and b'partial' not in old_decl)
    check('5. Program.cs\'s MainForm declaration %s: %r'
          % ('is unchanged, partial already' if already else 'only gains "partial"',
             new_decl.strip().decode('utf-8')), decl_ok)
    check('5. Program.cs outside the class body is the old file but for that line',
          new_outside.replace(new_decl, old_decl, 1) == old_outside)

    # 6 ---------------------------------------------------------------
    bom = BOM if old_data.startswith(BOM) else b''
    lines = old.blines
    u0 = next(i for i, l in enumerate(lines) if re.match(rb'^using\s', l))
    ns = next(i for i, l in enumerate(lines) if re.match(rb'^namespace\s', l))
    brace = next(i for i in range(ns, len(lines)) if lines[i].strip() == b'{')
    header = b''.join(lines[u0:brace + 1])
    head = new_decl + lines[old.decl_line]                     # the declaration and its '{'
    footer = lines[old.close_line - 1] + lines[len(lines) - 1]
    shell_bad = []
    for fn, data in new_data.items():
        if fn == PROGRAM:
            continue
        p2 = new[fn]
        body = p2.lines(p2.body_first, p2.body_last)
        if data != bom + header + head + body + footer:
            shell_bad.append(fn)
    check('6. each new file is the old using block + namespace line, the declaration with "partial", '
          'the members and the old closing lines, nothing else', not shell_bad, ', '.join(shell_bad))

    # 7 ---------------------------------------------------------------
    old_lines = collections.Counter(mm.byte_lines(old_data))
    got = collections.Counter()
    for fn, data in new_data.items():
        ls = mm.byte_lines(data)
        if fn == PROGRAM:
            ls = [old_decl if l == new_decl else l for l in ls]
        else:
            ls = ls[len(mm.byte_lines(bom + header + head)):len(ls) - len(mm.byte_lines(footer))]
        got.update(ls)
    missing = old_lines - got
    extra = got - old_lines
    check('7. old lines = new lines without shells and the "partial" edit (%d lines); what is missing '
          'is blank only (%d) and nothing is extra (%d)' % (sum(old_lines.values()), sum(missing.values()),
                                                           sum(extra.values())),
          all(is_blank(l) for l in missing) and not extra and sum(missing.values()) == dropped_blank_lines)

    # 8 ---------------------------------------------------------------
    a = mm.byte_lines(old_data)
    b = mm.byte_lines(new_data[PROGRAM])
    ops = collections.Counter()
    bad_ops = []
    for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes():
        ops[tag] += 1
        if tag == 'insert' or (tag == 'replace' and not (i2 - i1 == 1 and j2 - j1 == 1 and a[i1] == old_decl
                                                         and b[j1] == new_decl)):
            bad_ops.append('%s old %d-%d new %d-%d' % (tag, i1 + 1, i2, j1 + 1, j2))
    deleted = sum(i2 - i1 for tag, i1, i2, j1, j2 in
                  difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes() if tag == 'delete')
    want_replace = 0 if already else 1
    check('8. old -> new Program.cs is %d deleted line runs (%d lines) and %s'
          % (ops['delete'], deleted, 'no changed line' if already else 'one changed line'),
          not bad_ops and ops['replace'] == want_replace, '; '.join(bad_ops[:5]))

    # 9 ---------------------------------------------------------------
    groups, _ = mm.pp_groups(old)
    group_bad = []
    for (ga, gb, line) in groups:
        text = old.lines(old.members[ga]['start'], old.members[gb]['end'])
        if sum(data.count(text) for data in new_data.values()) != 1:
            group_bad.append('the pair at old line %d' % line)
    check('9. every preprocessor pair spanning several members (%d) is whole in exactly one new file'
          % len(groups), not group_bad, '; '.join(group_bad))

    failed = [r for r in results if not r[1]]
    print('%d checks, %d failed' % (len(results), len(failed)))
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())

"""Writes the member -> file map of the MainForm split: mainform-map.tsv.

usage: python -X utf8 make_map.py <Program.cs> <members.tsv> <map.tsv> [<why.tsv>]

<members.tsv> is members.py's output for the same Program.cs; its theme and
ambiguous columns are where the map starts. The rules, in the owner's order:

 a. Stays in src\\Program.cs: every member handoff\\SPLIT-KEEP.md names (the
    redesign edits or deletes them), every control field, the layout constants
    at the start of the class, the constructor, the Core theme and the whole
    Window theme.
 b. Typing, LogEngine (the overlay's watcher/feed members included), Telegram,
    ScreenParty and Settings go to src\\MainForm.<Theme>.cs.
 c. A field moves only if every reference to it is in ONE file, the one its
    theme goes to; otherwise it stays. References from other fields count, so
    this is iterated until nothing changes; and so do references from
    MainForm's parts in other files (the redesign's Shell.cs and Page.*.cs),
    each one a reference from a file the field cannot move to.
 d. An overload group goes to one file: the map is keyed by name. A member
    marked ambiguous stays unless its ambiguity resolves to one moving theme:
    every member that refers to it ends up in the file its theme goes to (an
    ambiguous member nobody refers to follows its theme). Iterated with c.
 e. A member that is not in the map stays where it is (split_mainform.py),
    and so does a member the theme table (themes.py) does not name.
 f. A #pragma/#if/#region pair that opens in one member and closes in a
    later one keeps those members in one file (members.pp_groups): the map
    refuses to cut one, and so does split_mainform.py.

Members are keyed by their first declarator name; an overload group shares
its name and so its row. Rows come in source order.

A field that moves takes its initializer with it. csc runs a partial class's
instance initializers file by file, in command-line order, so the
constructor runs the moved ones after Program.cs's: same statements, another
order. None of them can read another (CS0236) and none touches shared state,
so nothing observable changes; both build lists keep MainForm's parts in one
order, so the test build and the release build agree.
"""
import collections
import csv
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import members as mm  # noqa: E402
import refs as refmod  # noqa: E402
import themes  # noqa: E402

PROGRAM = 'src\\Program.cs'
THEME_FILE = collections.OrderedDict([
    ('Typing', 'src\\MainForm.Typing.cs'),
    ('LogEngine', 'src\\MainForm.LogEngine.cs'),
    ('Telegram', 'src\\MainForm.Telegram.cs'),
    ('ScreenParty', 'src\\MainForm.ScreenParty.cs'),
    ('Settings', 'src\\MainForm.Settings.cs'),
])
STAYING_THEMES = ('Core', 'Window')

# handoff\SPLIT-KEEP.md (the redesign window, 2026-12-22, agreed the same
# day). Its first two lists stay in Program.cs; its third list ("may move,
# but only with the same name and signature") is free to move, and a move
# that only moves text keeps every name and signature.
SPLIT_KEEP_UNTOUCHED = '''MainForm OnHandleCreated OnPaintBackground OnResize BuildUi LayoutPages
    ApplyLock LockPage ToggleTheme darkTheme UpdateStatus PackStatusCard RebindHotkeys LoadProfile
    RefreshProfiles RefreshDecisionPane RefreshInvitePanes RefreshChips RefreshMacroChips
    RefreshTiming SelectPreset FitScreenNote SayScreen'''.split()
SPLIT_KEEP_WIRING = '''BuildBasic BuildAdvanced BuildMacros BuildInvites BasicSection MonoPane
    AddRow AddCheck LayoutBasic LayoutAdvanced LayoutElastic Fits elastics Fit Elastic
    BuildGrips LayoutGrips MakeGrip'''.split()
SPLIT_KEEP = set(SPLIT_KEEP_UNTOUCHED) | set(SPLIT_KEEP_WIRING)

# Control fields, by declared type (each of these derives from Control; the
# clock is the form's one WinForms timer). Arrays and lists of them count.
CONTROL_TYPE = re.compile(
    r'^(?:List<)?(?:System\.Windows\.Forms\.)?'
    r'(?:Control|Label|Panel|TextBox|Timer|HelpBadge|HotkeyBox|Shad[A-Za-z]+)'
    r'(?:\[\]|>)?$')


def declared_type(sig):
    s = re.sub(r'^(?:(?:private|internal|protected|public|static|readonly|volatile|const)\s+)+', '', sig)
    return s.split()[0]


def load_members_tsv(path):
    rows = list(csv.DictReader(open(path, encoding='utf-8'), delimiter='\t'))
    return rows


def main():
    prog, tsv, out_map = sys.argv[1], sys.argv[2], sys.argv[3]
    out_why = sys.argv[4] if len(sys.argv) > 4 else None
    p = mm.parse(open(prog, 'rb').read())
    ok, rows = mm.integrity_ok(p)
    if not ok:
        for (label, good, detail) in rows:
            if not good:
                print('FAIL', label, detail)
        raise SystemExit('the parse of %s does not hold; no map written' % prog)

    tsv_rows = load_members_tsv(tsv)
    if len(tsv_rows) != len(p.members):
        raise SystemExit('members.tsv has %d rows, the file %d members: run members.py on this file first'
                         % (len(tsv_rows), len(p.members)))
    for r, m in zip(tsv_rows, p.members):
        if r['name'] != ','.join(m['names']) or int(r['start']) != m['start']:
            raise SystemExit('members.tsv does not describe this file (%s at %s)' % (r['name'], r['start']))

    members = p.members
    n = len(members)
    theme = [r['theme'] for r in tsv_rows]
    ambiguous = [r['ambiguous'] for r in tsv_rows]
    is_field = [m['kind'] in ('field', 'const') for m in members]

    # who refers to whom (code tokens only; refs.py's rules)
    _, refs = refmod.build(p.src, members, p.cname)
    users = [set() for _ in range(n)]          # users[i]: members that refer to member i
    idx_by_name = collections.defaultdict(list)
    for i, m in enumerate(members):
        for nm in m['names']:
            idx_by_name[nm].append(i)
    for j, c in enumerate(refs):
        for nm, cnt in c.items():
            if cnt <= 0:
                continue
            for i in idx_by_name.get(nm, []):
                if i != j:
                    users[i].add(j)

    # MainForm's other parts (the redesign's Shell.cs and Page.*.cs) refer to
    # Program.cs's members too: such a reference is one from another file
    ext_users = [set() for _ in range(n)]       # ext_users[i]: other files that refer to member i
    src_dir = os.path.dirname(os.path.abspath(prog))
    for fn in sorted(os.listdir(src_dir)):
        path = os.path.join(src_dir, fn)
        if not fn.endswith('.cs') or os.path.samefile(path, os.path.abspath(prog)):
            continue
        xsrc, xmembers = mm.part_members(open(path, 'rb').read(), p.cname)
        if not xmembers:
            continue
        _, xrefs = refmod.build(xsrc, xmembers, p.cname, names=set(idx_by_name))
        for c in xrefs:
            for nm, cnt in c.items():
                if cnt > 0:
                    for i in idx_by_name[nm]:
                        ext_users[i].add('src\\' + fn)

    # the leading layout constants: the consts before the first field
    leading = set()
    for i, m in enumerate(members):
        if m['kind'] == 'field':
            break
        if m['kind'] == 'const':
            leading.add(i)

    target = [None] * n
    why = [''] * n
    open_ = []                                  # decided by rules c/d below
    for i, m in enumerate(members):
        key = mm.member_key(m)
        th = theme[i]
        if any(nm in SPLIT_KEEP for nm in m['names']):
            target[i], why[i] = PROGRAM, 'a: SPLIT-KEEP names it'
        elif m['kind'] == 'ctor':
            target[i], why[i] = PROGRAM, 'a: the constructor'
        elif is_field[i] and CONTROL_TYPE.match(declared_type(m['sig'])):
            target[i], why[i] = PROGRAM, 'a: control field (%s)' % declared_type(m['sig'])
        elif i in leading:
            target[i], why[i] = PROGRAM, 'a: layout constant at the start'
        elif ambiguous[i] == themes.UNKNOWN_NOTE:
            target[i], why[i] = PROGRAM, 'e: not in the theme table, stays'
        elif th in STAYING_THEMES:
            target[i], why[i] = PROGRAM, 'a: %s theme' % th
        elif th not in THEME_FILE:
            raise SystemExit('unknown theme %r for %s' % (th, key))
        elif is_field[i] or ambiguous[i]:
            target[i] = PROGRAM
            open_.append(i)
        else:
            target[i], why[i] = THEME_FILE[th], 'b: %s theme' % th

    # rules c and d, to a fixpoint: a decision can depend on another one
    for rnd in range(50):
        changed = False
        for i in open_:
            th_file = THEME_FILE[theme[i]]
            files = sorted({target[j] for j in users[i]} | ext_users[i])
            if is_field[i]:
                if not files:
                    new, reason = PROGRAM, 'c: referenced by nothing'
                elif files == [th_file]:
                    new, reason = th_file, 'c: every reference is in %s' % th_file
                elif len(files) == 1:
                    new, reason = PROGRAM, 'c: every reference is in %s, not its theme\'s file' % files[0]
                else:
                    new, reason = PROGRAM, 'c: referenced from %d files (%s)' % (len(files), ', '.join(files))
            else:
                if not files or files == [th_file]:
                    new, reason = th_file, 'd: ambiguous, resolved - %s' % (
                        'nothing refers to it, it follows its theme' if not files
                        else 'every member that refers to it is in ' + th_file)
                else:
                    new, reason = PROGRAM, 'd: ambiguous and not resolved (%s)' % ambiguous[i]
            if new != target[i] or reason != why[i]:
                changed = changed or new != target[i]
                target[i], why[i] = new, reason
        if not changed:
            break
    else:
        raise SystemExit('rules c/d did not settle')

    # overload groups share one row: check they did not part ways
    by_key = collections.OrderedDict()
    for i, m in enumerate(members):
        by_key.setdefault(mm.member_key(m), []).append(i)
    for key, idx in by_key.items():
        if len({target[i] for i in idx}) != 1:
            raise SystemExit('overload group %s split across files' % key)
    # a #pragma/#if/#region pair spanning several members keeps them together
    parted = mm.groups_parted(p, target)
    if parted:
        raise SystemExit('the map would cut a preprocessor pair: ' + '; '.join(parted))

    with open(out_map, 'w', encoding='utf-8', newline='\n') as f:
        f.write('member\tfile\n')
        for key, idx in by_key.items():
            f.write('%s\t%s\n' % (key, target[idx[0]]))

    if out_why:
        with open(out_why, 'w', encoding='utf-8', newline='\n') as f:
            f.write('start\tend\tkind\tname\ttheme\tfile\twhy\n')
            for i, m in enumerate(members):
                f.write('%d\t%d\t%s\t%s\t%s\t%s\t%s\n' % (m['start'], m['end'], m['kind'], ','.join(m['names']),
                                                         theme[i], target[i], why[i]))

    per = collections.Counter(target)
    lines = collections.Counter()
    for i, m in enumerate(members):
        lines[target[i]] += m['end'] - m['start'] + 1
    for fn in [PROGRAM] + list(THEME_FILE.values()):
        print('%-28s members %3d  member lines %5d' % (fn, per[fn], lines[fn]))
    print('rows %d (members %d), settled after %d round(s)' % (len(by_key), n, rnd + 1))


if __name__ == '__main__':
    main()

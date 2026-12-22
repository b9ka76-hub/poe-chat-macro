"""Checks, theme assignment and outputs for the MainForm member map."""
import collections
import os
import re

import refs as refmod
from csparse import Source

THEMES = ['Core', 'Typing', 'LogEngine', 'Telegram', 'ScreenParty', 'Window', 'Settings']
LABEL = ''      # what the map's title names the source by (members.py's third argument)
TIE_PRIORITY = ['Typing', 'LogEngine', 'Telegram', 'ScreenParty', 'Window', 'Settings', 'Core']
WIDGET_TYPES = re.compile(r'\b(Shad\w+|Label|Panel|HotkeyBox|HelpBadge|Control|TextBox|Timer)\b')

# ---------------------------------------------------------------- methods,
# properties, nested types, the ctor: one theme per NAME (overloads share).
T = {}


def put(theme, names):
    for n in names.split():
        assert n not in T, 'listed twice: ' + n
        T[n] = theme


put('Core', 'MainForm')
put('Typing', '''InboxLine RunCfg RunMacro MacroWorker ParseSteps CurrentMessage AdvancePool
    Snapshot Post PostResume PostStop AdvertPrice PriceWarning PriceText Jitter Expand
    SendChatLine StashClipboard RestoreClipboard TrySetClipboard ClipboardHolds GameFocused
    OneStep SleepUnlessStopped Emit PostChatLine InboxCount PruneInboxLocked DrainInbox
    ServeInbox FlushStop ResumeMacro WorkerLoop InitRun LaunchWorker StartMacro StopMacro
    StopAll ManualCycle StillTheGame WindowTitleWanted RememberWantedTitle''')
put('LogEngine', '''Reading PendingLine BrowseLog TopicIds RefreshVocabLine Count EditVocabulary
    MakeTopic SelectedPendingLine SyncEngineConfig RebuildModel ClassifyWhisper StartWatcher
    StopWatcher WatcherLoop OfferLine ClassifyLoop NextFree Remove ProcessLine
    PostInviteRefresh DrainEngine DecisionLogDir J Scrub DecideDetail PartyFilledDetail
    Disagrees ScreenDetail InviteDetail KeepShot KeepShotTo WriteGreyPng QueueHolds
    DescribeActions LogGameSaid LogDecision ApplyInviteAction RoundLive PollPanel PollInvites''')
# The overlay's phase 1 (merged at e88f84e): the tail's second reader, the
# chat feed, the guard that lets the engine hear only the game, and the echo
# of typed lines that names the character. All of it is watcher/feed code.
put('LogEngine', '''FeedWanted Feed HearLine NoteDistrust DistrustNote HeaderLevel SetFeedWanted
    TailRunning PostFeed CharacterName FeedOffer TypedLine NoteTyped TypedLately EchoFresh
    TakeEcho EchoOf MarkedBy''')
put('Telegram', '''TgDetail AnnouncePartyFull TgRoundText TgReady TgPushRound TgWorker KeepTgId
    TgNewRound PollDaySummary SummaryWorker RememberSummaryDay ReadShared UploadLog
    UploadWorker UploadSteps TgLine QuestionsLive AskOnPhone EnsureTgPoller StopTgPoller
    HasPhoneLeftovers TgDropAll PollerLoop PollOnce PollSleep MessageIdOf HandleTgUpdate
    OnPress OnReply TgTypingBlocked InviteFromPhone PhoneLine DeleteQuiet TgSweep EndUpload
    TgStatus SayTg FindTgChat''')
put('ScreenParty', '''PanelNow SetPanel PanelReady CalibratePanel PartyIsFull SayInviteBack
    ClosePanel GiveUp WaitForText PollInvitesByReading InviteBackSequence LoadEyes EyesNote
    PartyHasOthers SayPromote AfterSwitchToGame HandOver HandOverWorker CloseMenu NoticeBand
    CalibrateInvites NoticeStencil FitScreenNote SayScreen ScreenStatus''')
put('Window', '''RegisterHotKey UnregisterHotKey OnShown OnHandleCreated OnHandleDestroyed
    OnPaintBackground BuildUi BasicSection BuildBasic MonoLine PackNameRow PackStatusCard
    MonoWidth BuildAdvanced SayUpdate EndUpdate CheckForUpdate UpdateWorker CanWriteTo Ask
    BuildMacros BuildInvites ReadOnlyPane MonoPane FirstVisibleLine ScrollLines
    FollowingDecisions ScrollDecisionsToEnd RefreshDecisionPane RuHealth RuClock
    RefreshInvitePanes FillMacroTemplate CurrentVariant SelectVariant RefreshVariantButtons
    SelectMacro RefreshMacroChips AddRow AddCheck ToggleTheme ReleaseCapture SendMessage
    MakeGrip BuildGrips LayoutGrips Fit Elastic Fits LayoutElastic LayoutPages LayoutBasic
    LayoutAdvanced OnResize RebindHotkeys SelectPreset ApplyLock LockPage EstimateSendMs
    FormatSpan RefreshTiming RefreshChips ChipRowWidth Shorten DuplicatePreset UpdateStatus
    CreateParams HitTestEdge WndProc UpdateWouldInterrupt''')
put('Settings', '''RefreshProfiles SaveProfile LoadProfile DeleteProfile SaveQuietly
    AdoptInviteSettings CaptureSettings SaveSettings''')

# Why an assignment is not certain (non-field members).
AMBIG = {
    'J': 'journal writer called from all 6 themes; spec puts journal writing in LogEngine, Core is the alternative',
    'DecisionLogDir': 'journal folder; used by LogEngine, Telegram (PollDaySummary, UploadLog) and J',
    'LogGameSaid': 'decision-log writer; callers span LogEngine, ScreenParty and Telegram (Core alternative)',
    'StillTheGame': 'spec lists it under Typing focus checks, but all 9 callers are ScreenParty',
    'WindowTitleWanted': 'focus-title helper; callers ScreenParty x3, Typing (StillTheGame), Telegram (TgTypingBlocked)',
    'RememberWantedTitle': 'UI handler (only caller BuildAdvanced) that feeds the focus title; Window alternative',
    'RoundLive': 'engine/round query; callers LogEngine (PollPanel, PollInvites), ScreenParty x2, Telegram (QuestionsLive)',
    'PartyIsFull': 'engine query; callers ScreenParty x2 and PollInvites (LogEngine)',
    'KeepShot': 'saves screen frames into the journal folder; callers PollPanel (LogEngine) and CalibratePanel (ScreenParty)',
    'KeepShotTo': 'frame writer behind KeepShot; ScreenParty alternative',
    'WriteGreyPng': 'PNG encoder behind KeepShotTo; ScreenParty alternative',
    'BrowseLog': 'Invites-tab file picker (only caller BuildInvites) that restarts the watcher; Window alternative',
    'TopicIds': 'Invites-tab vocabulary UI helper (callers BuildInvites, EditVocabulary); Window alternative',
    'RefreshVocabLine': 'Invites-tab vocabulary label refresh (callers BuildInvites, EditVocabulary); Window alternative',
    'Count': 'tiny helper used only by RefreshVocabLine; follows it',
    'EditVocabulary': 'opens the vocabulary editor from the Invites tab (callers BuildInvites, MakeTopic); Window alternative',
    'MakeTopic': 'Invites-tab button handler turning a pending line into a topic; Window alternative',
    'SelectedPendingLine': 'reads the Invites-tab pending pane for MakeTopic; Window alternative',
    'RefreshDecisionPane': 'paints the decision feed from engine/decisions state; LogEngine alternative',
    'RefreshInvitePanes': 'paints queue/pending/counters from engine state; LogEngine alternative',
    'AnnouncePartyFull': 'party-full journal + Telegram push; only caller ApplyInviteAction (LogEngine)',
    'FitScreenNote': 'layout of lblScreen on the Advanced page (callers BuildAdvanced, SayScreen); Window alternative',
    'WndProc': 'one override holds both window hit-testing (Window) and the F8/F9/macro hotkey dispatch (Typing)',
    'SelectPreset': 'Basic-tab chip selection, also called by AdvancePool (Typing) between cycles',
    'DuplicatePreset': 'Basic-tab button handler that edits the preset pool; Settings alternative',
    'AdvertPrice': 'advert price parser (price/question domain); callers StartMacro, PriceWarning',
    'PriceWarning': 'start-time price check (price/question domain); only caller StartMacro',
    'PriceText': 'price formatter; callers Expand, StartMacro, PriceWarning',
    'SayUpdate': 'self-update feature is in no theme; Window by UI, own file MainForm.Update.cs is the alternative',
    'EndUpdate': 'self-update feature is in no theme (see SayUpdate)',
    'CheckForUpdate': 'self-update feature is in no theme (see SayUpdate)',
    'UpdateWorker': 'self-update feature is in no theme (see SayUpdate)',
    'CanWriteTo': 'self-update feature is in no theme (see SayUpdate)',
    'Ask': 'self-update feature is in no theme (see SayUpdate)',
    'UpdateWouldInterrupt': 'self-update feature is in no theme (see SayUpdate)',
    'Post': 'status marshaller (BeginInvoke UpdateStatus); callers Typing x6 and LogEngine (ClassifyLoop, WatcherLoop)',
    'EyesNote': 'no caller anywhere in src/tests (dead code); placed with the eyes',
    'BuildGrips': 'no caller anywhere in src/tests (dead code); placed with the grips',
    'LayoutGrips': 'no caller anywhere in src/tests (dead code); placed with the grips',
}

# The note a member gets when the table above does not name it.
UNKNOWN_NOTE = 'not in the theme table: a member the table does not know stays in Program.cs'

# Fields placed against the counting rule, with the reason.
FIELD_OVERRIDE = {
    # 'name': ('Theme', 'reason'),
}


def themes_referencing(counter):
    return {t for t, c in counter.items() if c > 0}


def run(src, data, text, nlines, top, form, cname, c_open, c_close, members, flags, outdir):
    has_code, has_comment, pp = flags
    out = collections.OrderedDict()
    report = []

    # ------------------------------------------------------------ checks
    body_first = src.line_of(src.sig[c_open].start) + 1
    body_last = src.line_of(src.sig[c_close].start) - 1
    ok = True
    prev = body_first - 1
    for m in members:
        if not (m['start'] > prev and m['end'] >= m['start']):
            ok = False
            report.append('ORDER/OVERLAP at %s %d-%d (prev end %d)' % (m['names'][0], m['start'], m['end'], prev))
        prev = m['end']
    if members[-1]['end'] > body_last:
        ok = False
        report.append('last member runs past the class body')
    report.append('ranges ordered, non-overlapping, inside class body %d-%d: %s' % (body_first, body_last, ok))

    # every significant token of the body inside exactly one member span
    tok_total = c_close - c_open - 1
    tok_in = sum(m['b'] - m['a'] + 1 for m in members)
    report.append('significant tokens in body: %d, inside member spans: %d -> %s'
                  % (tok_total, tok_in, tok_total == tok_in))

    # byte lines
    blines = re.split(b'(?<=\n)', data)
    if blines and blines[-1] == b'':
        blines = blines[:-1]
    report.append('file: %d bytes, %d lines, BOM=%s, CRLF lines=%d'
                  % (len(data), len(blines), data[:3] == b'\xef\xbb\xbf',
                     sum(1 for l in blines if l.endswith(b'\r\n'))))

    def seg(a, b):
        return b''.join(blines[a - 1:b])

    # reconstruct: prefix + (gaps + members) + suffix, members fetched BY KEY
    by_key = collections.OrderedDict()
    occ = collections.Counter()
    for m in members:
        key = (m['names'][0], occ[m['names'][0]])
        occ[m['names'][0]] += 1
        by_key[key] = seg(m['start'], m['end'])
    parts = [seg(1, body_first - 1)]
    cursor = body_first
    occ2 = collections.Counter()
    gap_lines = []
    for m in members:
        if m['start'] > cursor:
            parts.append(seg(cursor, m['start'] - 1))
            gap_lines.extend(range(cursor, m['start']))
        key = (m['names'][0], occ2[m['names'][0]])
        occ2[m['names'][0]] += 1
        parts.append(by_key[key])
        cursor = m['end'] + 1
    if cursor <= body_last:
        parts.append(seg(cursor, body_last))
        gap_lines.extend(range(cursor, body_last + 1))
    parts.append(seg(body_last + 1, len(blines)))
    rebuilt = b''.join(parts)
    recon_ok = rebuilt == data
    report.append('byte-for-byte reconstruction (prefix + gaps + member texts fetched by name key + suffix): %s'
                  % ('PASS' if recon_ok else 'FAIL'))

    # classify the gap lines inside the class body
    gkinds = collections.Counter()
    nonblank_gaps = []
    for l in gap_lines:
        if has_code[l]:
            gkinds['code'] += 1
            nonblank_gaps.append(l)
        elif pp[l] is not None:
            gkinds['pp'] += 1
            nonblank_gaps.append(l)
        elif has_comment[l]:
            gkinds['comment'] += 1
            nonblank_gaps.append(l)
        else:
            gkinds['blank'] += 1
    report.append('class lines %d-%d: %d in members, %d in no member = %d blank + %d comment-only + %d preprocessor + %d code; plus the 2 brace lines %d and %d'
                  % (body_first, body_last, sum(m['end'] - m['start'] + 1 for m in members), len(gap_lines),
                     gkinds['blank'], gkinds['comment'], gkinds['pp'], gkinds['code'],
                     body_first - 1, body_last + 1))

    # each member re-parsed alone must be one member with the same kind/names
    import members as mm
    bad = []
    for m in members:
        snippet = seg(m['start'], m['end']).decode('utf-8')
        try:
            s2 = Source(snippet)
            spans = s2.split_members(0, len(s2.sig))
            if len(spans) != 1:
                bad.append('%s: %d members' % (m['names'][0], len(spans)))
                continue
            d = mm.describe(s2, spans[0][0], spans[0][1], cname, True)
            if d['kind'] != m['kind'] or d['names'] != m['names']:
                bad.append('%s: re-parsed as %s %s' % (m['names'][0], d['kind'], d['names']))
        except Exception as e:  # noqa: BLE001
            bad.append('%s: %s' % (m['names'][0], e))
    report.append('each member text re-parsed standalone -> one member, same kind+names: %s%s'
                  % ('PASS (%d/%d)' % (len(members), len(members)) if not bad else 'FAIL',
                     '' if not bad else ' ' + '; '.join(bad[:10])))

    # independent check: lines at exactly the member indent that start code
    indent = ' ' * 8
    starts = set()
    for l in range(body_first, body_last + 1):
        line = blines[l - 1].decode('utf-8').rstrip('\r\n')
        if line.startswith(indent) and len(line) > 8 and line[8] not in ' }{/*#':
            starts.add(l)
    member_first = set()
    for m in members:
        member_first.add(src.line_of(src.sig[m['a']].start))
    extra = sorted(starts - member_first)
    after_attr = [l for l in extra
                  if (l - 1) in member_first and blines[l - 2].decode('utf-8').strip().startswith('[')
                  and blines[l - 2].decode('utf-8').strip().endswith(']')]
    missing = member_first - starts
    report.append('independent indent check: %d lines at the 8-space member indent start code; %d are member first lines; '
                  'the other %d are declaration lines under a member\'s own attribute line (%s); '
                  'member first lines NOT at the 8-space indent: %d -> %s'
                  % (len(starts), len(starts & member_first), len(extra),
                     ', '.join(str(l) for l in after_attr), len(missing),
                     'PASS' if len(after_attr) == len(extra) and not missing else 'FAIL'))

    # ------------------------------------------------------- references
    name_to_idx, refs = refmod.build(src, members, cname)
    for i, m in enumerate(members):
        for n in m['names']:
            refs[i].pop(n, None)            # self references
    callers = collections.defaultdict(collections.Counter)
    for i, c in enumerate(refs):
        for n, cnt in c.items():
            callers[n][members[i]['names'][0]] += cnt

    def fmt(counter):
        return ', '.join('%s%s' % (n, '' if c == 1 else '*%d' % c) for n, c in sorted(counter.items()))
    with open(os.path.join(outdir, 'review.txt'), 'w', encoding='utf-8', newline='\n') as f:
        for i, m in enumerate(members):
            if m['kind'] in ('field', 'const'):
                continue
            nm = m['names'][0]
            f.write('== %s %s [%d-%d] %s\n   <- %s\n   -> %s\n' % (
                m['kind'], nm, m['start'], m['end'], T.get(nm, '?'), fmt(callers[nm]), fmt(refs[i])))

    # assign the non-field members
    nonfield = [m for m in members if m['kind'] not in ('field', 'const')]
    # A name the table does not know is new since the table was written: it
    # stays in Program.cs (Core). A name the table knows but the file does not
    # was removed or moved elsewhere (the redesign took the old builders out).
    missing_names = sorted({m['names'][0] for m in nonfield} - set(T))
    extra_names = sorted(set(T) - {m['names'][0] for m in nonfield})
    for n in missing_names:
        AMBIG[n] = UNKNOWN_NOTE
    report.append('theme table: %d name(s) it does not know, staying in Program.cs%s; '
                  '%d name(s) it knows that this file no longer has%s'
                  % (len(missing_names), (' (' + ', '.join(missing_names) + ')') if missing_names else '',
                     len(extra_names), (' (' + ', '.join(extra_names) + ')') if extra_names else ''))
    theme_of = {}
    for m in nonfield:
        theme_of[m['names'][0]] = T.get(m['names'][0], 'Core')

    # field references per theme, from non-field members (and field
    # initialisers, which can only name static/const members)
    field_names = [n for m in members if m['kind'] in ('field', 'const') for n in m['names']]
    plain = refmod.plain_regex_counts(src, members, field_names)
    field_rows = []
    plain_by_field = {}
    diffs = []
    for i, m in enumerate(members):
        if m['kind'] not in ('field', 'const'):
            continue
        per_name = collections.OrderedDict()
        total = collections.Counter()
        ptotal = collections.Counter()
        users = collections.defaultdict(set)
        for n in m['names']:
            c = collections.Counter()
            pc = collections.Counter()
            for j, r in enumerate(refs):
                jm = members[j]
                t = theme_of.get(jm['names'][0])
                if t is None or jm is m:
                    continue        # field->field reference, resolved below if needed
                if n in r:
                    c[t] += r[n]
                    users[t].add(jm['names'][0])
                if plain[j].get(n, 0):
                    pc[t] += plain[j][n]
                if plain[j].get(n, 0) != r.get(n, 0):
                    diffs.append((n, jm['names'][0], plain[j].get(n, 0), r.get(n, 0)))
            per_name[n] = c
            total.update(c)
            ptotal.update(pc)
            plain_by_field[n] = pc
        field_rows.append((i, m, per_name, total, users))
        plain_by_field[','.join(m['names'])] = ptotal
    with open(os.path.join(outdir, 'refdiffs.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('field\tin_member\tplain_regex\trefined\n')
        for d in diffs:
            f.write('%s\t%s\t%d\t%d\n' % d)
    report.append('field reference counts: plain \\b-regex vs refined (no ".x" on other objects, no same-named locals) differ in %d (field, member) pairs -> refdiffs.tsv' % len(diffs))

    # const/field references from other field initialisers
    f2f = collections.defaultdict(collections.Counter)
    for j, r in enumerate(refs):
        jm = members[j]
        if jm['kind'] in ('field', 'const'):
            for n, c in r.items():
                f2f[n][jm['names'][0]] += c

    assign = {}
    reasons = {}
    write_themes = {}
    for (i, m, per_name, total, users) in field_rows:
        key = ','.join(m['names'])
        themes_hit = themes_referencing(total)
        reason = ''
        if key in FIELD_OVERRIDE:
            th, reason = FIELD_OVERRIDE[key]
        elif not themes_hit:
            fr = [n for n in m['names'] if f2f.get(n)]
            if fr:
                # used only by another field's initialiser: follow that field
                th = None
                reason = 'used only by field initialiser(s) of ' + ', '.join(sorted(f2f[fr[0]]))
            else:
                th = None
                reason = 'no references anywhere in MainForm (dead?)'
        elif len(themes_hit) >= 3:
            th = 'Core'
            top_t, top_c = total.most_common(1)[0]
            share = top_c / float(sum(total.values()))
            if share >= 0.8:
                reason = 'Core by the 3+ themes rule, but %s holds %d%% of the references' % (top_t, round(share * 100))
        else:
            ranked = total.most_common()
            th = ranked[0][0]
            if len(ranked) > 1 and ranked[1][1] == ranked[0][1]:
                # tie: a feature theme beats Window, Window beats Settings
                # (the Capture/Adopt round-trip touches every mirror), and
                # Settings beats Core (the constructor only initialises)
                tied = [t for t, c in ranked if c == ranked[0][1]]
                th = sorted(tied, key=TIE_PRIORITY.index)[0]
                reason = 'tie %s -> %s by tie rule' % (
                    ' vs '.join('%s=%d' % (t, total[t]) for t in tied), th)
        # Settings leading only through the Capture/Adopt round-trip
        if th == 'Settings':
            feat = [(t, c) for t, c in total.items() if t not in ('Settings', 'Core', 'Window') and c > 0]
            if feat:
                t2, c2 = sorted(feat, key=lambda tc: -tc[1])[0]
                extra = 'Settings leads only through the Capture/Adopt round-trip (%d vs %s=%d); by use it is %s' % (
                    total['Settings'], t2, c2, t2)
                reason = (reason + '; ' if reason else '') + extra
        # would the literal \b-regex count have decided differently?
        pt = plain_by_field[key]
        if pt != total and th is not None:
            p_hit = themes_referencing(pt)
            if len(p_hit) >= 3:
                p_th = 'Core'
            else:
                pr = pt.most_common()
                tied = [t for t, c in pr if c == pr[0][1]]
                p_th = sorted(tied, key=TIE_PRIORITY.index)[0]
            if p_th != th:
                extra = 'plain \\b-regex count would say %s (%s)' % (
                    p_th, ', '.join('%s=%d' % kv for kv in sorted(pt.items())))
                reason = (reason + '; ' if reason else '') + extra
        # who WRITES it: a non-Core field whose owner never assigns it
        wt = collections.Counter()
        for n in m['names']:
            for j, wr in enumerate(refmod.build.writes):
                if wr.get(n) and members[j] is not m and theme_of.get(members[j]['names'][0]):
                    wt[theme_of[members[j]['names'][0]]] += wr[n]
        write_themes[key] = wt
        # Widgets are created (written) in Build* and driven by their
        # feature; Core writes are the constructor initialising. Neither
        # says who owns the field, so only feature writes are reported.
        widget = WIDGET_TYPES.search(m['sig'].split(m['names'][0])[0]) is not None
        if (th not in (None, 'Core') and not widget and wt and th not in wt and len(wt) == 1
                and list(wt)[0] not in ('Core', 'Settings')):
            extra = 'assigned by reads; every write is in %s' % list(wt)[0]
            reason = (reason + '; ' if reason else '') + extra
        # multi-declarator statements whose names would part ways
        if len(m['names']) > 1:
            prefs = {}
            for n, c in per_name.items():
                th_n = themes_referencing(c)
                prefs[n] = 'Core' if len(th_n) >= 3 else (c.most_common(1)[0][0] if c else '-')
            if len(set(prefs.values()) - {'-'}) > 1:
                extra = 'one statement, declarators prefer: ' + ', '.join('%s->%s' % kv for kv in prefs.items())
                reason = (reason + '; ' if reason else '') + extra
        assign[key] = th
        reasons[key] = reason

    # second pass: fields used only by other fields follow them; dead ones
    # follow the next non-field member in source order
    order = [m for m in members]
    for (i, m, per_name, total, users) in field_rows:
        key = ','.join(m['names'])
        if assign[key] is not None:
            continue
        users_f = set()
        for n in m['names']:
            users_f |= set(f2f.get(n, {}))
        th = None
        for (i2, m2, _, _, _) in field_rows:
            if users_f & set(m2['names']) and assign[','.join(m2['names'])]:
                th = assign[','.join(m2['names'])]
                break
        if th is None:
            for m2 in order[i + 1:]:
                if m2['kind'] not in ('field', 'const'):
                    th = theme_of[m2['names'][0]]
                    break
            reasons[key] += '; placed with the next member in source order (%s)' % th
        assign[key] = th

    # ----------------------------------------------------------- outputs
    rows = []
    for m in members:
        key = ','.join(m['names'])
        if m['kind'] in ('field', 'const'):
            th, amb = assign[key], reasons[key]
        else:
            th, amb = theme_of[m['names'][0]], AMBIG.get(m['names'][0], '')
        rows.append((m, key, th, amb))

    # overload groups must share a file (they do: one theme per name)
    by_name = collections.defaultdict(list)
    for (m, key, th, amb) in rows:
        if m['kind'] not in ('field', 'const'):
            by_name[m['names'][0]].append((m, th))
    overloads = {n: v for n, v in by_name.items() if len(v) > 1}
    for n, v in overloads.items():
        assert len({th for (_, th) in v}) == 1, n

    with open(os.path.join(outdir, 'members.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('start\tend\tkind\tname\tparams\ttheme\tambiguous\tsignature\n')
        for (m, key, th, amb) in rows:
            f.write('%d\t%d\t%s\t%s\t%s\t%s\t%s\t%s\n' % (
                m['start'], m['end'], m['kind'], key, m['params'], th, amb.replace('\t', ' '),
                m['sig'].replace('\t', ' ')))

    with open(os.path.join(outdir, 'fieldrefs.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('start\tname\ttheme\t' + '\t'.join(THEMES) + '\tthemes_hit\twrites_by_theme(statement)\n')
        for (i, m, per_name, total, users) in field_rows:
            key = ','.join(m['names'])
            wt = write_themes.get(key, {})
            for n, c in per_name.items():
                f.write('%d\t%s\t%s\t%s\t%d\t%s\n' % (m['start'], n, assign[key],
                                                     '\t'.join(str(c.get(t, 0)) for t in THEMES),
                                                     len(themes_referencing(c)),
                                                     ','.join('%s=%d' % kv for kv in sorted(wt.items()))))

    # gaps: non-blank lines inside the class that belong to no member
    gap_rows = []
    runs = []
    for l in nonblank_gaps:
        if runs and l == runs[-1][1] + 1:
            runs[-1][1] = l
        else:
            runs.append([l, l])
    for (a, b) in runs:
        nxt = next((r for r in rows if r[0]['start'] > b), None)
        prv = None
        for r in rows:
            if r[0]['end'] < a:
                prv = r
        first = blines[a - 1].decode('utf-8').strip()
        first = first if len(first) <= 90 else first[:87] + '...'
        gap_rows.append((a, b, prv, nxt, first))
    with open(os.path.join(outdir, 'gaps.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('start\tend\tprev_member\tprev_theme\tnext_member\tnext_theme\tfirst_line\n')
        for (a, b, prv, nxt, first) in gap_rows:
            f.write('%d\t%d\t%s\t%s\t%s\t%s\t%s\n' % (
                a, b, prv[1] if prv else '', prv[2] if prv else '',
                nxt[1] if nxt else '', nxt[2] if nxt else '', first.replace('\t', ' ')))

    # static initialisers (cross-file initialisation order risk)
    statics = []
    for (m, key, th, amb) in rows:
        if m['kind'] == 'field' and 'static' in m['mods'] and '=' in [src.v(k) for k in range(m['a'], m['b'] + 1)]:
            dep = [n for n in refs[members.index(m)] if theme_of.get(n) is None]
            statics.append((key, th, dep))

    # non-field members used from 3+ themes (the cross-cutting ones)
    theme_by_name = {}
    for (m, key, th, amb) in rows:
        for n in m['names']:
            theme_by_name[n] = th
    cross = []
    seen_cross = set()
    for (m, key, th, amb) in rows:
        if m['kind'] in ('field', 'const') or key in seen_cross:
            continue
        seen_cross.add(key)
        ct = collections.Counter()
        for caller, cnt in callers[m['names'][0]].items():
            ct[theme_by_name[caller]] += cnt
        if len(ct) >= 3:
            cross.append((key, th, ct, bool(amb)))

    # section banners that ride on a member's own leading comment
    banner_re = re.compile(r'^\s*//\s*(-{3,}|={3,})')
    riders = []
    for (m, key, th, amb) in rows:
        for l in range(m['start'], m['code_start']):
            txt = blines[l - 1].decode('utf-8').strip()
            if banner_re.match(txt):
                riders.append((m, key, th, l, txt if len(txt) <= 80 else txt[:77] + '...'))
                break

    with open(os.path.join(outdir, 'check.txt'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(report) + '\n')

    write_map(outdir, src, top, form, cname, members, rows, report, overloads, gap_rows,
              statics, body_first, body_last, riders, field_rows, assign, cross)
    print('\n'.join(report))


def read_if(path):
    if not os.path.exists(path):
        return None
    return open(path, encoding='utf-8-sig', errors='replace').read().replace('\ufeff', '')


def write_map(outdir, src, top, form, cname, members, rows, report, overloads, gap_rows,
              statics, body_first, body_last, riders, field_rows, assign, cross):
    L = []
    w = L.append
    w('# MainForm member map (src\\Program.cs%s)' % (' @ ' + LABEL if LABEL else ''))
    w('')
    w('Generated by members.py (+ csparse.py, refs.py, themes.py) in this folder.')
    w('Columns of members.tsv: start, end, kind, name, params, theme, ambiguous, signature.')
    w('A field statement that declares several names has them comma-joined in `name`;')
    w('one statement = one member = one file. Ranges are 1-based inclusive line numbers and')
    w('include the comment/attribute/`#pragma` lines directly above (no blank line between).')
    w('')
    w('## Top-level types (namespace PoeChatMacro)')
    w('')
    w('| lines | kind | name | declaration |')
    w('|---|---|---|---|')
    for t in top:
        w('| %d-%d | %s | %s | `%s` |' % (t['start'], t['end'], t['kind'], t['names'][0], t['sig']))
    w('')
    w('Only `%s` (%d-%d, body %d-%d) is split; every other type stays in Program.cs.'
      % (cname, form['start'], form['end'], body_first, body_last))
    w('')
    w('## Completeness check')
    w('')
    for r in report:
        w('- ' + r)
    w('')
    w('## Per theme')
    w('')
    w('| theme | members | lines | methods+ctor | fields+consts | other |')
    w('|---|---|---|---|---|---|')
    tot_m = tot_l = 0
    for th in THEMES:
        rs = [r for r in rows if r[2] == th]
        nl = sum(r[0]['end'] - r[0]['start'] + 1 for r in rs)
        nm = len([r for r in rs if r[0]['kind'] in ('method', 'extern-method', 'ctor')])
        nf = len([r for r in rs if r[0]['kind'] in ('field', 'const')])
        w('| %s | %d | %d | %d | %d | %d |' % (th, len(rs), nl, nm, nf, len(rs) - nm - nf))
        tot_m += len(rs)
        tot_l += nl
    w('| total | %d | %d | | | |' % (tot_m, tot_l))
    w('')
    w('## Ambiguous assignments (%d)' % len([r for r in rows if r[3]]))
    w('')
    w('| lines | kind | name | theme | why |')
    w('|---|---|---|---|---|')
    for (m, key, th, amb) in rows:
        if amb:
            w('| %d-%d | %s | %s | %s | %s |' % (m['start'], m['end'], m['kind'], key, th, amb))
    w('')
    w('## 25 largest members')
    w('')
    w('| lines | count | kind | name | theme |')
    w('|---|---|---|---|---|')
    big = sorted(rows, key=lambda r: -(r[0]['end'] - r[0]['start'] + 1))[:25]
    for (m, key, th, amb) in big:
        w('| %d-%d | %d | %s | %s | %s |' % (m['start'], m['end'], m['end'] - m['start'] + 1, m['kind'], key, th))
    w('')
    w('## Methods used from 3+ themes (cross-cutting; theme kept by the spec description)')
    w('')
    w('| name | theme | references from themes | flagged |')
    w('|---|---|---|---|')
    for (key, th, ct, flagged) in sorted(cross, key=lambda x: -len(x[2])):
        w('| %s | %s | %s | %s |' % (key, th, ', '.join('%s=%d' % kv for kv in sorted(ct.items())),
                                     'yes' if flagged else 'no'))
    w('')
    w('## Overload groups (same name, must share a file)')
    w('')
    for n, v in sorted(overloads.items()):
        w('- `%s` x%d -> %s: %s' % (n, len(v), v[0][1], ', '.join('%d-%d (%s params)' % (m['start'], m['end'], m['params']) for (m, _) in v)))
    w('')
    w('## Lines inside the class that belong to no member (non-blank)')
    w('')
    w('Detached comments: a blank line separates them from the next member. Section banners and')
    w('one stale note. Proposal: the split script carries each run to the file of the NEXT member.')
    w('')
    w('| lines | prev member (theme) | next member (theme) | first line |')
    w('|---|---|---|---|')
    for (a, b, prv, nxt, first) in gap_rows:
        w('| %d-%d | %s (%s) | %s (%s) | `%s` |' % (a, b, prv[1] if prv else '-', prv[2] if prv else '-',
                                                 nxt[1] if nxt else '-', nxt[2] if nxt else '-',
                                                 first.replace('|', '\\|')))
    w('')
    w('## Section banners that ride on a member (no blank line before the member)')
    w('')
    w('These banners name a whole section but, by the range rule, belong to the first member')
    w('under them, so they move with it. Harmless to behaviour; a reader may find a banner')
    w('in an unexpected file. The split script may leave them as they are.')
    w('')
    for (m, key, th, l, txt) in riders:
        w('- line %d -> `%s` (%s): `%s`' % (l, key, th, txt.replace('`', "'")))
    w('')
    w('## Static field initialisers (cross-file initialisation order)')
    w('')
    for (key, th, dep) in statics:
        w('- `%s` (%s): references to other MainForm members in its initialiser: %s' % (key, th, ', '.join(dep) or 'none'))
    w('- Instance initialisers cannot read other instance fields (CS0236); the ones with calls')
    w('  (`new DecisionLog()`, `new Questions()`, `new ShotBudget()`, `Vocabulary.Default()`,')
    w('  `new Random(12345)`) do not depend on each other, so their order across parts is irrelevant.')
    w('')
    w('## How the themes were assigned')
    w('')
    w('1. Methods, properties, nested types and the constructor: an explicit name table in')
    w('   themes.py (`put(...)`), following the theme descriptions of the task; one theme per')
    w('   NAME, so every overload group lands in one file (asserted).')
    w('2. Fields and consts: references counted per theme of the referencing member, on code')
    w('   tokens only (whole-word = \\b match; comments and literals excluded; `x.name` on another')
    w('   object and locals/parameters of the same name excluded). Referenced from 3+ themes ->')
    w('   Core; otherwise the theme with most references. Ties: a feature theme (Typing, LogEngine,')
    w('   Telegram, ScreenParty) beats Window, Window beats Settings (the Capture/Adopt round-trip')
    w('   touches every mirror), Settings beats Core (the constructor only initialises).')
    w('   A statement that declares several names is one member: its counts are summed.')
    w('   Unreferenced fields follow the next non-field member in source order. Per-name counts')
    w('   and the writing themes are in fieldrefs.tsv.')
    w('3. Spec-pinned although their callees are mostly ScreenParty: `PollInvites`, `PollPanel`')
    w('   -> LogEngine. Spec-pinned although all callers are ScreenParty: `StillTheGame` -> Typing')
    w('   (flagged).')
    w('4. A field is flagged when: a tie decided it; it is Core by the 3+ rule but one theme holds')
    w('   >= 80% of its references; its declarators would part ways; it is dead; every write is')
    w('   in another feature theme (`running`); or Settings leads only through Capture/Adopt.')
    w('')
    w('Other outputs here: fieldrefs.tsv (per-name counts + writing themes), gaps.tsv (non-blank')
    w('lines in no member), refdiffs.tsv (where the plain regex miscounts), review.txt (callers and')
    w('callees of every non-field member), check.txt. Files in this folder that are not listed in')
    w('this map (TEXT-TESTS.md, analyze_*.py, ...) come from other agents.')
    w('')
    core_fields = [k for (i, m, pn, tot, us) in field_rows for k in [','.join(m['names'])] if assign[k] == 'Core']
    w('Core holds the constructor and these %d field/const statements: %s.' % (
        len(core_fields), ', '.join('`%s`' % k for k in core_fields)))
    w('')

    # proposal + trial results
    trial = os.path.join(outdir, 'trial')
    w('## Proposal: target files')
    w('')
    w('| file | theme | members | member lines |')
    w('|---|---|---|---|')
    fnames = [('Core', 'src\\MainForm.cs'), ('Typing', 'src\\MainForm.Typing.cs'),
              ('LogEngine', 'src\\MainForm.LogEngine.cs'), ('Telegram', 'src\\MainForm.Telegram.cs'),
              ('ScreenParty', 'src\\MainForm.ScreenParty.cs'), ('Window', 'src\\MainForm.Window.cs'),
              ('Settings', 'src\\MainForm.Settings.cs')]
    for th, fn in fnames:
        rs = [r for r in rows if r[2] == th]
        w('| `%s` | %s | %d | %d |' % (fn, th, len(rs), sum(r[0]['end'] - r[0]['start'] + 1 for r in rs)))
    w('| `src\\Program.cs` | - | the 9 other top-level types (`Program.Main` included) | %d (whole file minus lines %d-%d) |' % (
        len(src.line_starts) - 1 - (form['end'] - form['start'] + 1), form['start'], form['end']))
    w('')
    w('- Every part: the same `using` block as Program.cs, `namespace PoeChatMacro`,')
    w('  `internal sealed partial class MainForm : Form` (Program.cs also loses the class and keeps')
    w('  the other types). UTF-8 with BOM and CRLF like every other src file - convention, not')
    w('  correctness: in-box csc 4.8.9221.0 read a no-BOM UTF-8 Cyrillic literal correctly too')
    w('  (bomtest/).')
    builds = [r for r in rows if r[2] == 'Window' and r[1] in ('BuildUi', 'BuildBasic', 'BuildAdvanced', 'BuildMacros', 'BuildInvites')]
    nb = sum(r[0]['end'] - r[0]['start'] + 1 for r in builds)
    nw = sum(r[0]['end'] - r[0]['start'] + 1 for r in rows if r[2] == 'Window')
    w('- Window is %d member lines, %d of them the five Build* page builders. The redesign')
    w('  worktrees all live there; if they should collide less, a second Window file')
    w('  (`src\\MainForm.Pages.cs`: BuildUi, BuildBasic, BuildAdvanced, BuildMacros, BuildInvites)')
    w('  would leave about %d lines of chrome/layout/status in MainForm.Window.cs.')
    L[-4] = L[-4] % (nw, nb)
    L[-1] = L[-1] % (nw - nb)
    w('- Members a later branch adds are not in this map: key the split on the FIRST declarator')
    w('  name of a statement, and send an unknown name to the theme of the nearest mapped member')
    w('  above it, listed for review.')
    w('')
    if os.path.isdir(trial):
        w('## Trial split (scratchpad only): compiles, same members, same IL sizes')
        w('')
        w('split_trial.py applied members.tsv literally (detached comments ride with the next member)')
        w('and wrote trial\\src\\{Program.cs, MainForm*.cs}. Both builds used the README csc line')
        w('(/target:winexe /platform:x64 /optimize+, same references and manifest), outputs in trial\\out.')
        w('')
        for name in ('orig.log', 'split.log'):
            txt = read_if(os.path.join(trial, 'out', name))
            if txt is not None:
                w('- %s: %s' % (name, txt.strip().replace('\r', '').replace('\n', ' / ') or '(no output)'))
        cmp_txt = read_if(os.path.join(trial, 'out', 'compare.txt'))
        if cmp_txt:
            w('- ilcompare.ps1 (reflection, metadata only; compiler-generated counters, tokens and the')
            w('  per-build GUID masked): ' + cmp_txt.strip().replace('\r', '').replace('\n', ' / '))
        w('')
    w('## Risks for the split commit')
    w('')
    w('1. Source-shape tests read `src\\Program.cs` by name. The file still exists, the code is')
    w('   gone, so they do NOT skip: tests\\WiringTests.cs `Src("Program.cs")` (callers at 2819,')
    w('   2889, 2929 and `InviteSrc()` 3400 -> 3413/3464/3531/3603) and tests\\PromoteTests.cs')
    w('   409-417 (the WndProc line 7357 and `engine.SeeParty(count, now, runOn)` in PollPanel')
    w('   6185) go RED; PromoteTests 473-494 `NoFieldListensToThePanel` (scans for')
    w('   `inpX.TextChanged +=` in Build*) passes VACUOUSLY - a silent loss of that guard. Make all')
    w('   three read Program.cs + every MainForm*.cs, concatenated, in the split commit.')
    w('2. The compile lists name files explicitly: tests\\run-tests.cmd line 9 (`SRC=`) and the')
    w('   README build line (490-494). Both must gain the seven new files.')
    w('3. `#pragma warning disable/restore 649` lives inside `sendSink`\'s range (833-840) and moves')
    w('   with it; `tgTypeProbe` still raises the one CS0649 the original build raises.')
    w('4. The overlay and redesign branches were cut before the split: their edits to a moved')
    w('   member must be re-applied in the new file; a name-keyed script handles moved members,')
    w('   new members need the fallback rule above.')
    w('5. Dead members (kept, move-only): fields `steps`, const `AdvancedContentHeight`, methods')
    w('   `BuildGrips`, `LayoutGrips`, `EyesNote` - no reference in src or tests.')
    w('')
    with open(os.path.join(outdir, 'MAP.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(L) + '\n')

"""Lossless C# 5 tokenizer + member splitter for one source file.

Used by members.py. Handles // and /* */ comments, "..." strings with
escapes, @"..." verbatim strings (doubled quotes), '...' char literals,
and preprocessor lines (#pragma, #if, #region ...).
"""
import bisect
import re

IDENT_START = re.compile(r'[^\W\d]', re.UNICODE)
IDENT_RE = re.compile(r'@?[^\W\d]\w*', re.UNICODE)
NUM_RE = re.compile(
    r'0[xX][0-9A-Fa-f_]+[uUlL]*'
    r'|(?:\d[\d_]*)?\.?\d[\d_]*(?:[eE][+-]?\d+)?[fFdDmMuUlL]*')
# '>>' is deliberately NOT combined: it closes nested generic argument lists.
PUNCT = ['<<=', '==', '!=', '<=', '>=', '=>', '+=', '-=', '*=', '/=', '%=',
         '&=', '|=', '^=', '&&', '||', '++', '--', '->', '??', '::', '<<']

MODIFIERS = {'public', 'private', 'protected', 'internal', 'static', 'readonly',
             'const', 'volatile', 'extern', 'override', 'virtual', 'abstract',
             'sealed', 'new', 'unsafe', 'partial', 'async', 'event', 'implicit',
             'explicit', 'fixed'}
TYPE_KEYWORDS = {'class', 'struct', 'interface', 'enum'}


class Tok(object):
    __slots__ = ('kind', 'start', 'end', 'text')

    def __init__(self, kind, start, end, text):
        self.kind = kind      # ws nl comment pp str chr ident num punct
        self.start = start
        self.end = end
        self.text = text

    def __repr__(self):
        return '%s:%r' % (self.kind, self.text)


class ParseError(Exception):
    pass


def tokenize(s):
    toks = []
    i, n = 0, len(s)
    line_start = True
    while i < n:
        c = s[i]
        if c == '\n':
            toks.append(Tok('nl', i, i + 1, c))
            i += 1
            line_start = True
            continue
        if c in ' \t\r\f\v\ufeff':
            j = i
            while j < n and s[j] in ' \t\r\f\v\ufeff':
                j += 1
            toks.append(Tok('ws', i, j, s[i:j]))
            i = j
            continue
        if c == '#' and line_start:
            j = s.find('\n', i)
            j = n if j < 0 else j
            while j > i and s[j - 1] == '\r':
                j -= 1
            toks.append(Tok('pp', i, j, s[i:j]))
            i = j
            line_start = False
            continue
        line_start = False
        if s.startswith('//', i):
            j = s.find('\n', i)
            j = n if j < 0 else j
            while j > i and s[j - 1] == '\r':
                j -= 1
            toks.append(Tok('comment', i, j, s[i:j]))
            i = j
            continue
        if s.startswith('/*', i):
            j = s.find('*/', i + 2)
            if j < 0:
                raise ParseError('unterminated block comment at %d' % i)
            toks.append(Tok('comment', i, j + 2, s[i:j + 2]))
            i = j + 2
            continue
        if c == '@' and i + 1 < n and s[i + 1] == '"':
            j = _verbatim_end(s, i + 2)
            toks.append(Tok('str', i, j, s[i:j]))
            i = j
            continue
        if c == '$' and i + 1 < n and s[i + 1] in '"@':
            # C# 6 interpolation - not expected under csc 4.x, kept simple.
            if s[i + 1] == '@':
                j = _verbatim_end(s, i + 3)
            else:
                j = _regular_end(s, i + 2)
            toks.append(Tok('str', i, j, s[i:j]))
            i = j
            continue
        if c == '"':
            j = _regular_end(s, i + 1)
            toks.append(Tok('str', i, j, s[i:j]))
            i = j
            continue
        if c == "'":
            j = i + 1
            while True:
                if j >= n or s[j] == '\n':
                    raise ParseError('unterminated char literal at %d' % i)
                if s[j] == '\\':
                    j += 2
                    continue
                if s[j] == "'":
                    j += 1
                    break
                j += 1
            toks.append(Tok('chr', i, j, s[i:j]))
            i = j
            continue
        if IDENT_START.match(c) or (c == '@' and i + 1 < n and IDENT_START.match(s[i + 1])):
            m = IDENT_RE.match(s, i)
            toks.append(Tok('ident', i, m.end(), m.group(0)))
            i = m.end()
            continue
        if c.isdigit() or (c == '.' and i + 1 < n and s[i + 1].isdigit()):
            m = NUM_RE.match(s, i)
            toks.append(Tok('num', i, m.end(), m.group(0)))
            i = m.end()
            continue
        for p in PUNCT:
            if s.startswith(p, i):
                toks.append(Tok('punct', i, i + len(p), p))
                i += len(p)
                break
        else:
            toks.append(Tok('punct', i, i + 1, c))
            i += 1
    return toks


def _regular_end(s, j):
    n = len(s)
    while True:
        if j >= n or s[j] == '\n':
            raise ParseError('unterminated string near %d' % j)
        if s[j] == '\\':
            j += 2
            continue
        if s[j] == '"':
            return j + 1
        j += 1


def _verbatim_end(s, j):
    n = len(s)
    while True:
        if j >= n:
            raise ParseError('unterminated verbatim string near %d' % j)
        if s[j] == '"':
            if j + 1 < n and s[j + 1] == '"':
                j += 2
                continue
            return j + 1
        j += 1


class Source(object):
    """The file, its tokens, the significant tokens and bracket matches."""

    def __init__(self, text):
        self.text = text
        self.toks = tokenize(text)
        joined = ''.join(t.text for t in self.toks)
        if joined != text:
            raise ParseError('tokenizer is not lossless')
        self.sig = [t for t in self.toks if t.kind not in ('ws', 'nl', 'comment', 'pp')]
        self.line_starts = [0] + [m.end() for m in re.finditer('\n', text)]
        self.match = self._match_brackets()

    def line_of(self, offset):
        return bisect.bisect_right(self.line_starts, offset)   # 1-based

    def _match_brackets(self):
        pairs = {')': '(', ']': '[', '}': '{'}
        stack, match = [], {}
        for k, t in enumerate(self.sig):
            if t.kind != 'punct':
                continue
            if t.text in '([{' and len(t.text) == 1:
                stack.append(k)
            elif t.text in pairs:
                if not stack or self.sig[stack[-1]].text != pairs[t.text]:
                    raise ParseError('unbalanced %s at line %d' % (t.text, self.line_of(t.start)))
                o = stack.pop()
                match[o] = k
                match[k] = o
        if stack:
            raise ParseError('unclosed bracket at line %d' % self.line_of(self.sig[stack[-1]].start))
        return match

    def v(self, k):
        return self.sig[k].text

    def is_ident(self, k):
        return self.sig[k].kind == 'ident'

    # ---------------------------------------------------------------
    def split_members(self, lo, hi):
        """Split significant tokens [lo, hi) of a container body into
        member token spans (start, end) inclusive."""
        out = []
        k = lo
        while k < hi:
            j = k
            end = None
            while j < hi:
                t = self.sig[j]
                if t.kind == 'punct' and t.text in ('(', '['):
                    j = self.match[j] + 1
                    continue
                if t.kind == 'punct' and t.text == '{':
                    close = self.match[j]
                    nxt = close + 1
                    if (nxt >= hi or self.sig[nxt].kind == 'ident'
                            or self.sig[nxt].text in ('[', '~', '}')):
                        end = close
                        break
                    j = close + 1
                    continue
                if t.kind == 'punct' and t.text == ';':
                    end = j
                    break
                j += 1
            if end is None:
                raise ParseError('unterminated member starting line %d'
                                 % self.line_of(self.sig[k].start))
            out.append((k, end))
            k = end + 1
        return out

    def skip_generic(self, k, hi):
        """If sig[k] is '<' opening a type argument list, return the index of
        its closing '>', else None."""
        if self.v(k) != '<':
            return None
        depth = 0
        j = k
        allowed_punct = {',', '.', '[', ']', '?', '::', '*'}
        while j < hi:
            t = self.sig[j]
            if t.text == '<':
                depth += 1
            elif t.text == '>':
                depth -= 1
                if depth == 0:
                    nxt = self.v(j + 1) if j + 1 < hi else ';'
                    if nxt in ('(', ')', ']', '}', ':', ';', ',', '.', '?', '==', '!=',
                               '|', '^', '&&', '||', '&', '[', '>', '{', '=') \
                            or self.sig[j + 1].kind == 'ident':
                        return j
                    return None
            elif t.kind == 'ident':
                pass
            elif t.kind == 'punct' and t.text in allowed_punct:
                pass
            else:
                return None
            j += 1
        return None

    def split_top_commas(self, lo, hi):
        """Split [lo, hi) on commas outside (), [], {} and generic <...>."""
        parts, cur = [], lo
        j = lo
        while j < hi:
            t = self.sig[j]
            if t.kind == 'punct' and t.text in ('(', '[', '{'):
                j = self.match[j] + 1
                continue
            if t.kind == 'punct' and t.text == '<' and j > lo and self.sig[j - 1].kind == 'ident':
                g = self.skip_generic(j, hi)
                if g is not None:
                    j = g + 1
                    continue
            if t.kind == 'punct' and t.text == ',':
                parts.append((cur, j))
                cur = j + 1
            j += 1
        parts.append((cur, hi))
        return parts

"""Drop the rules of a shared stylesheet that an app can't use.

The parent's App.css (~320 KB) styles every page of the parent; an app has one
or a few of them. A selector is dropped only when it needs a class (or id) that

  * appears as a word in the source of the parent's OTHER pages, so we know
    whose it is, and
  * appears nowhere in the app: not in its TypeScript, not in its C# (class
    names built from API values), and not as an extension of a prefix or suffix
    the app builds names from (`status-${x}`, 'chip-' + kind, `${tone}-badge`).

A class the parent's source doesn't mention either (third-party widgets,
generated names) is kept. Classes inside :not()/:is()/:where()/:has() are never
grounds for dropping. @keyframes, @font-face, custom properties and element
rules always stay. Pure functions only.
"""
from __future__ import annotations

import re

_WORD = re.compile(r"-?[A-Za-z_][\w-]*")


def words(sources: list[str]) -> set[str]:
    """Every identifier-like word (hyphens included) in the sources."""
    out: set[str] = set()
    for s in sources:
        out.update(_WORD.findall(s))
    return out


# A class-name fragment next to a hole: `foo-${x}`, `${x}-foo`, 'foo-' + x, x + '-foo'.
_PREFIX = re.compile(r"([A-Za-z_][\w-]*[-_])(?:\$?\{|['\"`]\s*\+|['\"`]\s*,)")
_PREFIX_TIGHT = re.compile(r"([A-Za-z_][\w-]{2,})\$\{")
_SUFFIX = re.compile(r"(?:\}|\+\s*['\"`])([-_][\w-]*\w)")


class Unused:
    """Callable: is this class/id certainly unused by the app?"""

    def __init__(self, app_sources: list[str], parent_words: set[str]) -> None:
        self.app = words(app_sources)
        self.parent = parent_words
        text = "\n".join(app_sources)
        self.prefixes = tuple({m for m in _PREFIX.findall(text)} | {m for m in _PREFIX_TIGHT.findall(text)})
        self.suffixes = tuple(set(_SUFFIX.findall(text)))

    def __call__(self, name: str) -> bool:
        if name in self.app or name not in self.parent:
            return False
        return not (name.startswith(self.prefixes) or name.endswith(self.suffixes))


def _skip_string(s: str, i: int) -> int:
    q, i = s[i], i + 1
    while i < len(s) and s[i] != q:
        i += 2 if s[i] == "\\" else 1
    return i + 1


def _scan(s: str, i: int, stops: str) -> int:
    """Index of the first top-level char of `stops` from i (strings, comments and
    parentheses skipped), or len(s)."""
    depth = 0
    while i < len(s):
        c = s[i]
        if s.startswith("/*", i):
            k = s.find("*/", i + 2)
            i = len(s) if k < 0 else k + 2
            continue
        if c in "\"'":
            i = _skip_string(s, i)
            continue
        if c == "\\":
            i += 2
            continue
        if c in "([":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif depth <= 0 and c in stops:
            return i
        i += 1
    return len(s)


def _block_end(s: str, open_at: int) -> int:
    """Index of the } closing the { at open_at."""
    i, depth = open_at, 0
    while i < len(s):
        i = _scan(s, i, "{}")
        if i >= len(s):
            return len(s)
        depth += 1 if s[i] == "{" else -1
        if depth == 0:
            return i
        i += 1
    return len(s)


def _required(selector: str) -> set[str]:
    """Classes and ids the selector can't match without."""
    s = re.sub(r"/\*.*?\*/", " ", selector, flags=re.S)
    out, depth, i = [], 0, 0
    while i < len(s):                   # drop (...) and [...] with their contents
        c = s[i]
        if c == "\\":
            return set()                # escaped class name: leave it alone
        if c in "([":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif depth == 0:
            out.append(c)
        i += 1
    return set(re.findall(r"[.#](-?[A-Za-z_][\w-]*)", "".join(out)))


def _split_selectors(prelude: str) -> list[str]:
    out, i = [], 0
    while i <= len(prelude):
        k = _scan(prelude, i, ",")
        out.append(prelude[i:k])
        i = k + 1
    return out


_NESTING = re.compile(r"@(?:media|supports|layer|container)\b", re.I)


def purge(css: str, unused) -> str:
    """css without the rules (or the selectors of a list) that need an unused class."""
    out: list[str] = []
    i = 0
    while i < len(css):
        k = _scan(css, i, "{;}")
        if k >= len(css) or css[k] != "{":
            out.append(css[i:k + 1])       # @import/@charset, stray text
            i = k + 1
            continue
        end = _block_end(css, k)
        prelude, body = css[i:k], css[k + 1:end]
        lead = re.match(r"(?:\s|/\*.*?\*/)*", prelude, re.S).end()
        head = prelude[lead:]
        if head.startswith("@"):
            if _NESTING.match(head):
                inner = purge(body, unused)
                if re.sub(r"/\*.*?\*/|\s", "", inner, flags=re.S):
                    out.append(prelude + "{" + inner + "}")
            else:
                out.append(css[i:end + 1])
        else:
            sels = _split_selectors(head)
            kept = [x for x in sels if not any(unused(c) for c in _required(x))]
            if kept:
                new = head if len(kept) == len(sels) else ",".join(kept).strip() + " "
                out.append(prelude[:lead] + new + "{" + body + "}")
        i = end + 1
    return re.sub(r"\n{3,}", "\n\n", "".join(out))

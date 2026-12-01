"""The verses of a USFM edition as plain text, keyed by (canonical book, chapter, verse).

Footnotes and cross references are dropped, section headings, references under them, psalm titles and
acrostic letters are not verse text, and character markers (\\nd, \\wj, \\add, \\qs) keep their words. A
file's book is the canonical ordinal its name begins with (01 Genesis to 66 Revelation; the Reina-Valera's
files begin one higher, 02 Genesis).
"""
import os
import re

NOT_VERSE = {'id', 'ide', 'h', 'toc1', 'toc2', 'toc3', 'mt', 'mt1', 'mt2', 's', 's1', 's2', 's3', 'r', 'd', 'qa',
             'ms', 'mr', 'sp', 'rem', 'cl'}
NOTE = re.compile(r'\\(f|x|fe)\s.*?\\\1\*', re.S)
CHARACTER = re.compile(r'\\\+?[a-z]+[0-9]*\*?')
LINE = re.compile(r'^\\([a-z]+[0-9]*)\s?(.*)$')
VERSE = re.compile(r'^(\d+)(?:-\d+)?\s?(.*)$', re.S)


def read(folder, first_ordinal=1):
    verses = {}
    for name in sorted(os.listdir(folder)):
        if not name.endswith(('.usfm', '.SFM', '.sfm')):
            continue
        number = re.match(r'(\d+)', name)
        if not number:
            continue
        book = int(number.group(1)) - (first_ordinal - 1)
        if not 1 <= book <= 66:
            continue
        with open(os.path.join(folder, name), encoding='utf-8-sig') as f:
            text = NOTE.sub('', f.read())
        chapter, verse = 0, None
        for raw in text.split('\n'):
            line = raw.strip()
            match = LINE.match(line)
            if match:
                marker, rest = match.groups()
                if marker == 'c':
                    chapter, verse = int(rest.split()[0]), None
                    continue
                if marker in NOT_VERSE:
                    continue
                if marker == 'v':
                    v = VERSE.match(rest)
                    verse = int(v.group(1))
                    rest = v.group(2)
                    verses[(book, chapter, verse)] = ''
            else:
                rest = line
            if verse is None or not rest:
                continue
            words = CHARACTER.sub('', rest)
            words = re.sub(r'\s+', ' ', words).strip()
            if words:
                key = (book, chapter, verse)
                verses[key] = (verses[key] + ' ' + words).strip()
    return verses


def span(verses, book, chapter, verse, end_chapter, end_verse):
    """The verses of one run, in order: (chapter, verse, text)."""
    keys = sorted(k for k in verses if k[0] == book and (chapter, verse) <= (k[1], k[2]) <= (end_chapter, end_verse))
    return [(k[1], k[2], verses[k]) for k in keys]

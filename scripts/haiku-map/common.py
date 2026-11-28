"""What the Haiku pipeline's export and the hand review's converter share: where a text's files are, its settings.

A text has three places, each named by its slug (UBIO, RUSV):
  texts/<slug>/text.json        here, beside the scripts: the translation's name, language, the original each testament
                                is read against, and notes on how its words link (guide linking-conventions)
  exports/<slug>/               here, not in git: export.py's read of the live database, made again when it moved
  Resources/Essenthos/hand-review/<slug>/
                                the retired Codex hand review, kept as evidence: results/<id>.tsv, the verdicts of one
                                chunk (kind, from, to, relation, reason), results/log.tsv and converted.tsv, the results
                                already turned into rulings (that folder's convert.py). prepare.py reads the verdicts as gold.
"""
import json
import os
import re
import threading
import time
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
CORE = HERE.parents[1]
TEXTS = HERE / 'texts'
EXPORTS = HERE / 'exports'
STORE = CORE / 'Resources' / 'Essenthos'
REVIEWS = STORE / 'hand-review'


def now():
    return datetime.now(timezone.utc).isoformat(timespec='seconds')


class TextFolder:
    """One translation: its settings, its export and, if it had one, its hand review."""

    def __init__(self, slug, texts=TEXTS, exports=EXPORTS, reviews=REVIEWS, store=STORE):
        if not re.fullmatch(r'[A-Z0-9][A-Z0-9_-]*', slug or ''):
            raise SystemExit(f'"{slug}" is not a text slug (upper case, as the corpus names it: UBIO, RUSV).')
        self.slug = slug
        self.store = store
        settings = texts / slug / 'text.json'
        if not settings.is_file():
            known = sorted(p.parent.name for p in texts.glob('*/text.json'))
            raise SystemExit(f'{slug} has no {settings}; texts set up: {", ".join(known) or "none"}. '
                             f'Write one like texts/UBIO/text.json to export another.')
        self.settings = json.loads(settings.read_text(encoding='utf-8'))
        for key in ('name', 'language', 'targets', 'notes'):
            if key not in self.settings:
                raise SystemExit(f'{settings} lacks "{key}".')
        self.run = exports / slug
        self.export = self.run / 'export'
        self.review = reviews / slug
        self.results = self.review / 'results'
        self.log = self.results / 'log.tsv'
        self.converted = self.review / 'converted.tsv'

    @property
    def name(self):
        return self.settings['name']

    def target_of(self, book):
        """The original a verse of this canonical book is read against."""
        return self.settings['targets']['nt' if book >= 40 else 'ot']

    @property
    def targets(self):
        return sorted(set(self.settings['targets'].values()))

    def pair(self, target):
        return f'{self.slug}-{target}'

    def rulings(self, target):
        return self.store / 'mapping' / self.pair(target) / 'rulings.tsv'


def pid_alive(pid):
    """Whether a process is running. Never os.kill(pid, 0): on Windows that terminates the process."""
    if not pid or pid <= 0:
        return False
    if os.name == 'nt':
        import ctypes
        kernel = ctypes.windll.kernel32
        handle = kernel.OpenProcess(0x1000, False, int(pid))  # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            return False
        code = ctypes.c_ulong()
        try:
            return bool(kernel.GetExitCodeProcess(handle, ctypes.byref(code))) and code.value == 259  # STILL_ACTIVE
        finally:
            kernel.CloseHandle(handle)
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


class PidLock:
    """A lock file holding the owner's pid; a lock whose process is gone is taken over."""

    def __init__(self, path):
        self.path = path

    def holder(self):
        try:
            pid = int(self.path.read_text(encoding='utf-8').strip() or 0)
        except (OSError, ValueError):
            return None
        return pid if pid != os.getpid() and pid_alive(pid) else None

    def acquire(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        for _ in range(2):
            try:
                fd = os.open(self.path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                os.write(fd, str(os.getpid()).encode())
                os.close(fd)
                return True
            except FileExistsError:
                if self.holder():
                    return False
                try:
                    self.path.unlink()
                except OSError:
                    return False
        return False

    def release(self):
        try:
            if self.path.read_text(encoding='utf-8').strip() == str(os.getpid()):
                self.path.unlink()
        except OSError:
            pass

    def __enter__(self):
        while not self.acquire():
            time.sleep(5)
        return self

    def __exit__(self, *exc):
        self.release()


def atomic_write(path, text):
    """Write whole or not at all: a reader, or a run killed mid-write, never sees half a file."""
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + f'.{os.getpid()}.{threading.get_ident()}.tmp')
    tmp.write_text(text, encoding='utf-8', newline='\n')
    for _ in range(50):
        try:
            os.replace(tmp, path)
            return
        except PermissionError:
            # On Windows a reader holding the file open refuses the replace.
            time.sleep(0.1)
    os.replace(tmp, path)


def read_result(path):
    """The rows of one results file, header and blank lines left out."""
    rows = []
    for line in path.read_text(encoding='utf-8').splitlines():
        cells = line.split('\t')
        if not line.strip() or cells[0] == 'kind':
            continue
        rows.append(cells + [''] * (5 - len(cells)))
    return rows

"""The export on a small made-up text: where a text's files are, the export read back, and a refresh with psql mocked.

Run: python -m unittest discover -s scripts/haiku-map -p "test_*.py"
"""
import csv
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import export
from common import TextFolder

SETTINGS = {'name': 'a test Bible', 'title': 'Test', 'language': 'Testish', 'pass': 'test pass',
            'targets': {'ot': 'BHSA', 'nt': 'NESTLE1904'}, 'notes': ['A note.']}

# id, book, abbr, chapter, number, text
VERSES = [(1, 1, 'Gen', 1, '1', 'TST'), (2, 1, 'Gen', 1, '2', 'TST'), (3, 1, 'Gen', 1, '3', 'TST'),
          (4, 1, 'Gen', 2, '1', 'TST'), (5, 40, 'Matt', 1, '1', 'TST'),
          (11, 1, 'Gen', 1, '1', 'BHSA'), (12, 1, 'Gen', 1, '2', 'BHSA'), (13, 1, 'Gen', 1, '3', 'BHSA'),
          (14, 1, 'Gen', 2, '1', 'BHSA'), (15, 1, 'Gen', 2, '2', 'BHSA'), (21, 40, 'Matt', 1, '1', 'NESTLE1904')]
# id, verse, position, text, gloss, strong, elided
WORDS = [(100, 1, 1, 'На', '', '', 'f'), (101, 1, 2, 'початку', '', '', 'f'), (102, 1, 3, 'Бог', '', '', 'f'),
         (110, 11, 1, 'בְּ', 'in', 'H9003', 'f'), (111, 11, 2, 'רֵאשִׁית', 'beginning', 'H7225', 'f'),
         (112, 11, 3, 'אֱלֹהִים', 'God', 'H430', 'f'),
         (200, 2, 1, 'А', '', '', 'f'), (210, 12, 1, 'וְ', 'and', 'H9001', 'f'),
         (300, 3, 1, 'Сказав', '', '', 'f'), (310, 13, 1, 'וַיֹּאמֶר', 'said', 'H559', 'f'),
         (400, 4, 1, 'Скінчились', '', '', 'f'), (410, 14, 1, 'וַיְכֻלּוּ', 'finished', 'H3615', 'f'),
         (411, 15, 1, 'וַיְכַל', 'finished', 'H3615', 'f'),
         (500, 5, 1, 'Родовід', '', '', 'f'), (510, 21, 1, 'Βίβλος', 'book', 'G976', 'f')]
# link id, target, method, confidence, relation, side, word
LINKS = [(1, 'BHSA', 'aligner', '0.90', 'renders', 'from', 100), (1, 'BHSA', 'aligner', '0.90', 'renders', 'from', 101),
         (1, 'BHSA', 'aligner', '0.90', 'renders', 'to', 111),
         (2, 'BHSA', 'aligner', '0.80', 'renders', 'from', 102), (2, 'BHSA', 'aligner', '0.80', 'renders', 'to', 112),
         (3, 'NESTLE1904', 'aligner', '0.70', 'renders', 'from', 500),
         (3, 'NESTLE1904', 'aligner', '0.70', 'renders', 'to', 510)]
FRAME = [(1, 11), (2, 12), (3, 13), (4, 14), (4, 15), (5, 21)]
TABLES = {'verses': VERSES, 'words': WORDS, 'links': LINKS, 'frame': FRAME}


def write(path, rows):
    with open(path, 'w', encoding='utf-8', newline='') as handle:
        csv.writer(handle, delimiter='\t', lineterminator='\n').writerows(rows)


def folders(base):
    """A text set up as the pipeline lays it out, under a scratch folder."""
    paths = {k: Path(base) / k for k in ('texts', 'exports', 'reviews', 'store')}
    (paths['texts'] / 'TST').mkdir(parents=True)
    (paths['texts'] / 'TST' / 'text.json').write_text(json.dumps(SETTINGS), encoding='utf-8')
    return TextFolder('TST', **paths), paths


def write_export(text):
    text.export.mkdir(parents=True, exist_ok=True)
    for name, table in TABLES.items():
        write(text.export / f'{name}.tsv', table)


class World(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.text, self.paths = folders(temp.name)


class TextFolderTests(World):
    def test_settings_come_from_texts_the_export_goes_to_exports_and_verdicts_are_read_from_the_review(self):
        self.assertEqual(self.text.export, self.paths['exports'] / 'TST' / 'export')
        self.assertEqual(self.text.results, self.paths['reviews'] / 'TST' / 'results')
        self.assertEqual(self.text.rulings('BHSA'), self.paths['store'] / 'mapping' / 'TST-BHSA' / 'rulings.tsv')
        self.assertEqual(self.text.targets, ['BHSA', 'NESTLE1904'])
        self.assertEqual(self.text.target_of(40), 'NESTLE1904')

    def test_a_text_with_no_settings_is_refused_naming_the_texts_set_up(self):
        with self.assertRaises(SystemExit) as refused:
            TextFolder('NONE', **self.paths)
        self.assertIn('texts set up: TST', str(refused.exception))


class CorpusTests(World):
    def test_the_export_reads_back_by_address(self):
        write_export(self.text)
        corpus = export.Corpus(self.text.export, 'TST')
        self.assertEqual(corpus.address(1), '1.1:1')
        self.assertEqual(corpus.word_address(101), '1.1:1.2')
        self.assertEqual(corpus.links[1], (('BHSA', 'aligner', '0.90', 'renders'), [100, 101], [111]))
        self.assertEqual(corpus.frame[4], {14, 15})
        self.assertEqual([w[0] for w in corpus.words[11]], [110, 111, 112])


class RefreshTests(World):
    def fake_psql(self, links):
        def psql(sql, out=None, timeout=0):
            if out is None:
                return f'4242\t{links}\n'
            name = next(n for n, q in export.queries(self.text).items() if q in sql)
            write(out, TABLES[name])
        return psql

    def test_an_export_is_made_whole_recorded_and_made_again_only_when_the_database_moved(self):
        with mock.patch.object(export, 'psql', self.fake_psql(7)):
            self.assertEqual(export.refresh(self.text, log=lambda _: None), 'there is no export yet')
            self.assertEqual(sorted(p.name for p in self.text.export.iterdir()),
                             ['frame.tsv', 'links.tsv', 'verses.tsv', 'words.tsv'])
            self.assertFalse((self.text.run / 'export.new').exists())
            record = export.current(self.text)
            self.assertEqual(record['fingerprint'], {'database': '4242', 'links': 7})
            self.assertEqual(record['rows']['words'], len(WORDS))
            self.assertIsNone(export.refresh(self.text, log=lambda _: None))
        with mock.patch.object(export, 'psql', self.fake_psql(8)):
            self.assertIn('the database changed', export.stale(self.text))


if __name__ == '__main__':
    unittest.main()

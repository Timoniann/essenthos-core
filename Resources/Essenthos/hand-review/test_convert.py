"""The hand review's conversion to rulings on a small made-up text, and the tally of the verdicts on disk.

Run: python -m unittest discover -s Resources/Essenthos/hand-review -p "test_*.py"
"""
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / 'scripts' / 'haiku-map'))
import convert  # noqa: E402
import export  # noqa: E402
from common import read_result  # noqa: E402
from test_export import folders, write_export  # noqa: E402


class World(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.text, paths = folders(temp.name)
        self.store = paths['store']
        write_export(self.text)
        self.corpus = export.Corpus(self.text.export, 'TST')

    def result(self, name, lines):
        self.text.results.mkdir(parents=True, exist_ok=True)
        (self.text.results / name).write_text('kind\tfrom\tto\trelation\treason\n' + ''.join(l + '\n' for l in lines),
                                              encoding='utf-8')


class ConvertTests(World):
    def setUp(self):
        super().setUp()
        for pair in ('TST-BHSA', 'TST-NESTLE1904'):
            (self.store / 'mapping' / pair).mkdir(parents=True)
            (self.store / 'mapping' / pair / 'rulings.tsv').write_text(
                '# product x\naction\tfrom\tto\trelation\tsource\treason\n', encoding='utf-8')
        (self.store / 'mapping' / 'TST-BHSA' / 'rulings.tsv').write_text(
            'action\tfrom\tto\trelation\tsource\treason\naccept\t1.1:3.1\t1.1:3.1\trenders\t\tearlier\n',
            encoding='utf-8')
        self.links = convert.Links(self.corpus, self.text)

    def test_a_refusal_of_part_of_a_link_refuses_its_shape_and_accepts_the_rest(self):
        self.result('a.tsv', ['fixed\t1.1:1\t\t\tx', 'refuse\t1.1:1.1\t1.1:1.2\t\tНа is the prefix',
                              'accept\t1.1:1.1\t1.1:1.1\trenders\tНа = בְּ'])
        log = {'a.tsv': {'at': '2026-11-26T10:00:00+00:00', 'model': 'gpt-6.2-sol', 'effort': 'high'}}
        new, dropped, stale, per_file, verdicts = convert.convert(
            self.text, self.links, [self.text.results / 'a.tsv'], log, '2026-11-26')
        prefix = 'Codex review 2026-11-26 (gpt-6.2-sol high), test pass: '
        self.assertEqual(new['BHSA'], [
            ['refuse', '1.1:1.1 1.1:1.2', '1.1:1.2', '', '', prefix + 'На is the prefix'],
            ['accept', '1.1:1.2', '1.1:1.2', 'renders', '', prefix + 'На is the prefix (the rest of a partly wrong link)'],
            ['accept', '1.1:1.1', '1.1:1.1', 'renders', '', prefix + 'На = בְּ']])
        self.assertEqual(verdicts['fixed'], 1)
        self.assertEqual(stale, [])

    def test_a_refusal_of_a_link_gone_since_and_an_accept_of_a_word_gone_since_are_dropped_and_reported(self):
        self.result('b.tsv', ['refuse\t1.1:1.3\t1.1:1.1\t\tgone', 'accept\t1.1:1.9\t1.1:1.1\trenders\tgone',
                              'accept\t1.1:3.1\t1.1:3.1\trenders\talready pinned'])
        new, dropped, stale, _, _ = convert.convert(self.text, self.links, [self.text.results / 'b.tsv'], {}, 'today')
        self.assertEqual(new['BHSA'], [])
        self.assertEqual(dropped['refuse: no such link now'], 1)
        self.assertEqual(dropped['accept: a word is not in the database now'], 1)
        self.assertEqual(dropped['accept: over a word an earlier accept pins'], 1)
        self.assertEqual(len(stale), 2)

    def test_the_tally_counts_the_verdicts_on_disk(self):
        self.result('c.tsv', ['ok\t1.1:1\t\t\t', 'unsure\t1.1:2\t\t\twhy', 'accept\t1.1:2.1\t1.1:2.1\trenders\tx'])
        tally = convert.ResultTally(self.text).read()
        self.assertEqual(tally['reviewed'], {'1.1:1': 'ok', '1.1:2': 'unsure'})
        self.assertEqual(tally['counts']['accept'], 1)
        self.assertEqual(len(read_result(self.text.results / 'c.tsv')), 3)


if __name__ == '__main__':
    unittest.main()

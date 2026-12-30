"""Metric tests, no WPF build, speech models or sound devices needed."""
import unittest
from speech_quality import tokens, distance, metrics, score


class Scoring(unittest.TestCase):
    def test_units(self):
        self.assertEqual(tokens('Ｏpen，Ｗｏｒｄ！'), ['open', 'word'])
        self.assertEqual(tokens('请打开 Word。'), ['请','打','开','word'])
        self.assertEqual(distance(tokens('open word'), tokens('open the world')), 2)
        self.assertEqual(distance(tokens('你好'), []), 2)
        self.assertEqual(distance([], ['hello']), 1)

    def test_missing_and_split_and_noise(self):
        samples = [dict(group='轻声',lang='en',ref='Word',start=0,end=500,gain=.01,rate=0),
                   dict(group='停顿与改口',lang='en',ref='Open Word',start=2000,end=3200,gain=1,rate=0),
                   dict(group='机壳',lang='noise',ref='',start=5000,end=7000,gain=1,rate=0)]
        turns = [dict(Start=2000,End=2300,Raw='Open',first=2360,final=2400),
                 dict(Start=2700,End=3200,Raw='word.',first=3410,final=3620),
                 dict(Start=5300,End=5600,Raw='Yeah.',first=5900,final=5990)]
        ranked = [dict(Raw=t['Raw'], Choices=[], Without=[]) for t in turns]
        rows = score(samples, turns, ranked, False)
        self.assertEqual(rows[1]['first_ms'],360)
        self.assertEqual(rows[1]['final_ms'],420)
        self.assertTrue(rows[1]['exact'])
        result = metrics(rows)
        self.assertEqual(result['轻声未转写'], '1/1 (100.0%)')
        self.assertEqual(result['英文 WER'], '1/3 (33.3%)')
        self.assertEqual(result['噪声窗口误触发'], '1/1 (100.0%)')
        self.assertNotIn('first_ms', score(samples,turns,ranked,True)[1])

    def test_edges_not_inferred_from_vad_or_spelling(self):
        sample = dict(group='轻声',lang='en',ref='Word',start=100,end=550,gain=.01,rate=0)
        turn = dict(Start=250,End=430,Raw='Word',capture_start=90,capture_end=560)
        result = dict(Raw='Word',Choices=[],Without=[])
        row = score([sample],[turn],[result],True)[0]
        self.assertEqual((row['head_loss_ms'],row['tail_loss_ms']), (0,0))
        turn.update(capture_start=125,capture_end=520)
        row = score([sample],[turn],[result],True)[0]
        self.assertEqual((row['head_loss_ms'],row['tail_loss_ms']), (25,30))
        self.assertTrue(row['exact'])

    def test_wrong_candidate_and_mutation(self):
        samples = [dict(group='短词',lang='en',ref='Word',start=0,end=500,gain=1,rate=0)]
        turns = [dict(Start=0,End=500,Raw='What?')]
        ranked = [dict(Raw='What?',Choices=[dict(Text='Word',Hint='上下文 · 前文提及')],Without=['World','Word'])]
        r = score(samples,turns,ranked,True)[0]
        self.assertEqual((r['exact'],r['position'],r['without']), (False,1,2))
        turns[0]['Raw']='Word'
        self.assertTrue(score(samples,turns,ranked,True)[0]['wrong_change'])


if __name__ == '__main__':
    unittest.main()

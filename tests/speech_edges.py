"""Run after build.ps1 -Testing and speech_quality.py. Synthetic waveform edges only."""
import json
import sys
import wave
from array import array
from pathlib import Path
from speech_quality import RATE, replay, save, tokens


def check(source):
    samples = json.loads((source/'manifest.json').read_text(encoding='utf8'))
    with wave.open(str(source/'track.wav'),'rb') as f:
        assert f.getframerate()==RATE and f.getnchannels()==1 and f.getsampwidth()==2
        audio = array('h',f.readframes(f.getnframes()))
    folder = source/'edges'
    folder.mkdir(exist_ok=True)
    track, cases = array('h'), []
    for edge in ('head','tail'):
        for ref in ('请打开文档','Open Word','请打开这份文档','今天的会议几点开始'):
            s = next(s for s in samples if s['ref']==ref)
            clip = audio[int(s['start']*16):int(s['end']*16)]
            for gain in (.002,.004,.007,.009):
                track.extend([0]*18500)
                start = len(track)
                for j,v in enumerate(clip):
                    soft = j<7050 if edge=='head' else j>=len(clip)-6000
                    track.append(round(v*(gain if soft else .18)/s['gain']))
                cases.append(dict(ref=ref,edge=edge,gain=gain,start=start/16,end=len(track)/16))
    track.extend([0]*RATE)
    with wave.open(str(folder/'track.wav'),'wb') as f:
        f.setparams((1,2,RATE,0,'NONE','none'))
        f.writeframes(track.tobytes())
    turns,usage = replay(folder,True,True)
    assert len(cases)==len(turns), (len(cases),len(turns))
    for c,t in zip(cases,turns):
        assert t['Start']<c['end'] and t['End']>c['start'], (c,t)
        c.update(text=t['Raw'], correct=tokens(c['ref'])==tokens(t['Raw']),
                 head_margin_ms=c['start']-t['capture_start'],tail_margin_ms=t['capture_end']-c['end'],
                 pre_ms=t['pre_ms'],post_ms=t['post_ms'])
    save(folder/'edge-report.json',cases)
    for edge in ('head','tail'):
        sub=[c for c in cases if c['edge']==edge]
        print(edge, 'exact', sum(c['correct'] for c in sub), '/', len(sub),
              'smallest audio margin (ms)', min(c[edge+'_margin_ms'] for c in sub))
    assert any(c['pre_ms']>264 for c in cases), 'no adaptive pre-roll'
    assert any(c['post_ms']>250 for c in cases), 'no adaptive tail'
    for c in cases:
        assert min(c['head_margin_ms'],c['tail_margin_ms'])>=0, c
    print('PASS: both edges included, 32 separate turns, no lost or extra turns')


if __name__=='__main__':
    check(Path(sys.argv[1]).resolve())

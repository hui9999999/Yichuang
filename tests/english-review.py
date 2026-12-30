"""Use local fixtures only: build.ps1 -Testing, tests/word-review.ps1 and
Whisper Base in .tools/whisper-qa/SpeechModels/base or the app model store.
No microphone, network or playback. Run from the project root.
"""
from pathlib import Path
import os,base64,subprocess,time
v=Path(__file__).resolve().parents[1]/'.tools'/'voice'
model=v.parent/'whisper-qa/SpeechModels/base'
if not model.exists():model=Path(os.environ['LOCALAPPDATA'])/'Yichuang/SpeechModels/base'
def run(path,mode,compare=False,kind='mic-replay',code='auto',folder=model,idle=False):
 env=dict(os.environ,YICHUANG_FAST_REPLAY='0' if idle else '1',YICHUANG_TEST_IDLE='1' if idle else '0',YICHUANG_WORD_REVIEW='1',YICHUANG_REVIEW_MODE=str(mode),YICHUANG_REVIEW_MODEL='base',YICHUANG_REVIEW_FOLDER=str(folder),YICHUANG_COMPARE=str(int(compare)))
 env.pop('YICHUANG_PLAYBACK_GATE',None)
 out=[];start=time.monotonic()
 with subprocess.Popen([str(v/'Yichuang.Speech.exe'),kind,'sense',code,'2'],cwd=v,stdin=-1,stdout=-1,stderr=-1,env=env,creationflags=subprocess.CREATE_NO_WINDOW) as p:
  p.stdin.write(b'\n'+base64.b64encode(str(path.resolve()).encode())+b'\n');p.stdin.flush()
  for line in p.stdout:
   fields=line.decode().rstrip('\r\n').split(' ');op=fields[0];dec=lambda a:base64.b64decode(a).decode()
   if op in ['error','review','comparison','text','review-unavailable','review-idle','done','draft']:
    result=[op]
    if op=='text':result+=[fields[4],dec(fields[3])] if len(fields)>4 else [dec(fields[3])]
    if op=='review':result+=[fields[1]]+list(map(dec,fields[2:]))
    if op in ('error','comparison'):result+=list(map(dec,fields[1:]))
    print(round(time.monotonic()-start,2),result,flush=True);out.append(result)
  assert p.wait()==0 and out[-1]==['done'],(out,p.stderr.read()[:500])
 return out
if __name__=='__main__':
 words=v.parent/'word-qa/words.wav'
 assert model.exists() and words.exists()
 ops=lambda out:[p[0] for p in out]
 check=run(words,1)
 assert ops(check).index('text')<ops(check).index('review')
 for p in check:
  if p[0]=='review':assert ['text',p[1],p[2]] in check
 check=run(words,2,True)
 assert ops(check)==['comparison','done'] and all(check[0][1:]),check
 for check in (run(words,0),run(words,1,kind='replay'),run(words,1,code='zh')):
  assert 'review' not in ops(check) and 'text' in ops(check)
 check=run(words,1,folder=v/'nonexistent')
 assert 'review-unavailable' in ops(check) and 'text' in ops(check) and 'review' not in ops(check)
 check=run(words,2,idle=True)
 assert 'review-idle' in ops(check) and 'review' in ops(check)[ops(check).index('review-idle')+1:]
 assert any(p[0]=='review' and p[2].lower().startswith('open word') and p[3] and p[4] for p in check)
 print('PASS: asynchronous review, local diagnostics, opt-out, language isolation, fallback, idle/reload')

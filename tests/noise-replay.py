from pathlib import Path
import array,base64,math,os,random,subprocess,tempfile,time,wave,shutil
root=Path(__file__).resolve().parents[1]/'.tools'/'voice'
def run(path,noise=1,kind='mic-replay',profile=1,live=1,folder=root):
    env=dict(os.environ,YICHUANG_FAST_REPLAY='1',YICHUANG_NOISE_TEST='1',YICHUANG_MIC_MODE=str(profile),YICHUANG_MIC_NOISE=str(noise),YICHUANG_MIC_SENS='65',YICHUANG_WORD_REVIEW='1',YICHUANG_FILE_NOISE=str(int(bool(noise))))
    env.pop('YICHUANG_PLAYBACK_GATE',None)
    with subprocess.Popen([str(folder/'Yichuang.Speech.exe'),kind,'sense','auto',str(live)],cwd=root,env=env,stdin=-1,stdout=-1,creationflags=subprocess.CREATE_NO_WINDOW) as p:
        p.stdin.write(b'\n'+base64.b64encode(str(path.resolve()).encode())+b'\n');p.stdin.flush()
        result=[];levels=[];choices=[];draft=[];done=False
        for line in p.stdout:
            f=line.split()
            if f[0]==b'error':raise Exception(base64.b64decode(f[1]).decode())
            if f[0]==b'level':levels.append([int(x) for x in f[1:]])
            if f[0]==b'text':result.append(base64.b64decode(f[3]).decode())
            if f[0]==b'draft':draft.append(base64.b64decode(f[3]).decode())
            if f[0]==b'selection':choices.append(int(f[1]))
            if f[0]==b'done':done=True
        assert done and p.wait()==0
        return result,levels,choices,draft

def save(path,samples,rate):
    with wave.open(str(path),'wb') as f:
        f.setparams((1,2,rate,0,'NONE',''));f.writeframes(array.array('h',(max(-32768,min(32767,round(s))) for s in samples)).tobytes())

def knock(t,hz,tau):
    if t<0 or t>.65:return 0
    return math.exp(-t/tau)*(11000*math.sin(6.283*t*hz)+4100*math.sin(6.283*t*hz*2.1)+2900*math.sin(6.283*t*hz*3.4))

def impacts(rate):
    r=random.Random(475)
    for hz in [125,180,240,350,540,720,1200]:
        for tau in [.032,.066,.105]:
            for j in range(rate*13//10):
                t=j/rate-.24
                yield knock(t,hz,tau)+r.gauss(0,12)+(r.gauss(0,2400) if 0<=t<.003 else 0)

if __name__=='__main__':
    with tempfile.TemporaryDirectory(dir=root) as d:
        path=Path(d)/'knocks.wav';save(path,impacts(48000),48000)
        for mode in [0,1]:
            t=time.perf_counter();text,levels,sel,draft=run(path,mode)
            assert not text and not draft
            assert all(len(l)==11 and l[7]==1 for l in levels) if mode else all(len(l)==7 for l in levels)
            print('impacts',mode,text,sel,draft,'time',time.perf_counter()-t,flush=True)
        with wave.open(str(root/'en.wav')) as f: english=array.array('h',f.readframes(f.getnframes()))
        for rate in [16000,44100,48000]:
            r=random.Random(5)
            save(path,(r.gauss(0,140)+180*math.sin(i*6.283*130/rate)+(.5*english[i*16000//rate-16000] if i>=rate else 0) for i in range(rate+len(english)*rate//16000)),rate)
            text,levels,sel,draft=run(path)
            assert sel==[1] and '50 pieces of gold' in ' '.join(text), (text,sel)
            assert levels[5][9]<levels[5][8]-5
            print(rate,text,sel,'noise dBFS:',levels[5][8:10],flush=True)

        for mode,kind in [(2,'mic-replay'),(3,'mic-replay'),(1,'file'),(0,'file')]:
            text,_,sel,_=run(path,mode,kind)
            assert (1 in sel)==bool(mode) and text,(mode,kind,text,sel)
        samples=[]
        for word in ['Yeah','Yes','No','Word','Open Word','嗯','好','对']:
            with wave.open(str(root.parent/'noise-qa'/(word+'.wav'))) as f:
                samples.append(array.array('h',f.readframes(f.getnframes())))
        for gain in [1,.012]:
            save(path,(x*gain for clip in samples for x in [0]*8000+list(clip)+[0]*8000),16000)
            for mode in [0,1]:
                text,levels,sel,draft=run(path,mode)
                if mode==0:baseline=text
                assert text==baseline and len(text)==8 and 'open word' in text[4].lower() and -1 not in sel
                print('short',gain,mode,text,sel,flush=True)
        for gap in [0,.12,-.24]:
            clip=samples[4]
            save(path,(knock(i/16000+gap,155,.045)+(.14*clip[i] if 0<=i<len(clip) else 0) for i in range(-8000,len(clip)+10000)),16000)
            text=run(path)[0];assert 'open word' in ' '.join(text).lower(),text
            print('knock+word',gap,text,flush=True)
        for mode in [2,3]:
            text,_,sel,_=run(root/'en.wav',mode)
            assert set(sel)=={0} and 'gold' in ' '.join(text), (mode,text,sel)
        assert set(run(root/'en.wav',1,'replay')[2])=={0}
        assert set(run(root/'en.wav',1,profile=3)[2])=={0}
        for mode in [0,1]:
            text,_,sel,_=run(root/'en.wav',mode,'file')
            assert set(sel)=={0} and 'gold' in ' '.join(text),(mode,text,sel)
        # A separate worker directory without the optional DLL must still decode.
        for name in ['Yichuang.Speech.exe','NAudio.Core.dll','NAudio.Wasapi.dll','sherpa-onnx.dll','sherpa-onnx-c-api.dll','onnxruntime.dll']:
            shutil.copyfile(root/name,Path(d)/name)
        text,levels,sel,_=run(root/'en.wav',folder=Path(d))
        assert text and set(sel)=={0} and all(l[7]==0 for l in levels)
        print('PASS: noise modes, system bypass, raw, file opt-in, missing DLL fallback')

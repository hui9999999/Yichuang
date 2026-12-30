"""Run after ./build.ps1 -Testing; all input comes from WAV files, never a device."""
import array,base64,concurrent.futures,difflib,math,os,pathlib,random,subprocess,tempfile,wave
root=pathlib.Path(__file__).resolve().parents[1]/'.tools'/'voice'

def play(path,mode,kind='mic-replay',agc='1'):
    env=dict(os.environ,YICHUANG_FAST_REPLAY="1",YICHUANG_MIC_MODE=str(mode),YICHUANG_MIC_SENS='50',YICHUANG_MIC_AGC=agc)
    env.pop('YICHUANG_PLAYBACK_GATE',None)
    with subprocess.Popen([str(root/'Yichuang.Speech.exe'),kind,'sense','auto','2'],cwd=root,env=env,
                          stdin=subprocess.PIPE,stdout=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW) as p:
        p.stdin.write(b'\n'+base64.b64encode(str(path).encode())+b'\n');p.stdin.flush()
        text=[];levels=[];finished=False
        for line in p.stdout:
            fields=line.split()
            if fields[0]==b'error': raise RuntimeError(base64.b64decode(fields[1]).decode())
            if fields[0]==b'text':text.append(base64.b64decode(fields[3]).decode())
            if fields[0]==b'level':levels.append(list(map(int,fields[1:])))
            if fields[0]==b'done':finished=True
        assert finished and p.wait()==0 and levels
        if kind=='meter-replay':assert not text and any(l[2] for l in levels)
        if mode==3 or agc=='0':assert all(l[4]==l[5] for l in levels)
        assert all(l[5]<=0 and 0<=l[6]<=33 for l in levels)
        return ''.join(text),sum(l[2] for l in levels),max(l[6] for l in levels)

def save(path,data):
    with wave.open(str(path),'wb') as f:
        f.setparams((1,2,16000,0,'NONE',''));f.writeframes(array.array('h',data).tobytes())

def compare(path):
    modes=[3,0,1] if path.name.startswith(('zh','en')) else [0,1,2]
    return [(mode,play(path,mode)) for mode in modes]

def main():
    with tempfile.TemporaryDirectory(dir=root) as temp,concurrent.futures.ThreadPoolExecutor(2) as pool:
        folder=pathlib.Path(temp);paths=[];normal={};rng=random.Random(17)
        for lang in ('zh','en'):
            with wave.open(str(root/(lang+'.wav')),'rb') as f:
                data=array.array('h',f.readframes(f.getnframes()))
            for loss in (0,6,12,18,24,30,42,54):
                path=folder/('%s-%02d.wav'%(lang,loss));paths.append(path)
                save(path,(round(x*10**(-loss/20)) for x in data))
        for name in ('silence','noise','clicks'):
            path=folder/(name+'.wav');paths.append(path)
            save(path,(0 if name=='silence' else round(rng.gauss(0,22)+36*math.sin(i*.047)+(rng.gauss(0,1400) if name=='clicks' and i%4000<100 else 0)) for i in range(48000)))
        for path,results in zip(paths,pool.map(compare,paths)):
            lang=path.name[:2];normal.setdefault(lang,results[0][1][0]);reference=normal[lang]
            if lang in ('zh','en'):
                assert reference
                if path.stem.endswith('-00'):assert all(r[1][0]==reference for r in results),results
                if path.stem.endswith('-54'):assert all(len(r[1][0])>len(results[0][1][0]) for r in results[1:]),results
                if path.stem.endswith('-30'):assert results[1][1][0] and results[2][1][0]
            else:assert not any(r[1][0] for r in results),results
            for mode,(text,frames,gain) in results:
                score=round(100*difflib.SequenceMatcher(None,reference,text).ratio())
                print(path.stem,mode,frames,gain,score,text,flush=True)
        play(paths[5],0,'meter-replay')
        play(paths[5],0,agc='0')
        with wave.open(str(paths[0]),'rb') as f: samples=array.array('h',f.readframes(f.getnframes()))
        mixed=folder/'mixed.wav';save(mixed,[round(x*.004) for x in samples]+[0]*8000+list(samples))
        output=play(mixed,0)[0];assert output.count('9')==2,output
        print('quiet -> loud:',output)
        for scale in (1,.008):
            short=folder/'short.wav';save(short,[round(x*scale) for x in samples[:20500]]+[0]*16000)
            print('short clip:',scale,play(short,1))
        print('PASS: microphone replay and VAD-only meter')
if __name__=='__main__':main()

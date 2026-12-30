"""Reproducible synthetic microphone replay. No input devices, network or user history."""
import argparse
import base64
import hashlib
import html
import json
import math
import os
import random
import re
import statistics
import subprocess
import time
import unicodedata
import wave
from array import array
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / '.tools'
VOICE = TOOLS / 'voice'
RATE = 16000
VOICES = {'en': 'Microsoft Zira Desktop', 'zh': 'Microsoft Huihui Desktop'}


def save(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf8')


def fixtures(folder):
    samples, parts = [], []

    def add(group, text, lang='en', rate=0, gain=1, split=None, gap=80):
        ids = []
        for language, fragment in split or [(lang, text)]:
            if fragment:
                ids.append(len(parts))
                parts.append(dict(text=fragment, voice=VOICES[language], rate=rate))
        samples.append(dict(group=group, ref=text, lang=lang, rate=rate, gain=gain, parts=ids, gap=gap))

    for word in ('Word', 'What', 'World', 'Work', 'Would'):
        add('短词', word)
    for cmd in ('Open Excel', 'Open PowerPoint', 'Open Word', 'Open out', 'Check the shipping invoice', 'Open order'):
        add('短命令与对照', cmd)
    for sentence in ('What time is it', 'Please send the document tomorrow', 'Would you like to work here'):
        add('整句', sentence)
    for term in ('DeepSeek', 'PyTorch', 'Codex'):
        add('术语', term)
    for text in ('好', '嗯', '对', '请打开这份文档', '今天的会议几点开始'):
        add('中文', text, 'zh')
    for text, name in [('帮我打开', 'Word'), ('请启动', 'Excel'), ('我在使用', 'Codex')]:
        add('中英混合', text + ' ' + name, 'mixed', split=[('zh', text), ('en', name)])
    for first, second in [('Open', 'Word'), ('I I need', 'help'), ('On Monday', 'no Tuesday')]:
        add('停顿与改口', first + ' ' + second, split=[('en', first), ('en', second)], gap=280)
    for speed in (-2, 2):
        add('变速', 'Open Word', rate=speed)
    for gain in (.06, .015):
        add('轻声', 'Word', gain=gain)
        add('轻声', '请打开文档', 'zh', gain=gain)
    add('远场模拟', 'Open Word', gain=.10)
    add('远场模拟', '现在开始开会', 'zh', gain=.10)
    for noise in ('静音', '风扇', '键盘', '机壳'):
        add(noise, '', 'noise')
    save(folder / 'parts.json', parts)
    subprocess.run(['powershell.exe', '-NoProfile', '-File', str(ROOT / 'tests/quality-synth.ps1'),
                    str(folder)], check=True, timeout=80)
    rng = random.Random(217)
    track = array('h')
    for sample in samples:
        audio = []
        for idx in sample['parts']:
            with wave.open(str(folder / f'part-{idx}.wav'), 'rb') as f:
                assert (f.getframerate(), f.getnchannels(), f.getsampwidth()) == (RATE, 1, 2)
                pcm = array('h', f.readframes(f.getnframes()))
            first = next(i for i, v in enumerate(pcm) if abs(v) > 50)
            last = next(i for i, v in enumerate(reversed(pcm)) if abs(v) > 50)
            if audio:
                audio.extend([0] * (sample['gap'] * 16))
            audio.extend(pcm[first:len(pcm)-last])
        if not audio:
            audio = [0] * (2 * RATE)
        group = sample['group']
        if group == '远场模拟':
            audio = [x + (audio[i-1200] * .35 if i >= 1200 else 0) for i, x in enumerate(audio)]
        audio = [v * sample['gain'] for v in audio]
        if group in ('风扇', '远场模拟'):
            audio = [x + 82 * math.sin(math.tau*120*i/RATE) + rng.gauss(0, 45) for i, x in enumerate(audio)]
        if group in ('机壳', '键盘'):
            for start in range(2500, len(audio)-3200, 4500 if group == '键盘' else 11000):
                for i in range(3200):
                    hit = math.sin(math.tau*190*i/RATE) if group == '机壳' else rng.uniform(-1, 1)
                    audio[start+i] += 12500 * hit * math.exp(-i/(410 if group == '机壳' else 95))
        track.extend([0]*11200)
        sample['start'] = len(track)/16
        track.extend(max(-32768, min(32767, round(x))) for x in audio)
        sample['end'] = len(track)/16
        track.extend([0]*11200)
    with wave.open(str(folder/'track.wav'), 'wb') as f:
        f.setparams((1, 2, RATE, 0, 'NONE', 'none'))
        f.writeframes(track.tobytes())
    save(folder/'manifest.json', samples)
    return samples


def replay(folder, fast, single):
    model = TOOLS/'whisper-qa/SpeechModels/base'
    if not model.exists():
        model = Path(os.environ['LOCALAPPDATA'])/'Yichuang/SpeechModels/base'
    if not single and not model.exists():
        raise FileNotFoundError('Whisper Base 未安装，可用 --single 测试主模型复听')
    env = {k:v for k,v in os.environ.items() if not k.startswith('YICHUANG_')}
    env.update(YICHUANG_WORD_REVIEW='1', YICHUANG_REVIEW_MODE='1', YICHUANG_REVIEW_CONTEXT='1',
               YICHUANG_REVIEW_MODEL='' if single else 'base', YICHUANG_REVIEW_FOLDER=str(model),
               YICHUANG_FAST_REPLAY=str(int(fast)), YICHUANG_QUALITY='1', YICHUANG_BOUNDARY_TEST='1')
    cmd = [str(VOICE/'Yichuang.Speech.exe'), 'mic-replay', 'sense', 'auto', '1']
    turns, drafts, usage, boundaries = {}, {}, {}, {}
    def decode(data):
        return base64.b64decode(data).decode()
    start = time.monotonic()
    ready = None
    op = None
    with (folder.joinpath('worker.log').open('wb') as log,
          subprocess.Popen(cmd, cwd=VOICE, env=env, stdin=-1, stdout=-1, stderr=log,
                           creationflags=subprocess.CREATE_NO_WINDOW) as proc):
        proc.stdin.write(b'\n' + base64.b64encode(str(folder/'track.wav').encode()) + b'\n')
        proc.stdin.flush()
        for packet in proc.stdout:
            now = time.monotonic()
            f = packet.decode().rstrip('\r\n').split(' ')
            op = f[0]
            if op == 'ready':
                ready = now
                usage.update(load_ms=round(1000*(now-start)), audio_ms=int(f[1]))
            elif op == 'level' and len(f) >= 12:
                usage['rnnoise'] = f[8] == '1'
            elif op == 'boundary':
                boundaries[f[1]] = [int(v) for v in f[2:]]
            elif op == 'draft':
                drafts.setdefault(f[1], (now-ready)*1000)
            elif op == 'text':
                final = (now-ready)*1000
                begin, vad_start, vad_end, end = boundaries.pop(f[4])
                turns[f[4]] = dict(Start=int(f[1]), End=int(f[2]), Raw=decode(f[3]),
                                   Second=decode(f[6]) if len(f)>6 else None,
                                   first=drafts.get(f[4], final), final=final,
                                   capture_start=begin/16, capture_end=end/16,
                                   pre_ms=(vad_start-begin)/16, post_ms=(end-vad_end)/16)
            elif op == 'review':
                turn = turns[f[1]]
                assert turn['Raw'] == decode(f[2])
                turn.update(Original=decode(f[3]), Clean=decode(f[4]))
            elif op == 'usage':
                usage.update(cpu_ms=int(f[1]), peak_mib=round(int(f[2])/1048576, 1))
            elif op in ('review-unavailable', 'error', 'noise-unavailable'):
                raise RuntimeError(decode(f[1]) if op=='error' else op)
        if proc.wait(timeout=10) or op!='done' or 'cpu_ms' not in usage:
            raise RuntimeError('回放未完成，请检查测试版构建和 worker.log')
    usage.update(elapsed_ms=round((time.monotonic()-start)*1000), reviews=sum('Original' in t for t in turns.values()))
    if not usage.get('rnnoise'):
        raise RuntimeError('未收到正常的 RNNoise 诊断，请检查降噪组件')
    if not single and not usage['reviews']:
        raise RuntimeError('未收到 Whisper 复核')
    usage['worker_sha256'] = hashlib.sha256((VOICE/'Yichuang.Speech.exe').read_bytes()).hexdigest()
    save(folder/'replay.json', dict(turns=list(turns.values()), usage=usage, fast=fast, single=single))
    return list(turns.values()), usage


def tokens(text):
    text = unicodedata.normalize('NFKC', text).casefold().replace('’', "'")
    return re.findall(r"[a-z0-9]+(?:'[a-z]+)?|[\u3400-\u9fff]|[^\W_a-z0-9]", text)


def distance(ref, hyp):
    prev = list(range(len(hyp)+1))
    for i, x in enumerate(ref, 1):
        row = [i]
        for j, y in enumerate(hyp, 1):
            row.append(min(prev[j]+1, row[j-1]+1, prev[j-1]+(x!=y)))
        prev = row
    return prev[-1]


def fraction(n, total):
    return f'{n}/{total} ({n/total:.1%})' if total else '—'


def rank(folder, turns):
    save(folder/'turns.json', turns)
    out = folder/'ranked.json'
    subprocess.run([str(TOOLS/'Yichuang.Tests.exe'), '--quality-rank', str(folder/'turns.json'), str(out)],
                   cwd=folder, creationflags=subprocess.CREATE_NO_WINDOW, check=True, timeout=25)
    rows = json.loads(out.read_text(encoding='utf-8-sig'))
    assert len(rows) == len(turns)
    return rows


def score(samples, turns, ranked, fast):
    # Match by maximum time overlap, not ordinal position: missed audio must not
    # shift subsequent references. A split sentence is scored as one transcript.
    groups = [[] for _ in samples]
    for t, r in zip(turns, ranked, strict=True):
        overlap = [min(t['End'], s['end'])-max(t['Start'], s['start']) for s in samples]
        index = overlap.index(max(overlap))
        if overlap[index] < -700:
            raise ValueError('unmatched audio segment')
        groups[index].append((t, r))
    rows = []
    for s, segments in zip(samples, groups):
        ref = tokens(s['ref'])
        main = ' '.join(t['Raw'] for t,r in segments)
        after = ' '.join(r['Raw'] for t,r in segments)
        choices = segments[0][1]['Choices'] if len(segments)==1 else []
        baseline = segments[0][1]['Without'] if len(segments)==1 else []
        def position(values):
            return next((i for i,v in enumerate(values, 1) if tokens(v)==ref), None)
        row = dict(group=s['group'], lang=s['lang'], ref=s['ref'], main=main, choices=choices,
                   exact=ref==tokens(main), changed=main!=after, wrong_change=ref==tokens(main) and ref!=tokens(after),
                   position=position(c['Text'] for c in choices), without=position(baseline),
                   promoted=bool(choices and choices[0]['Hint'].startswith('上下文 · ')),
                   segments=len(segments), gain=s['gain'], rate=s['rate'])
        if ref and segments and 'capture_start' in segments[0][0]:
            row.update(head_loss_ms=max(0, segments[0][0]['capture_start']-s['start']),
                       tail_loss_ms=max(0, s['end']-segments[-1][0]['capture_end']))
        if segments and not fast and ref:
            row.update(first_ms=round(segments[0][0]['first']-s['start']),
                       final_ms=round(segments[-1][0]['final']-s['end']))
        rows.append(row)
    return rows


def metrics(rows):
    speech = [r for r in rows if r['ref']]
    wrong = [r for r in speech if not r['exact']]
    right = [r for r in speech if r['exact']]
    noise = [r for r in rows if not r['ref']]
    soft = [r for r in rows if r['group']=='轻声']
    def rate(items, key='exact'):
        return fraction(sum(bool(r[key]) for r in items), len(items))
    result = {}
    for lang, label in [('en','英文 WER'), ('zh','中文 CER')]:
        errors = count = 0
        for r in speech:
            if r['lang'] != lang:
                continue
            a,b = tokens(r['ref']),tokens(r['main'])
            if lang=='zh':
                a,b = list(''.join(a)),list(''.join(b))
            errors += distance(a,b)
            count += len(a)
        result[label] = fraction(errors, count)
    result['主识别整条正确'] = rate(speech)
    for group in dict.fromkeys(r['group'] for r in speech):
        result[group+'完全正确'] = rate([r for r in speech if r['group']==group])
    result['噪声窗口误触发'] = rate(noise, 'segments')
    result['轻声未转写'] = fraction(sum(not r['segments'] for r in soft), len(soft))
    measured = [r for r in speech if 'head_loss_ms' in r]
    if measured:
        for key, title in [('head_loss_ms','句首未覆盖'),('tail_loss_ms','句尾未覆盖')]:
            result[title] = rate(measured, key)
    result['主识别错误中候选覆盖'] = rate(wrong, 'position')
    result['错误中首候选命中 · 不看上下文'] = fraction(sum(r['without']==1 for r in wrong),len(wrong))
    result['错误中首候选命中 · 看上下文'] = fraction(sum(r['position']==1 for r in wrong),len(wrong))
    result['正确原文被上下文提示干扰'] = rate(right, 'promoted')
    result['正确原文被改错'] = rate(right, 'wrong_change')
    for key, label in [('first_ms','起声到首条原文'), ('final_ms','末音到最终原文')]:
        vals = sorted(r[key] for r in speech if key in r)
        if vals:
            result[label+' · P50 / P95'] = f'{statistics.median(vals):.0f} / {vals[math.ceil(.95*len(vals))-1]} ms（{len(vals)} 条）'
    return result


def examples(folder):
    # Inject only hypothetical ASR outputs, never the answer into the ranker.
    cases = [
        (['Open Excel', 'Open PowerPoint'], 'Open order', 'Open border', '', 'Open Word'),
        (['Check the shipping invoice'], 'Open order', '', '', None),
        (['打开办公软件'], 'Open 我的', 'Open mind', '', 'Open Word'),
        (['Open Codex'], 'Open Codix', '', '', 'Open Codex'),
        (['Open Word'], 'Open work', 'Open walk', '', 'Open Word'),
        (['Open Excel'], 'Open out', 'Open out', 'Open out', 'Open Word'),
        (['Open Excel'], 'What time is it?', '', '', None),
    ]
    turns, ends = [], []
    for history, heard, raw, clean, expected in cases:
        for i, text in enumerate(history+[heard]):
            turns.append(dict(Reset=i==0, Start=i*2000, End=i*2000+900, Raw=text))
        turns[-1].update(Original=raw, Clean=clean)
        ends.append(len(turns)-1)
    target = folder/'context'
    target.mkdir(exist_ok=True)
    ranked = rank(target, turns)
    result = []
    for case, index in zip(cases, ends):
        history, heard, raw, clean, expected = case
        row = ranked[index]
        first = next(iter(row['Choices']), {})
        if first.get('Text') != expected or row['Raw'] != heard:
            raise AssertionError((case, row))
        result.append([' → '.join(history), heard, ' / '.join(filter(None, (raw, clean))) or '—',
                       next(iter(row['Without']), '—'), first.get('Text','—'),
                       first.get('Hint','—').split(' · 点按')[0]])
    return result


def report(folder, samples, turns, usage, fast, single):
    rows = score(samples, turns, rank(folder, turns), fast)
    summary = metrics(rows)
    scenarios = examples(folder)
    usage = dict(usage, cpu_pct_one_core=round(100*usage['cpu_ms']/usage['elapsed_ms'],1))
    config = ('快速回放' if fast else '实时节奏回放') + ' · SenseVoice + ' + ('同模型复听' if single else 'Whisper Base')
    usage_text = (f"音频 {usage['audio_ms']/1000:.1f} s · 进程用时 {usage['elapsed_ms']/1000:.1f} s · "
                  f"CPU {usage['cpu_ms']/1000:.1f} s（单核等效 {usage['cpu_pct_one_core']}%） · 峰值工作集 {usage['peak_mib']} MiB · "
                  f"加载到就绪 {usage['load_ms']} ms · Whisper 返回 {usage['reviews']} 段")
    sha = lambda file: hashlib.sha256(file.read_bytes()).hexdigest()
    data = dict(config=config, usage=usage, summary=summary, rows=rows, rule_examples=scenarios, audio_sha256=sha(folder/'track.wav'),
                rank_sha256=sha(TOOLS/'Yichuang.Tests.exe'))
    save(folder/'report.json', data)
    esc = html.escape
    page = ['''<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>译窗 · 语音识别评测</title><style>body{font:15px/1.65 system-ui;margin:4% auto;width:92%;max-width:1100px;color:#213448;background:#f5f7fa}h1{font-size:28px}p,small{color:#53677b}section{display:grid;grid-template-columns:repeat(auto-fit,minmax(226px,1fr));gap:10px}div,table{background:white;border-radius:12px;padding:14px}b{display:block;font-size:18px}table{width:100%;text-align:left;border-spacing:0}td,th{padding:9px;border-bottom:1px solid #edf0f3;overflow-wrap:anywhere}tr.bad{background:#fff3e6}small{display:block}article{overflow:auto}summary{cursor:pointer}</style>
<h1>译窗　语音识别评测</h1>''', f'<p>{config} · 自动语言 / 智能复核 / 默认收音<br>{usage_text}</p>',
            '<p>仅限本机合成样本，非真人准确率。识别延迟不含翻译、窗口绘制及异步复核。橙色为主识别不匹配；候选不是自动改写。</p><section>']
    for label, value in summary.items():
        print(label, value)
        page.append(f'<div>{esc(label)}<b>{esc(value)}</b></div>')
    page.append('''</section><p>英文忽略大小写和句末标点，保留分词差异。WER 按词、CER 按字累计编辑距离；中英混合单列。首候选对照复用同一批模型输出；未转写也计错，多段合并后不拼接候选。干扰指原文正确却将其他词标为上下文建议。噪声按窗口统计。轻声和远场仅为音量、回声和背景噪声模拟。首尾覆盖以有转写的片段所用原声与合成样本边界比较，不计人工补零，不代表中间无漏字。</p>
<article><table><tr><th>样本</th><th>参考文本</th><th>主识别</th><th>候选与来源</th><th>首条 / 最终</th></tr>''')
    for i,r in enumerate(rows,1):
        options = '<br>'.join(esc(c['Text'])+'<small>'+esc(c['Hint'].split(' · 点按')[0])+'</small>' for c in r['choices'])
        timing = f"{r['first_ms']} / {r['final_ms']} ms" if 'first_ms' in r else '—'
        style = '' if r['exact'] else 'bad'
        page.append(f'''<tr class="{style}"><td>{i} · {esc(r['group'])}</td><td>{esc(r['ref']) or '（无语音）'}</td><td>{esc(r['main']) or '—'}</td><td>{options or '—'}</td><td>{timing}</td></tr>''')
    page.append("""</table></article><h2>上下文规则对照</h2><p>以下是独立构造的文字输入，不是实测语音，不计入上述正确率。对照只改变排序时是否使用上文。即使首选改变，原文仍须点选才会修改。</p>
<article><table><tr><th>前文</th><th>假设主识别</th><th>假设复核</th><th>关闭时首选</th><th>开启时首选</th><th>候选依据</th></tr>""")
    for case in scenarios:
        page.append('<tr>'+''.join('<td>'+esc(cell)+'</td>' for cell in case)+'</tr>')
    page.append('</table></article></html>')
    (folder/'report.html').write_text('\n'.join(page), encoding='utf8')
    print(usage_text, folder/'report.html')
    if any(r['changed'] for r in rows):
        raise AssertionError('候选排序改动了原文')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--fast',action='store_true',help='Skip pacing; no latency metrics')
    parser.add_argument('--single',action='store_true',help='SenseVoice only, no Whisper')
    parser.add_argument('--rerank',type=Path,help='Reuse local synthetic replay results')
    args=parser.parse_args()
    if args.rerank:
        folder=args.rerank.resolve()
        samples=json.loads((folder/'manifest.json').read_text(encoding='utf8'))
        info=json.loads((folder/'replay.json').read_text(encoding='utf8'))
        report(folder,samples,**info)
    else:
        folder=TOOLS/time.strftime('speech-quality-%Y%m%d-%H%M%S')
        folder.mkdir()
        samples=fixtures(folder)
        turns,usage=replay(folder,args.fast,args.single)
        report(folder,samples,turns,usage,args.fast,args.single)

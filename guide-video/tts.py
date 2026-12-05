"""대본 문장마다 내레이션 음성(mp3)을 만들고 길이를 기록한다. 결과: build/voice/*.mp3, build/voice.json"""
import asyncio, json, pathlib, subprocess
import edge_tts
from script import SCENES, VOICE, RATE, PITCH

HERE = pathlib.Path(__file__).parent
OUT = HERE / 'build' / 'voice'; OUT.mkdir(parents=True, exist_ok=True)

def duration(f):
    r = subprocess.run(['ffprobe', '-v', 'error', '-show_entries', 'format=duration', '-of', 'csv=p=0', str(f)],
                       capture_output=True, text=True, check=True)
    return float(r.stdout.strip())

async def main():
    meta = {}
    for s in SCENES:
        for i, line in enumerate(s['lines']):
            f = OUT / f"{s['id']}_{i}.mp3"
            await edge_tts.Communicate(line, VOICE, rate=RATE, pitch=PITCH).save(str(f))
            meta[f.stem] = duration(f)
    (HERE / 'build' / 'voice.json').write_text(json.dumps(meta, indent=1), encoding='utf-8')
    print(f'{len(meta)}개 문장, 총 {sum(meta.values()):.1f}초')

asyncio.run(main())

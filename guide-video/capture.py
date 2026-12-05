"""앱 설정 창(index.html)을 실제 Chrome으로 띄워 장면별 화면을 캡처한다.
서버·마이크·음성인식은 가짜로 대체하므로 실행 중인 앱에 영향을 주지 않는다.
결과: build/shot_<name>.png (2배 해상도) + build/shots.json (강조 영역 좌표)
"""
import json, pathlib
from playwright.sync_api import sync_playwright

HERE = pathlib.Path(__file__).parent
APP = HERE.parent
OUT = HERE / 'build'; OUT.mkdir(exist_ok=True)
ORIGIN = 'http://127.0.0.1:8765'   # 가로채므로 실제 서버로 가지 않음 (localhost라 보안 컨텍스트)

INIT = r"""
(() => {
  class FakeSR { constructor(){ this.lang='ko-KR'; } start(){ setTimeout(()=>{ this.onstart && this.onstart(); }, 50); }
    stop(){} abort(){} addEventListener(){} }
  window.SpeechRecognition = window.webkitSpeechRecognition = FakeSR;
  delete window.Translator;
  const devs = [
    { kind:'audioinput', deviceId:'default', label:'기본값 - 노트북 내장 마이크' },
    { kind:'audioinput', deviceId:'bt', label:'무선 마이크 (Bluetooth)' },
    { kind:'audioinput', deviceId:'int', label:'노트북 내장 마이크' },
  ];
  Object.defineProperty(navigator, 'mediaDevices', { value: {
    enumerateDevices: async () => devs,
    getUserMedia: async () => new AudioContext().createMediaStreamDestination().stream,   // 무음 가짜 마이크
    addEventListener(){},
  }});
  localStorage.setItem('pptsub_mic', 'bt');
  localStorage.setItem('pptsub', JSON.stringify({ target:'' }));
})();
"""

HL_CSS = """
.hl { outline:4px solid #ffd43b !important; outline-offset:4px; border-radius:8px;
      box-shadow:0 0 0 10px rgba(255,212,59,.18), 0 0 28px rgba(255,212,59,.55) !important; }
"""

# 장면별: 강조할 요소(선택자, 해당 행/버튼에 테두리) + 화면 상태를 맞추는 JS
SHOTS = {
    'overview': dict(hl=[], js=""),
    'mic':      dict(hl=['#micSel'], js=""),
    'mictest':  dict(hl=['#micSel!card'], js="""
        $('micBar').style.width='62%'; $('micHint').textContent='무선 마이크 (Bluetooth): 잘 들립니다 ✔';
        $('micTest').textContent='테스트 중지'; $('micTest').classList.add('on');"""),
    'recmode':  dict(hl=['#recMode'], js="""
        $('recMode').value='local'; $('sMic').textContent='음성 인식 중 (ko-KR, 기기 내)';"""),
    'lang':     dict(hl=['#lang', '#target'], js="""
        $('target').value='en';"""),
    'testcap':  dict(hl=['#test', '#preview'], js="""
        $('preview').textContent='테스트 자막입니다. 발표 화면 아래에 이렇게 표시됩니다.';"""),
    'quit':     dict(hl=['#quit'], js=""),
}

def fulfill(route):
    url = route.request.url
    path = url[len(ORIGIN):].split('?')[0]
    if path in ('/', '/index.html'):
        return route.fulfill(body=(APP / 'index.html').read_bytes(), content_type='text/html; charset=utf-8')
    if path == '/status':
        return route.fulfill(json={'pptActive': True, 'overlayAlive': True, 'pageCfg': None})
    return route.fulfill(json={'ok': True})

def main():
    meta = {}
    with sync_playwright() as p:
        b = p.chromium.launch(channel='chrome')
        for name, s in SHOTS.items():
            pg = b.new_page(viewport={'width': 520, 'height': 900}, device_scale_factor=2)
            pg.add_init_script(INIT)
            pg.route(ORIGIN + '/**', fulfill)
            pg.goto(ORIGIN + '/')
            pg.add_style_tag(content=HL_CSS)
            pg.wait_for_timeout(1500)            # 상태 표시 갱신 대기
            pg.evaluate("""(js) => { const $ = (id) => document.getElementById(id); eval(js); }""", s['js'])
            boxes = []
            for sel in s['hl']:
                boxes.append(pg.evaluate("""(sel) => {
                    const card = sel.endsWith('!card');
                    let el = document.querySelector(sel.replace('!card', ''));
                    if (card) el = el.closest('.card');
                    else if (el.tagName === 'SELECT' || el.tagName === 'INPUT') el = el.closest('.row') || el;
                    el.classList.add('hl');
                    const r = el.getBoundingClientRect();
                    return [r.left, r.top + scrollY, r.right, r.bottom + scrollY];
                }""", sel))
            pg.wait_for_timeout(200)
            f = OUT / f'shot_{name}.png'
            pg.screenshot(path=str(f), full_page=True)
            h = pg.evaluate('document.documentElement.scrollHeight')
            meta[name] = {'file': f.name, 'boxes': boxes, 'pageH': h, 'scale': 2}
            pg.close()
        b.close()
    (OUT / 'shots.json').write_text(json.dumps(meta, ensure_ascii=False, indent=1), encoding='utf-8')
    print(json.dumps({k: (v['pageH'], len(v['boxes'])) for k, v in meta.items()}, ensure_ascii=False))

if __name__ == '__main__':
    main()

"""장면 그림(1920x1080)을 문장마다 만들고, 내레이션과 합쳐 MP4로 렌더링한다.
결과: PPT자막_사용안내.mp4 (이 폴더)
"""
import json, pathlib, subprocess
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont
from script import SCENES

HERE = pathlib.Path(__file__).parent
B = HERE / 'build'; FR = B / 'frames'; CL = B / 'clips'
FR.mkdir(exist_ok=True); CL.mkdir(exist_ok=True)
SHOTS = json.loads((B / 'shots.json').read_text(encoding='utf-8'))
VOICE = json.loads((B / 'voice.json').read_text(encoding='utf-8'))

W, H = 1920, 1080
BG1, BG2 = (14, 17, 24), (24, 30, 42)
FG, MUTED, ACCENT, YELLOW, RED, OK = (236, 240, 246), (150, 160, 178), (79, 140, 255), (255, 212, 59), (255, 93, 93), (62, 207, 142)
F = 'C:/Windows/Fonts/malgun.ttf'; FB = 'C:/Windows/Fonts/malgunbd.ttf'
def font(size, bold=False): return ImageFont.truetype(FB if bold else F, size)

STEPS = [s for s in SCENES if s['step']]

def _background():
    im = Image.new('RGB', (W, H), BG1)
    d = ImageDraw.Draw(im)
    for y in range(H):                       # 세로 그라데이션
        t = y / H
        d.line([(0, y), (W, y)], fill=tuple(int(BG1[k] + (BG2[k] - BG1[k]) * t) for k in range(3)))
    glow = Image.new('RGB', (W, H), (0, 0, 0))
    ImageDraw.Draw(glow).ellipse([1150, -350, 2350, 650], fill=(28, 52, 110))   # 오른쪽 위 푸른 빛
    return ImageChops.add(im, glow.filter(ImageFilter.GaussianBlur(160)))

_BG = None
def background():                     # 매 프레임 같은 배경: 한 번만 만들고 복사
    global _BG
    if _BG is None: _BG = _background()
    return _BG.copy()

def wrap(d, text, fnt, maxw):
    lines, cur = [], ''
    for word in text.split(' '):
        t = (cur + ' ' + word).strip()
        if d.textlength(t, font=fnt) <= maxw: cur = t
        else: lines.append(cur); cur = word
    lines.append(cur)
    return lines

def rounded(im, box, r, fill, outline=None, width=0):
    ImageDraw.Draw(im).rounded_rectangle(box, r, fill=fill, outline=outline, width=width)

def shadowed(base, img, xy, radius=18):
    x, y = xy
    sh = Image.new('RGBA', (img.width + 80, img.height + 80), (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle([40, 50, 40 + img.width, 50 + img.height], radius, fill=(0, 0, 0, 170))
    base.paste(sh.filter(ImageFilter.GaussianBlur(22)), (x - 40, y - 40), sh.filter(ImageFilter.GaussianBlur(22)))
    mask = Image.new('L', img.size, 0); ImageDraw.Draw(mask).rounded_rectangle([0, 0, img.width - 1, img.height - 1], radius, fill=255)
    base.paste(img, (x, y), mask)

def subtitle(im, text):
    d = ImageDraw.Draw(im)
    fnt = font(40, True)
    lines = wrap(d, text, fnt, 1560)
    lh = 58; h = lh * len(lines) + 40
    y0 = H - 60 - h
    ov = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(ov).rounded_rectangle([140, y0, W - 140, y0 + h], 22, fill=(0, 0, 0, 200))
    im.paste(ov, (0, 0), ov)
    for i, ln in enumerate(lines):
        tw = d.textlength(ln, font=fnt)
        d.text(((W - tw) / 2, y0 + 20 + i * lh), ln, font=fnt, fill=(255, 255, 255))

def progress(im, step):
    d = ImageDraw.Draw(im)
    d.rectangle([0, H - 8, W, H], fill=(40, 46, 58))
    if step: d.rectangle([0, H - 8, int(W * int(step) / len(STEPS)), H], fill=ACCENT)

def left_panel(im, s):
    d = ImageDraw.Draw(im)
    # 단계 번호 배지 + 제목
    d.ellipse([110, 110, 210, 210], fill=ACCENT)
    n = s['step']; fnt = font(54, True)
    d.text((160 - d.textlength(n, font=fnt) / 2, 122), n, font=fnt, fill='white')
    d.text((240, 104), s['title'], font=font(72, True), fill=FG)
    d.text((244, 200), s['sub'], font=font(36), fill=YELLOW)
    # 전체 단계 목록 (현재 단계 강조)
    y = 330
    for st in STEPS:
        cur = st['id'] == s['id']; done = int(st['step']) < int(s['step'])
        col = FG if cur else (MUTED if done else (95, 104, 120))
        if cur: rounded(im, [100, y - 10, 840, y + 50], 14, fill=(36, 48, 74))
        d.text((130, y), f"{st['step']}", font=font(32, True), fill=ACCENT if cur else col)
        d.text((180, y), st['title'], font=font(32, cur), fill=col)
        if done: d.line([(788, y + 24), (800, y + 36), (822, y + 10)], fill=OK, width=5, joint='curve')
        y += 56

def app_window(shot, crop_h=1000, max_h=760, max_w=900):
    m = SHOTS[shot]
    page = Image.open(B / m['file']).convert('RGB')
    sc = m['scale']
    if shot == 'overview' or not m['boxes']:
        crop = page
    else:
        bx = m['boxes']
        top = min(b[1] for b in bx) * sc; bot = max(b[3] for b in bx) * sc
        h = max(crop_h, int(bot - top + 160))
        c = (top + bot) / 2
        y0 = int(min(max(0, c - h / 2), page.height - h)); y0 = max(0, y0)
        if page.height - (y0 + h) < 260: y0 = max(0, page.height - h)   # 끝부분이 애매하게 잘리지 않게
        if y0 < 260: y0 = 0
        crop = page.crop((0, y0, page.width, min(page.height, y0 + h)))
    k = min(max_h / crop.height, max_w / crop.width)
    crop = crop.resize((int(crop.width * k), int(crop.height * k)), Image.LANCZOS)
    # 창 틀(제목 표시줄)
    bar = 44
    win = Image.new('RGB', (crop.width, crop.height + bar), (32, 35, 42))
    d = ImageDraw.Draw(win)
    d.text((18, 8), 'PPT 실시간 자막', font=font(22), fill=(200, 205, 214))
    for i, c in enumerate([(255, 95, 87), (254, 188, 46), (40, 200, 64)]):
        d.ellipse([win.width - 110 + i * 32, 14, win.width - 94 + i * 32, 30], fill=c)
    win.paste(crop, (0, bar))
    return win

# ---- 별도 그림 장면 ----
def icon(im, xy, label, color, hl=False, glyph=''):
    x, y = xy; d = ImageDraw.Draw(im)
    if hl: rounded(im, [x - 22, y - 22, x + 182, y + 222], 22, fill=None, outline=YELLOW, width=5)
    rounded(im, [x + 20, y, x + 140, y + 120], 24, fill=color)
    if glyph:
        big = len(glyph) == 1
        f = font(56 if big else 36, True)
        d.text((x + 80 - d.textlength(glyph, font=f) / 2, y + (22 if big else 36)), glyph, font=f, fill='white')
    f = font(24)
    for i, ln in enumerate(label.split('\n')):
        d.text((x + 80 - d.textlength(ln, font=f) / 2, y + 140 + i * 32), ln, font=f, fill=FG)

def msgbox(im, xy, title, body, w=760):
    x, y = xy; d = ImageDraw.Draw(im)
    f = font(28); lines = []
    for para in body.split('\n'): lines += wrap(d, para, f, w - 150) if para else ['']
    h = 120 + 40 * len(lines) + 90
    box = Image.new('RGB', (w, h), (243, 244, 247)); bd = ImageDraw.Draw(box)
    bd.rectangle([0, 0, w, 54], fill=(255, 255, 255)); bd.text((22, 10), title, font=font(26), fill=(30, 30, 30))
    bd.ellipse([30, 86, 86, 142], fill=ACCENT); bd.text((50, 88), 'i', font=font(40, True), fill='white')
    for i, ln in enumerate(lines): bd.text((110, 84 + i * 40), ln, font=f, fill=(25, 25, 25))
    for j, lab in enumerate(['예(Y)', '아니요(N)']):
        bx = w - 330 + j * 160
        bd.rounded_rectangle([bx, h - 70, bx + 140, h - 22], 6, fill=(255, 255, 255), outline=(0, 103, 192) if j == 0 else (180, 180, 180), width=2)
        bd.text((bx + 70 - bd.textlength(lab, font=font(24)) / 2, h - 64), lab, font=font(24), fill=(20, 20, 20))
    shadowed(im, box, (x, y), radius=10)

def slide(im, box, caption=None, cap_note=None):
    x0, y0, x1, y1 = box
    sw, sh = x1 - x0, y1 - y0
    sl = Image.new('RGB', (sw, sh), (250, 250, 252)); d = ImageDraw.Draw(sl)
    d.rectangle([0, 0, sw, int(sh * 0.2)], fill=(30, 64, 140))
    d.text((50, int(sh * 0.05)), '연료전지의 원리', font=font(int(sh * 0.085), True), fill='white')
    for i, t in enumerate(['수소와 산소의 화학 반응', '전기와 물만 만들어지는 깨끗한 에너지', '자동차·건물·발전소에 활용']):
        yy = int(sh * 0.3) + i * int(sh * 0.12)
        d.ellipse([60, yy + 14, 78, yy + 32], fill=(30, 64, 140))
        d.text((100, yy), t, font=font(int(sh * 0.055)), fill=(40, 40, 50))
    if caption:
        cf = font(int(sh * 0.06), True); tw = d.textlength(caption, font=cf)
        ov = Image.new('RGBA', (sw, sh), (0, 0, 0, 0))
        ImageDraw.Draw(ov).rounded_rectangle([(sw - tw) / 2 - 30, sh - int(sh * 0.17), (sw + tw) / 2 + 30, sh - int(sh * 0.05)], 12, fill=(0, 0, 0, 160))
        sl.paste(ov, (0, 0), ov)
        d.text(((sw - tw) / 2, sh - int(sh * 0.16)), caption, font=cf, fill='white')
    shadowed(im, sl, (x0, y0), radius=8)

def frame(s, i, line):
    im = background()
    d = ImageDraw.Draw(im)
    sid = s['id']
    if sid == 'intro':
        f1 = font(112, True); t = 'PPT 실시간 자막'
        d.text(((W - d.textlength(t, font=f1)) / 2, 150), t, font=f1, fill=FG)
        f2 = font(48); t2 = '사용 안내'
        d.text(((W - d.textlength(t2, font=f2)) / 2, 300), t2, font=f2, fill=YELLOW)
        slide(im, (560, 420, 1360, 870), caption='말하는 내용이 이렇게 자막으로!' if i == 0 else 'Words appear as subtitles!')
    elif sid == 'install':
        left_panel(im, s)
        icon(im, (1000, 300), 'PPT자막_설치.exe', (60, 70, 90), hl=(i == 0), glyph='EXE')
        if i >= 1:
            d.text((1210, 350), '→', font=font(80, True), fill=MUTED)
            icon(im, (1330, 300), 'PPT 실시간 자막\n(바탕화면 아이콘)', ACCENT, hl=(i == 1), glyph='字')
        if i == 1:
            msgbox(im, (960, 560), 'PPT 실시간 자막', "설치가 끝났습니다.\n바탕화면의 'PPT 실시간 자막' 아이콘으로 실행합니다. 지금 실행할까요?")
        if i == 2:
            rounded(im, [960, 560, 1760, 790], 20, fill=(48, 30, 34), outline=RED, width=3)
            d.ellipse([1000, 594, 1048, 642], fill=RED)
            d.text((1024 - d.textlength('!', font=font(34, True)) / 2, 596), '!', font=font(34, True), fill='white')
            d.text((1066, 588), '아무 반응이 없나요?', font=font(38, True), fill=(255, 140, 140))
            d.text((1000, 650), '백신 프로그램 알림에서 차단 기록을 확인하고,', font=font(30), fill=FG)
            d.text((1000, 695), '필요하면 예외(허용)로 등록하세요.', font=font(30), fill=FG)
    elif sid == 'slideshow':
        left_panel(im, s)
        slide(im, (930, 150, 1810, 645), caption='수소와 산소가 만나 전기를 만듭니다')
        if i == 1:
            rounded(im, [930, 690, 1810, 790], 18, fill=(36, 48, 74), outline=YELLOW, width=3)
            d.text((960, 714), '자막 표시', font=font(32), fill=MUTED)
            d.text((1260, 714), '슬라이드쇼 중에만  →  항상 표시', font=font(32, True), fill=FG)
    else:
        left_panel(im, s)
        win = app_window(s['shot'])
        x = 1400 - win.width // 2; y = 70 + (790 - win.height) // 2
        shadowed(im, win, (max(900, x), max(40, y)), radius=14)
    subtitle(im, line)
    progress(im, s['step'])
    return im

def run(cmd): subprocess.run(cmd, check=True, capture_output=True)

def trimmed(key):
    """TTS 음성 앞뒤의 무음을 잘라 wav로 저장하고 (경로, 길이)를 돌려준다."""
    TR = B / 'voice_trim'; TR.mkdir(exist_ok=True)
    out = TR / f'{key}.wav'
    sil = 'silenceremove=start_periods=1:start_threshold=-48dB:start_silence=0.05'
    run(['ffmpeg', '-y', '-i', str(B / 'voice' / f'{key}.mp3'),
         '-af', f'{sil},areverse,{sil},areverse', '-ar', '48000', '-ac', '2', str(out)])
    r = subprocess.run(['ffprobe', '-v', 'error', '-show_entries', 'format=duration', '-of', 'csv=p=0', str(out)],
                       capture_output=True, text=True, check=True)
    return out, float(r.stdout.strip())

def main():
    clips = []
    first = True
    for s in SCENES:
        n = len(s['lines'])
        for i, line in enumerate(s['lines']):
            key = f"{s['id']}_{i}"
            png = FR / f'{key}.png'; frame(s, i, line).save(png)
            wav, dur = trimmed(key)
            pre = 0.6 if first else (0.25 if i == 0 else 0.1)   # 문장 앞 여백
            post = 0.6 if i == n - 1 else 0.35                   # 문장 뒤 여백(장면 끝은 조금 길게)
            if s['id'] == 'quit' and i == n - 1: post = 2.0
            total = pre + dur + post
            vf = 'format=yuv420p'
            if i == 0: vf = 'fade=t=in:st=0:d=0.35,' + vf
            if i == n - 1: vf = f'fade=t=out:st={total - 0.35:.2f}:d=0.35,' + vf
            out = CL / f'{key}.mp4'
            run(['ffmpeg', '-y', '-loop', '1', '-framerate', '30', '-i', str(png), '-i', str(wav),
                 '-filter_complex', f'[1:a]adelay={int(pre * 1000)}:all=1,apad,atrim=0:{total:.3f}[a]',
                 '-map', '0:v', '-map', '[a]', '-t', f'{total:.3f}', '-vf', vf,
                 '-c:v', 'libx264', '-preset', 'medium', '-crf', '20', '-tune', 'stillimage', '-r', '30',
                 '-c:a', 'aac', '-b:a', '160k', '-ar', '48000', '-ac', '2', str(out)])
            clips.append(out); first = False
            print(key, f'{total:.1f}s')
    lst = B / 'clips.txt'
    lst.write_text(''.join(f"file '{c.as_posix()}'\n" for c in clips), encoding='utf-8')
    final = HERE / 'PPT자막_사용안내.mp4'
    run(['ffmpeg', '-y', '-f', 'concat', '-safe', '0', '-i', str(lst), '-c', 'copy', '-movflags', '+faststart', str(final)])
    print('완성:', final)

if __name__ == '__main__':
    main()

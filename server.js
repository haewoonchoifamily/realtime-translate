// PPT 실시간 자막 - 로컬 서버
// - 음성인식 페이지(index.html)를 제공하고
// - 인식된 자막을 받아 오버레이(overlay.ps1)에 전달합니다.
const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');
const { spawn } = require('child_process');
// IPv6 연결 시도로 첫 번역이 수 초씩 지연되는 것을 방지
require('dns').setDefaultResultOrder('ipv4first');

const PORT = 8765;
const ROOT = __dirname;

const state = {
  text: '',
  seq: 0,
  pptActive: false,
  overlaySeen: 0,
  settings: { fontSize: 40, mode: 'ppt', position: 'bottom', opacity: 0.6 },
};

let overlayProc = null;

// 사용자 설정(마이크·인식 방식·언어 등)을 파일에 보관: 브라우저 저장소가 지워져도 복원되도록
const PREFS_FILE = path.join(process.env['LOCALAPPDATA'] || os.homedir(), 'PptSubtitle', 'settings.json');
function loadPrefs() {
  try { return JSON.parse(fs.readFileSync(PREFS_FILE, 'utf8')); } catch { return {}; }
}
function savePrefs(patch) {
  const prefs = { ...loadPrefs(), ...patch };
  try {
    fs.mkdirSync(path.dirname(PREFS_FILE), { recursive: true });
    const tmp = PREFS_FILE + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(prefs, null, 1), 'utf8');
    fs.renameSync(tmp, PREFS_FILE);           // 쓰는 도중 꺼져도 파일이 깨지지 않게
  } catch (e) { console.log('[prefs] 저장 실패:', e.message); }
  return prefs;
}

function readBody(req) {
  return new Promise((resolve) => {
    let data = '';
    req.setEncoding('utf8');
    req.on('data', (c) => (data += c));
    req.on('end', () => {
      try { resolve(JSON.parse(data || '{}')); } catch { resolve({}); }
    });
  });
}

function json(res, obj) {
  res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(JSON.stringify(obj));
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, `http://127.0.0.1:${PORT}`);

  if (req.method === 'GET' && (url.pathname === '/' || url.pathname === '/index.html')) {
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    return fs.createReadStream(path.join(ROOT, 'index.html')).pipe(res);
  }

  // 오버레이가 주기적으로 호출: 현재 자막/설정을 가져가고 PPT 상태를 알려줌
  if (req.method === 'GET' && url.pathname === '/overlay') {
    state.pptActive = url.searchParams.get('ppt') === '1';
    state.overlaySeen = Date.now();
    return json(res, { text: state.text, seq: state.seq, ...state.settings });
  }

  // 인식 페이지가 상태 확인
  if (req.method === 'GET' && url.pathname === '/status') {
    const pageCfg = state.pageCfg; state.pageCfg = null;
    return json(res, {
      pptActive: state.pptActive,
      overlayAlive: Date.now() - state.overlaySeen < 2000,
      pageCfg,
    });
  }

  // 외부(트레이/테스트)에서 설정 창의 설정을 바꿀 때 사용. 예: {"target":"uz"}
  if (req.method === 'POST' && url.pathname === '/pagecfg') {
    state.pageCfg = await readBody(req);
    return json(res, { ok: true });
  }

  // 자막 번역 (Google 번역 무료 엔드포인트 프록시)
  if (req.method === 'GET' && url.pathname === '/translate') {
    const q = url.searchParams.get('q') || '';
    const sl = url.searchParams.get('sl') || 'auto';
    const tl = url.searchParams.get('tl') || 'en';
    if (!q.trim()) return json(res, { text: '' });
    try {
      const api = 'https://translate.googleapis.com/translate_a/single?client=gtx&dt=t'
        + `&sl=${encodeURIComponent(sl)}&tl=${encodeURIComponent(tl)}&q=${encodeURIComponent(q)}`;
      const r = await fetch(api);
      if (!r.ok) throw new Error('HTTP ' + r.status);
      const j = await r.json();
      return json(res, { text: (j[0] || []).map((x) => x[0]).join('') });
    } catch (e) {
      return json(res, { error: String(e.message || e) });
    }
  }

  if (req.method === 'POST' && url.pathname === '/caption') {
    const body = await readBody(req);
    state.text = String(body.text || '').slice(0, 500);
    state.seq++;
    (state.capLog ||= []).push([Date.now(), state.text]);
    if (state.capLog.length > 300) state.capLog.shift();
    return json(res, { ok: true });
  }

  if (req.method === 'POST' && url.pathname === '/settings') {
    const body = await readBody(req);
    Object.assign(state.settings, body);
    return json(res, { ok: true });
  }

  if (req.method === 'POST' && url.pathname === '/diag') {
    const body = await readBody(req);
    console.log('[diag]', JSON.stringify(body));
    state.diag = body;
    return json(res, { ok: true });
  }
  if (req.method === 'GET' && url.pathname === '/diag') return json(res, state.diag || {});
  if (req.method === 'GET' && url.pathname === '/caplog') {
    const since = +url.searchParams.get('since') || 0;
    return json(res, (state.capLog || []).filter((c) => c[0] >= since));
  }

  // 설정 창의 사용자 설정 읽기/저장
  if (req.method === 'GET' && url.pathname === '/prefs') return json(res, loadPrefs());
  if (req.method === 'POST' && url.pathname === '/prefs') return json(res, savePrefs(await readBody(req)));

  // 설정 창의 'Windows 소리 설정' 버튼: 소리 > 입력 장치 설정 열기
  if (req.method === 'POST' && url.pathname === '/opensound') {
    spawn('explorer.exe', ['ms-settings:sound'], { detached: true, stdio: 'ignore' }).unref();
    return json(res, { ok: true });
  }

  if (req.method === 'POST' && url.pathname === '/quit') {
    json(res, { ok: true });
    shutdown();
    return;
  }

  res.writeHead(404);
  res.end();
});

// 자막 오버레이: PptSubtitle.exe --overlay (C# 프로그램, PowerShell 사용 안 함)
function startOverlay() {
  const exe = path.join(ROOT, 'PptSubtitle.exe');
  if (!fs.existsSync(exe)) {
    console.log('[overlay] PptSubtitle.exe가 없습니다. installer\\build.ps1로 빌드하세요.');
    return;
  }
  overlayProc = spawn(exe, ['--overlay', String(PORT)], { stdio: 'ignore', windowsHide: true });
  overlayProc.on('error', (e) => { console.log('[overlay] 실행 실패:', e.message); overlayProc = null; });
  overlayProc.on('exit', (code) => {
    console.log(`[overlay] 종료됨 (code ${code})`);
    overlayProc = null;
  });
}

function findBrowser() {
  const pf = process.env['ProgramFiles'] || 'C:\\Program Files';
  const pf86 = process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)';
  const local = process.env['LOCALAPPDATA'] || '';
  const candidates = [
    // Web Speech API는 Chrome이 가장 안정적이라 Chrome 우선
    path.join(pf, 'Google\\Chrome\\Application\\chrome.exe'),
    path.join(pf86, 'Google\\Chrome\\Application\\chrome.exe'),
    path.join(local, 'Google\\Chrome\\Application\\chrome.exe'),
    path.join(pf86, 'Microsoft\\Edge\\Application\\msedge.exe'),
    path.join(pf, 'Microsoft\\Edge\\Application\\msedge.exe'),
  ];
  return candidates.find((p) => p && fs.existsSync(p));
}

function startBrowser() {
  const exe = findBrowser();
  const url = `http://127.0.0.1:${PORT}/`;
  if (!exe) {
    console.log(`Chrome/Edge를 찾지 못했습니다. 브라우저에서 직접 열어주세요: ${url}`);
    return;
  }
  const profile = path.join(process.env['LOCALAPPDATA'] || os.tmpdir(), 'PptSubtitle', 'browser-profile');
  spawn(exe, [
    `--app=${url}`,
    `--user-data-dir=${profile}`,
    '--window-size=520,720',
    '--use-fake-ui-for-media-stream', // 이 전용 프로필에서만 마이크 권한 자동 허용
    '--disable-background-timer-throttling',
    '--disable-renderer-backgrounding',
    '--disable-backgrounding-occluded-windows',
    '--no-first-run',
    '--no-default-browser-check',
  ], { detached: true, stdio: 'ignore' }).unref();
  console.log(`[browser] ${path.basename(exe)} 실행: ${url}`);
}

function shutdown() {
  console.log('종료합니다.');
  if (overlayProc) overlayProc.kill();
  setTimeout(() => process.exit(0), 300);
}

server.on('error', (e) => {
  if (e.code === 'EADDRINUSE') {
    console.log('이미 실행 중입니다. 기존 창을 다시 엽니다.');
    startBrowser();
    setTimeout(() => process.exit(0), 500);
  } else {
    throw e;
  }
});

server.listen(PORT, '127.0.0.1', () => {
  console.log(`PPT 실시간 자막 서버 시작: http://127.0.0.1:${PORT}/`);
  console.log('이 창을 닫으면 자막이 종료됩니다.');
  startOverlay();
  startBrowser();
  // 번역 서버 연결을 미리 열어 두어(DNS/TLS) 첫 자막부터 빠르게
  fetch('https://translate.googleapis.com/translate_a/single?client=gtx&dt=t&sl=ko&tl=en&q=%EC%95%88%EB%85%95').catch(() => {});
  setInterval(() => {
    fetch('https://translate.googleapis.com/translate_a/single?client=gtx&dt=t&sl=ko&tl=en&q=%EC%95%88%EB%85%95').catch(() => {});
  }, 50000);
});

process.on('SIGINT', shutdown);

namespace YOLOByteTrack.App.Web;

/// <summary>
/// Trang dashboard (HTML/CSS/JS thuần, không phụ thuộc CDN) được nhúng thẳng vào app
/// để chạy được cả khi máy không có Internet.
/// </summary>
public static class DashboardPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="vi">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>YOLOByteTrack · Giám sát dây chuyền</title>
<style>
  :root{
    --bg:#0b0f14; --panel:#111821; --panel-2:#0e141c; --line:#1e2a37;
    --text:#e6eef7; --muted:#8798ab; --accent:#22d3ee; --accent-2:#34d399;
    --warn:#fbbf24; --danger:#f87171; --radius:16px;
  }
  *{box-sizing:border-box}
  html,body{height:100%}
  body{
    margin:0; font-family:"Segoe UI",system-ui,-apple-system,"Helvetica Neue",Arial,sans-serif;
    color:var(--text); background:
      radial-gradient(1200px 600px at 12% -10%,rgba(34,211,238,.10),transparent 60%),
      radial-gradient(900px 500px at 95% 0%,rgba(52,211,153,.08),transparent 55%),
      var(--bg);
    min-height:100%;
  }
  a{color:var(--accent);text-decoration:none}
  a:hover{text-decoration:underline}

  .topbar{
    display:flex; align-items:center; justify-content:space-between; gap:20px;
    padding:18px 28px; border-bottom:1px solid var(--line);
    background:rgba(10,15,21,.72); backdrop-filter:blur(10px); position:sticky; top:0; z-index:10;
  }
  .brand{display:flex; align-items:center; gap:14px; min-width:0}
  .logo{
    width:44px;height:44px;border-radius:12px;display:grid;place-items:center;
    font-weight:800;font-size:20px;color:#04121a;
    background:linear-gradient(145deg,var(--accent),var(--accent-2));
    box-shadow:0 8px 24px rgba(34,211,238,.25);
  }
  .brand h1{margin:0;font-size:18px;letter-spacing:.2px}
  .brand p{margin:2px 0 0;font-size:12.5px;color:var(--muted);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:52vw}
  .top-right{display:flex;align-items:center;gap:12px;flex-wrap:wrap;justify-content:flex-end}
  .pill{
    display:flex;align-items:center;gap:8px;padding:8px 14px;border-radius:999px;
    background:rgba(52,211,153,.10);border:1px solid rgba(52,211,153,.35);
    font-size:13px;font-weight:600;color:#a7f3d0;transition:.25s;
  }
  .pill .dot{width:8px;height:8px;border-radius:50%;background:var(--accent-2);box-shadow:0 0 0 4px rgba(52,211,153,.15);}
  .pill.off{background:rgba(248,113,113,.10);border-color:rgba(248,113,113,.4);color:#fecaca}
  .pill.off .dot{background:var(--danger);box-shadow:0 0 0 4px rgba(248,113,113,.15)}
  button{
    font:inherit;font-size:13px;font-weight:600;color:#06121a;cursor:pointer;
    padding:9px 16px;border-radius:10px;border:0;
    background:linear-gradient(145deg,var(--accent),#7dd3fc);
    transition:transform .15s,filter .15s;
  }
  button:hover{filter:brightness(1.08)}
  button:active{transform:translateY(1px)}
  button:disabled{opacity:.55;cursor:progress}

  main{
    display:grid;grid-template-columns:minmax(0,1fr) 380px;gap:18px;
    padding:20px 28px 8px;max-width:1700px;margin:0 auto;
  }
  .card{
    background:linear-gradient(180deg,rgba(18,25,34,.96),rgba(13,19,26,.96));
    border:1px solid var(--line);border-radius:var(--radius);
    box-shadow:0 18px 40px rgba(0,0,0,.28);
  }
  .video-card{padding:14px;display:flex;flex-direction:column;gap:12px;min-width:0}
  .main-col{display:flex;flex-direction:column;gap:18px;min-width:0}
  .video-wrap{
    position:relative;border-radius:12px;overflow:hidden;background:#05080b;
    border:1px solid #1b2632;aspect-ratio:16/9;
  }
  .video-wrap img{width:100%;height:100%;object-fit:contain;display:block;background:#05080b}
  .video-wrap img.offline{opacity:.35}
  .video-badge{
    position:absolute;left:12px;bottom:12px;display:flex;align-items:center;gap:7px;
    padding:6px 11px;border-radius:8px;font-size:11.5px;font-weight:700;letter-spacing:.6px;
    color:#a7f3d0;background:rgba(8,20,16,.74);border:1px solid rgba(52,211,153,.45);
    backdrop-filter:blur(6px);transition:color .25s,background .25s,border-color .25s;
  }
  .video-badge::before{
    content:"";width:7px;height:7px;border-radius:50%;background:#34d399;
    box-shadow:0 0 0 3px rgba(52,211,153,.18);animation:blink 1.6s infinite;
  }
  .video-badge.offline{
    color:#cbd5e1;background:rgba(22,27,34,.78);border-color:rgba(148,163,184,.45);
  }
  .video-badge.offline::before{
    background:#94a3b8;box-shadow:none;animation:none;
  }
  @keyframes blink{0%,100%{opacity:1}50%{opacity:.25}}
  .video-tag{
    position:absolute;right:12px;bottom:12px;padding:6px 10px;border-radius:8px;
    font-size:11.5px;color:#c7f9ff;background:rgba(4,18,26,.65);
    border:1px solid rgba(34,211,238,.35);backdrop-filter:blur(6px);
  }
  .video-meta{
    display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:10px;
  }
  .video-meta > div{
    background:var(--panel-2);border:1px solid var(--line);border-radius:10px;
    padding:9px 12px;display:flex;flex-direction:column;gap:3px;min-width:0;
  }
  .video-meta .k{font-size:11px;text-transform:uppercase;letter-spacing:.8px;color:var(--muted)}
  .video-meta span:last-child{font-size:13.5px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}

  .side{display:flex;flex-direction:column;gap:14px;min-width:0}
  .total-card{padding:18px 20px 16px;position:relative;overflow:hidden}
  .total-card::after{
    content:"";position:absolute;inset:auto -40px -70px auto;width:170px;height:170px;border-radius:50%;
    background:radial-gradient(circle,rgba(34,211,238,.16),transparent 70%);
  }
  .label{margin:0;font-size:11.5px;letter-spacing:.9px;text-transform:uppercase;color:var(--muted)}
  .total{font-size:56px;line-height:1.05;font-weight:800;margin:6px 0 2px;font-variant-numeric:tabular-nums;
    background:linear-gradient(180deg,#fff,#9fe9ff);-webkit-background-clip:text;background-clip:text;color:transparent;}
  .sub{font-size:12.5px;color:var(--muted)}
  .metrics{display:grid;grid-template-columns:1fr 1fr;gap:14px}
  .metric{padding:14px 16px}
  .metric-value{font-size:26px;font-weight:700;margin-top:4px;font-variant-numeric:tabular-nums;color:#d9f7ff}
  .source-card{padding-bottom:12px}
  .source-form{display:flex;gap:8px;padding:12px 16px 6px}
  .source-form input{
    flex:1;min-width:0;font-family:Consolas,ui-monospace,monospace;font-size:12.5px;color:var(--text);
    background:var(--panel-2);border:1px solid var(--line);border-radius:10px;padding:9px 11px;outline:none;
  }
  .source-form input:focus{border-color:rgba(34,211,238,.65);box-shadow:0 0 0 3px rgba(34,211,238,.12)}
  .source-form button{white-space:nowrap;padding:9px 13px}
  .source-msg{margin:0;padding:2px 16px 0;min-height:17px;line-height:1.35}
  .source-msg.ok{color:#a7f3d0}
  .source-msg.err{color:#fecaca}

  .model-select{
    width:100%;font:inherit;font-size:13px;color:var(--text);background:var(--panel-2);
    border:1px solid var(--line);border-radius:10px;padding:9px 11px;outline:none;cursor:pointer;
  }
  .model-select:focus{border-color:rgba(34,211,238,.65);box-shadow:0 0 0 3px rgba(34,211,238,.12)}
  .model-select:disabled{opacity:.55;cursor:progress}
  .model-desc{
    font-size:12.5px;line-height:1.5;color:#c7d6e6;background:var(--panel-2);
    border:1px solid var(--line);border-radius:10px;padding:10px 12px;margin-top:6px;
  }
  .model-meta{display:flex;gap:8px;flex-wrap:wrap;margin-top:8px}
  .tag{
    font-size:11px;padding:3px 8px;border-radius:999px;border:1px solid var(--line);
    color:var(--muted);background:#0c1219;
  }
  .model-path{
    display:block;margin-top:7px;font-family:Consolas,ui-monospace,monospace;
    font-size:11px;color:var(--muted);word-break:break-all;
  }

  .config-card .card-head{padding-bottom:2px}
  button.ghost{
    background:var(--panel-2);border:1px solid var(--line);color:var(--text);
    padding:6px 11px;font-size:12px;border-radius:9px;
  }
  button.ghost:hover{border-color:rgba(34,211,238,.55);filter:none;color:#c7f9ff}
  .cfg{padding:8px 16px 14px;display:flex;flex-direction:column;gap:2px}
  .cfg-row{display:flex;flex-direction:column;gap:5px;padding:7px 0}
  .cfg-top{display:flex;justify-content:space-between;align-items:center;gap:10px;font-size:12.5px}
  .cfg-val{font-variant-numeric:tabular-nums;color:#c7f9ff;font-weight:600}
  .cfg input[type=range]{
    width:100%;margin:0;accent-color:var(--accent);cursor:pointer;height:18px;
  }
  .cfg-row.muted{opacity:.45}
  .cfg-toggles{
    display:grid;grid-template-columns:1fr 1fr;gap:2px 22px;
    border-top:1px solid #17212c;margin-top:6px;padding-top:8px;
  }
  .switch{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:7px 0;cursor:pointer;font-size:12.5px}
  .switch input{
    appearance:none;-webkit-appearance:none;flex:none;margin:0;width:38px;height:22px;border-radius:999px;
    background:#1a2431;border:1px solid var(--line);position:relative;cursor:pointer;transition:.2s;
  }
  .switch input::after{
    content:"";position:absolute;top:2px;left:2px;width:16px;height:16px;border-radius:50%;
    background:#8798ab;transition:.2s;
  }
  .switch input:checked{background:rgba(34,211,238,.26);border-color:rgba(34,211,238,.6)}
  .switch input:checked::after{left:18px;background:var(--accent)}
  .switch input:disabled{opacity:.5;cursor:progress}
  .cfg-msg{padding:0;margin-top:4px}
  .card-head{display:flex;align-items:center;justify-content:space-between;padding:14px 16px 0}
  .card-head h2{margin:0;font-size:13.5px;letter-spacing:.3px}
  .hint,.link{font-size:12px;color:var(--muted)}
  .link{color:var(--accent)}
  .class-list{display:flex;flex-direction:column;gap:10px;padding:12px 16px 16px;max-height:220px;overflow:auto}
  .class-row{display:flex;flex-direction:column;gap:5px}
  .class-top{display:flex;justify-content:space-between;font-size:12.5px}
  .class-name{font-weight:600}
  .class-count{color:var(--muted);font-variant-numeric:tabular-nums}
  .bar{height:6px;border-radius:999px;background:#182230;overflow:hidden}
  .bar > i{display:block;height:100%;border-radius:999px;background:linear-gradient(90deg,var(--accent),var(--accent-2));transition:width .4s}
  .empty{margin:4px 0;font-size:12.5px;color:var(--muted)}
  .events{padding:10px 8px 12px;max-height:300px;overflow:auto}
  table{width:100%;border-collapse:collapse;font-size:12.5px}
  th{text-align:left;color:var(--muted);font-weight:600;font-size:11px;text-transform:uppercase;letter-spacing:.6px;padding:6px 8px}
  td{padding:7px 8px;border-top:1px solid #17212c;font-variant-numeric:tabular-nums}
  td.mono{font-family:Consolas,ui-monospace,monospace;color:#c7d6e6}
  tr.new td{animation:flash 1.2s ease-out}
  @keyframes flash{from{background:rgba(34,211,238,.16)}to{background:transparent}}

  footer{
    max-width:1700px;margin:0 auto;padding:10px 28px 24px;color:var(--muted);font-size:12px;
    display:flex;justify-content:space-between;gap:16px;flex-wrap:wrap;
  }
  code{font-family:Consolas,ui-monospace,monospace;background:#0c1219;border:1px solid var(--line);
    padding:2px 6px;border-radius:6px;color:#a5f3fc}

  @media (max-width:1180px){
    main{grid-template-columns:1fr}
    .side{display:grid;grid-template-columns:1fr 1fr}
    .grow{grid-column:1/-1}
  }
  @media (max-width:720px){
    .topbar{padding:14px 16px}
    main{padding:14px 16px}
    footer{padding:8px 16px 20px}
    .side{grid-template-columns:1fr}
    .video-meta{grid-template-columns:1fr 1fr}
    .total{font-size:46px}
  }
</style>
</head>
<body>

<header class="topbar">
  <div class="brand">
    <div class="logo">Y</div>
    <div>
      <h1>Giám sát dây chuyền</h1>
      <p id="source">Đang kết nối tới camera…</p>
    </div>
  </div>
  <div class="top-right">
    <div class="pill" id="status"><span class="dot"></span><span id="status-text">Chờ dữ liệu</span></div>
    <button id="reset" type="button">Reset bộ đếm</button>
  </div>
</header>

<main>
  <div class="main-col">
  <section class="card video-card">
    <div class="video-wrap">
      <img id="stream" src="/stream.mjpg" alt="Luồng camera AI">
      <div class="video-badge" id="live-badge">LIVE · MJPEG</div>
      <div class="video-tag">YOLO + ByteTrack</div>
    </div>
    <div class="video-meta">
      <div><span class="k">Nguồn</span><span id="meta-source">–</span></div>
      <div><span class="k">FPS xử lý</span><span id="meta-fps">–</span></div>
      <div><span class="k">Khung hình</span><span id="meta-frames">–</span></div>
      <div><span class="k">Uptime</span><span id="meta-uptime">–</span></div>
    </div>
  </section>

  <section class="card config-card">
    <div class="card-head">
      <h2>Cấu hình demo</h2>
      <button class="ghost" id="cfg-reset" type="button" title="Đưa các thông số về giá trị trong appsettings.json">Mặc định</button>
    </div>
    <div class="cfg" id="cfg-panel">
      <div class="cfg-row">
        <div class="cfg-top"><label for="cfg-conf">Ngưỡng tin cậy YOLO (conf tối thiểu)</label><span class="cfg-val" id="cfg-conf-val">0.45</span></div>
        <input type="range" id="cfg-conf" min="0.05" max="0.95" step="0.01" value="0.45" disabled>
      </div>
      <div class="cfg-row">
        <div class="cfg-top"><label for="cfg-iou">Ngưỡng gộp box (IoU / NMS)</label><span class="cfg-val" id="cfg-iou-val">0.45</span></div>
        <input type="range" id="cfg-iou" min="0.05" max="0.95" step="0.01" value="0.45" disabled>
      </div>
      <div class="cfg-row" id="cfg-trail-row">
        <div class="cfg-top"><label for="cfg-trail-length">Độ dài tail (số điểm vệt)</label><span class="cfg-val" id="cfg-trail-length-val">60 điểm</span></div>
        <input type="range" id="cfg-trail-length" min="2" max="200" step="1" value="60" disabled>
      </div>
      <div class="cfg-toggles">
        <label class="switch"><span>Hiện box detect</span><input type="checkbox" id="cfg-boxes" disabled></label>
        <label class="switch"><span>Bật tail (vệt di chuyển)</span><input type="checkbox" id="cfg-trails" disabled></label>
        <label class="switch"><span>Hiện detect bị lọc trong box lớn</span><input type="checkbox" id="cfg-filtered" disabled></label>
        <label class="switch"><span>Hiện vạch đếm</span><input type="checkbox" id="cfg-line" disabled></label>
        <label class="switch"><span>Hiện bảng thông số trên hình</span><input type="checkbox" id="cfg-hud" disabled></label>
      </div>
      <p class="hint source-msg cfg-msg" id="cfg-msg">Thay đổi có hiệu lực ngay trên luồng, không cần khởi động lại app.</p>
    </div>
  </section>
  </div>

  <aside class="side">
    <section class="card total-card">
      <p class="label">Tổng sản phẩm đã đếm</p>
      <div class="total" id="total">0</div>
      <div class="sub"><span id="active">0</span> track đang theo dõi · <span id="by-class-total">0</span> lớp</div>
    </section>

    <div class="metrics">
      <div class="card metric"><p class="label">FPS</p><div class="metric-value" id="fps">0</div></div>
      <div class="card metric"><p class="label">Lượt detect</p><div class="metric-value" id="detections">0</div></div>
    </div>

    <section class="card model-card">
      <div class="card-head"><h2>Model nhận diện</h2><span class="hint" id="model-active">–</span></div>
      <div class="cfg">
        <div class="cfg-row">
          <div class="cfg-top"><label for="model-select">Chọn model ONNX</label></div>
          <select id="model-select" class="model-select" disabled></select>
        </div>
        <div class="model-desc" id="model-desc">Đang tải danh sách model…</div>
        <p class="hint source-msg cfg-msg" id="model-msg">Đổi model có hiệu lực ngay, không cần khởi động lại app.</p>
      </div>
    </section>

    <section class="card source-card">
      <div class="card-head"><h2>Đổi link RTSP</h2><span class="hint" id="source-type">–</span></div>
      <form class="source-form" id="source-form" autocomplete="off">
        <input id="rtsp-url" type="text" inputmode="url" spellcheck="false"
               placeholder="rtsp://admin:123456@192.168.1.100:554/stream" aria-label="Link RTSP mới">
        <button id="apply-source" type="submit">Đổi link</button>
      </form>
      <p class="hint source-msg" id="source-msg">Dán link RTSP mới rồi bấm Đổi link, không cần khởi động lại app.</p>
    </section>

    <section class="card">
      <div class="card-head"><h2>Đếm theo lớp</h2><span class="hint">class</span></div>
      <div class="class-list" id="class-list">
        <p class="empty">Chưa có sản phẩm nào đi qua vạch đếm.</p>
      </div>
    </section>

    <section class="card grow">
      <div class="card-head"><h2>Sự kiện gần đây</h2><a class="link" href="/snapshot.jpg" target="_blank" rel="noopener">Ảnh mới nhất</a></div>
      <div class="events">
        <table>
          <thead><tr><th>Thời gian</th><th>Track</th><th>Lớp</th><th style="text-align:right">Tổng</th></tr></thead>
          <tbody id="events-body"><tr><td colspan="4" class="empty">Chưa có sự kiện.</td></tr></tbody>
        </table>
      </div>
    </section>
  </aside>
</main>

<footer>
  <span>API: <code>/api/stats</code> · <code>/stream.mjpg</code> · <a href="/view" target="_blank" rel="noopener">xem stream thô</a> · <code>POST /api/reset</code> · <code>POST /api/source</code> · <code>/api/models</code> · <code>/api/config</code></span>
  <span id="updated">–</span>
</footer>

<script>
(function () {
  const $ = (id) => document.getElementById(id);
  const nf = new Intl.NumberFormat('vi-VN');

  const statusEl = $('status');
  const statusText = $('status-text');
  const img = $('stream');
  const rtspInput = $('rtsp-url');
  const sourceMsg = $('source-msg');
  const liveBadge = $('live-badge');
  const cfgMsg = $('cfg-msg');
  let lastTotal = -1;
  let lastEventKey = '';
  let lastOk = false;
  let lastRtspUrl = null;
  let sourceBusy = false;

  function setSourceMsg(text, kind) {
    sourceMsg.textContent = text;
    sourceMsg.className = 'hint source-msg' + (kind ? ' ' + kind : '');
  }

  function syncSourceInput(s) {
    $('source-type').textContent = s.sourceType && s.sourceType !== '-' ? String(s.sourceType).toUpperCase() : '–';
    const url = typeof s.rtspUrl === 'string' ? s.rtspUrl : '';
    if (url === lastRtspUrl) {
      return;
    }
    lastRtspUrl = url;
    if (!sourceBusy && document.activeElement !== rtspInput) {
      rtspInput.value = url;
    }
  }

  function fmt(n) {
    return nf.format(Number(n) || 0);
  }

  function hms(totalSeconds) {
    const s = Math.max(0, Math.floor(totalSeconds || 0));
    const h = Math.floor(s / 3600);
    const m = Math.floor((s % 3600) / 60);
    const sec = s % 60;
    return (h > 0 ? h + ':' : '') + String(m).padStart(2, '0') + ':' + String(sec).padStart(2, '0');
  }

  function setOnline(ok) {
    lastOk = ok;
    statusEl.classList.toggle('off', !ok);
    statusText.textContent = ok ? 'Đang hoạt động' : 'Mất kết nối';
    img.classList.toggle('offline', !ok);
  }

  function reloadStream() {
    img.src = '/stream.mjpg?t=' + Date.now();
  }

  img.addEventListener('error', function () {
    setTimeout(reloadStream, 2000);
  });

  function renderClasses(byClass) {
    const list = $('class-list');
    const entries = Object.entries(byClass || {}).sort((a, b) => b[1] - a[1]);
    const total = entries.reduce((sum, e) => sum + e[1], 0);
    $('by-class-total').textContent = fmt(entries.length);

    if (!entries.length) {
      list.innerHTML = '<p class="empty">Chưa có sản phẩm nào đi qua vạch đếm.</p>';
      return;
    }

    const max = Math.max.apply(null, entries.map((e) => e[1]));
    list.replaceChildren(...entries.map(function (entry) {
      const row = document.createElement('div');
      row.className = 'class-row';

      const top = document.createElement('div');
      top.className = 'class-top';
      const name = document.createElement('span');
      name.className = 'class-name';
      name.textContent = entry[0];
      const count = document.createElement('span');
      count.className = 'class-count';
      count.textContent = fmt(entry[1]) + ' · ' + Math.round(entry[1] * 100 / Math.max(1, total)) + '%';
      top.append(name, count);

      const bar = document.createElement('div');
      bar.className = 'bar';
      const fill = document.createElement('i');
      fill.style.width = Math.max(4, Math.round(entry[1] * 100 / max)) + '%';
      bar.append(fill);

      row.append(top, bar);
      return row;
    }));
  }

  function renderEvents(recent) {
    const body = $('events-body');
    const events = recent || [];
    if (!events.length) {
      body.innerHTML = '<tr><td colspan="4" class="empty">Chưa có sự kiện.</td></tr>';
      lastEventKey = '';
      return;
    }

    const key = events[0].time + '|' + events[0].trackId + '|' + events[0].total;
    body.replaceChildren(...events.map(function (ev, index) {
      const tr = document.createElement('tr');
      if (index === 0 && key !== lastEventKey && lastEventKey !== '') {
        tr.className = 'new';
      }

      const time = document.createElement('td');
      time.className = 'mono';
      time.textContent = ev.time;
      const track = document.createElement('td');
      track.className = 'mono';
      track.textContent = '#' + ev.trackId;
      const cls = document.createElement('td');
      cls.textContent = ev.className;
      const total = document.createElement('td');
      total.style.textAlign = 'right';
      total.textContent = fmt(ev.total);

      tr.append(time, track, cls, total);
      return tr;
    }));
    lastEventKey = key;
  }

  function render(s) {
    const online = !!s.connected;
    setOnline(online);
    statusText.textContent = online ? 'Đang hoạt động' : (s.frames > 0 ? 'Tín hiệu gián đoạn' : 'Chờ khung hình');

    // Badge LIVE/OFFLINE ở góc dưới bên trái: dựa trên khung hình mới + kết quả ping camera.
    const camOnline = s.cameraOnline !== undefined ? !!s.cameraOnline : online;
    liveBadge.classList.toggle('offline', !camOnline);
    liveBadge.textContent = camOnline ? 'LIVE · MJPEG' : 'OFFLINE';
    if (s.pingTarget) {
      liveBadge.title = 'Ping ' + s.pingTarget + ': ' +
        (s.pingOk === true ? (s.pingMs != null ? s.pingMs + ' ms' : 'OK')
          : s.pingOk === false ? 'không phản hồi' : 'đang kiểm tra…');
    } else {
      liveBadge.title = '';
    }

    if (!cfgLoaded && s.config) {
      applyConfigToUi(s.config);
      cfgLoaded = true;
      enableConfigUi();
    }

    $('source').textContent = s.source || 'Camera';
    $('meta-source').textContent = s.source || '–';
    syncSourceInput(s);

    // Đồng bộ model đang chạy nếu nó được đổi từ client khác.
    if (!modelBusy && s.modelId && s.modelId !== '-') {
      if (modelSelect.value !== s.modelId && findModel(s.modelId)) {
        modelSelect.value = s.modelId;
        renderModelInfo();
      }
      modelActive.textContent = s.modelName || s.modelId;
    }
    $('meta-fps').textContent = (s.fps || 0).toFixed(1);
    $('meta-frames').textContent = fmt(s.frames);
    $('meta-uptime').textContent = hms(s.uptimeSeconds);

    $('total').textContent = fmt(s.total);
    $('fps').textContent = (s.fps || 0).toFixed(1);
    $('detections').textContent = fmt(s.detections);
    $('active').textContent = fmt(s.activeTracks);

    renderClasses(s.byClass);
    renderEvents(s.recent);

    if (s.total !== lastTotal) {
      lastTotal = s.total;
      const totalEl = $('total');
      totalEl.animate(
        [{ transform: 'scale(1)' }, { transform: 'scale(1.06)' }, { transform: 'scale(1)' }],
        { duration: 260, easing: 'ease-out' }
      );
    }

    $('updated').textContent = 'Cập nhật: ' + new Date().toLocaleTimeString('vi-VN') +
      (s.lastFrameAge ? ' · frame cách đây ' + s.lastFrameAge : '');
  }

  async function refresh() {
    try {
      const res = await fetch('/api/stats', { cache: 'no-store' });
      if (!res.ok) {
        throw new Error('HTTP ' + res.status);
      }
      render(await res.json());
    } catch (err) {
      setOnline(false);
      statusText.textContent = 'Mất kết nối';
    }
  }

  $('source-form').addEventListener('submit', async function (ev) {
    ev.preventDefault();
    if (sourceBusy) {
      return;
    }

    const url = rtspInput.value.trim();
    if (!url) {
      setSourceMsg('Nhập link RTSP trước khi đổi.', 'err');
      rtspInput.focus();
      return;
    }
    if (!/^rtsps?:\/\//i.test(url)) {
      setSourceMsg('Link RTSP phải bắt đầu bằng rtsp:// hoặc rtsps://', 'err');
      rtspInput.focus();
      return;
    }

    const btn = $('apply-source');
    sourceBusy = true;
    btn.disabled = true;
    setSourceMsg('Đang kết nối tới link RTSP mới…', '');
    try {
      const res = await fetch('/api/source', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ rtspUrl: url })
      });
      let data = {};
      try {
        data = await res.json();
      } catch (err) {
        data = {};
      }
      if (!res.ok || !data.ok) {
        throw new Error(data.error || ('HTTP ' + res.status));
      }

      lastRtspUrl = data.rtspUrl || url;
      rtspInput.value = lastRtspUrl;
      rtspInput.blur();
      setSourceMsg('Đã đổi link RTSP. Đang nhận khung hình từ nguồn mới…', 'ok');
      reloadStream();
      await refresh();
    } catch (err) {
      setSourceMsg(err && err.message ? err.message : 'Không thể đổi link RTSP.', 'err');
    } finally {
      sourceBusy = false;
      btn.disabled = false;
    }
  });

  // --- Chọn model ONNX đang chạy: đổi ngay không cần khởi động lại app ---
  const modelSelect = $('model-select');
  const modelDesc = $('model-desc');
  const modelMsg = $('model-msg');
  const modelActive = $('model-active');
  let models = [];
  let modelBusy = false;
  let modelLoaded = false;

  function setModelMsg(text, kind) {
    modelMsg.textContent = text;
    modelMsg.className = 'hint source-msg cfg-msg' + (kind ? ' ' + kind : '');
  }

  function findModel(id) {
    return models.find(function (m) { return m.id === id; }) || null;
  }

  function renderModelInfo() {
    const m = findModel(modelSelect.value);
    if (!m) {
      modelDesc.textContent = 'Chưa có model nào.';
      return;
    }

    const desc = document.createElement('span');
    desc.textContent = m.description || 'Không có mô tả.';

    const meta = document.createElement('div');
    meta.className = 'model-meta';
    const cls = document.createElement('span');
    cls.className = 'tag';
    cls.textContent = (m.classCount || 0) + ' lớp';
    meta.append(cls);

    const path = document.createElement('span');
    path.className = 'model-path';
    path.textContent = m.path;

    modelDesc.replaceChildren(desc, meta, path);
  }

  async function loadModels() {
    try {
      const res = await fetch('/api/models', { cache: 'no-store' });
      if (!res.ok) {
        return;
      }
      const data = await res.json();
      const list = data.models || [];
      const changed = list.length !== models.length ||
        list.some(function (m, i) { return !models[i] || models[i].id !== m.id; });
      models = list;
      if (changed) {
        modelSelect.replaceChildren(...models.map(function (m) {
          const opt = document.createElement('option');
          opt.value = m.id;
          opt.textContent = m.name;
          return opt;
        }));
      }
      if (!modelBusy && data.current && findModel(data.current)) {
        modelSelect.value = data.current;
      }
      modelActive.textContent = (findModel(data.current) || {}).name || data.current || '–';
      modelSelect.disabled = modelBusy || !models.length;
      renderModelInfo();
      modelLoaded = true;
    } catch (err) {
      // Giữ nguyên UI hiện tại, thử lại ở lần đồng bộ sau.
    }
  }

  modelSelect.addEventListener('change', async function () {
    if (modelBusy) {
      return;
    }

    const id = modelSelect.value;
    const m = findModel(id);
    modelBusy = true;
    modelSelect.disabled = true;
    setModelMsg('Đang nạp model ' + (m ? m.name : id) + '…', '');
    try {
      const res = await fetch('/api/models', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ id: id })
      });
      let data = {};
      try { data = await res.json(); } catch (err) { data = {}; }
      if (!res.ok || !data.ok) {
        throw new Error(data.error || ('HTTP ' + res.status));
      }

      modelActive.textContent = data.model || id;
      setModelMsg('Đã đổi sang model ' + (data.model || id) + '.', 'ok');
      await refresh();
    } catch (err) {
      setModelMsg(err && err.message ? err.message : 'Không thể đổi model.', 'err');
      await loadModels(); // đưa select về model đang chạy
    } finally {
      modelBusy = false;
      modelSelect.disabled = !models.length;
      renderModelInfo();
    }
  });

  $('reset').addEventListener('click', async function () {
    if (!confirm('Đặt lại toàn bộ số đếm về 0?')) {
      return;
    }

    const btn = $('reset');
    btn.disabled = true;
    try {
      await fetch('/api/reset', { method: 'POST' });
      lastTotal = -1;
      lastEventKey = '';
      await refresh();
    } finally {
      btn.disabled = false;
    }
  });

  // --- Cấu hình demo: slider ngưỡng YOLO, bật/tắt box, tail + độ dài tail, box bị lọc ---
  const cfgSliders = {
    confidenceThreshold: { el: $('cfg-conf'), val: $('cfg-conf-val'), fmt: function (v) { return Number(v).toFixed(2); } },
    iouThreshold: { el: $('cfg-iou'), val: $('cfg-iou-val'), fmt: function (v) { return Number(v).toFixed(2); } },
    trailLength: { el: $('cfg-trail-length'), val: $('cfg-trail-length-val'), fmt: function (v) { return Math.round(Number(v)) + ' điểm'; } }
  };
  const cfgToggles = {
    showBoxes: $('cfg-boxes'),
    trailsEnabled: $('cfg-trails'),
    showFiltered: $('cfg-filtered'),
    showLine: $('cfg-line'),
    showHud: $('cfg-hud')
  };
  const cfgControls = [].concat(
    Object.keys(cfgSliders).map(function (k) { return cfgSliders[k].el; }),
    Object.keys(cfgToggles).map(function (k) { return cfgToggles[k]; })
  );
  let cfgLoaded = false;
  let cfgPending = {};
  let cfgTimer = null;

  function setCfgMsg(text, kind) {
    cfgMsg.textContent = text;
    cfgMsg.className = 'hint source-msg cfg-msg' + (kind ? ' ' + kind : '');
  }

  function refreshTrailRow() {
    $('cfg-trail-row').classList.toggle('muted', !cfgToggles.trailsEnabled.checked);
  }

  function applyConfigToUi(cfg) {
    if (!cfg) return;
    Object.keys(cfgSliders).forEach(function (key) {
      if (!(key in cfg)) return;
      const item = cfgSliders[key];
      if (document.activeElement !== item.el) {
        item.el.value = cfg[key];
      }
      item.val.textContent = item.fmt(item.el.value);
    });
    Object.keys(cfgToggles).forEach(function (key) {
      if (!(key in cfg) || (key in cfgPending)) return;
      cfgToggles[key].checked = !!cfg[key];
    });
    refreshTrailRow();
  }

  function enableConfigUi() {
    cfgControls.forEach(function (el) { el.disabled = false; });
  }

  async function loadConfig() {
    try {
      const res = await fetch('/api/config', { cache: 'no-store' });
      if (!res.ok) return;
      applyConfigToUi(await res.json());
      cfgLoaded = true;
      enableConfigUi();
    } catch (err) {
      // Thử lại ở lần đồng bộ sau
    }
  }

  function queueConfig(key, value) {
    cfgPending[key] = value;
    clearTimeout(cfgTimer);
    cfgTimer = setTimeout(flushConfig, 90);
  }

  async function flushConfig() {
    const body = cfgPending;
    cfgPending = {};
    if (!Object.keys(body).length) return;
    try {
      const res = await fetch('/api/config', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      let data = {};
      try { data = await res.json(); } catch (err) { data = {}; }
      if (!res.ok || !data.ok) throw new Error(data.error || ('HTTP ' + res.status));
      if (!Object.keys(cfgPending).length) {
        applyConfigToUi(data.config);
      }
      setCfgMsg('Đã áp dụng cấu hình demo.', 'ok');
    } catch (err) {
      setCfgMsg(err && err.message ? err.message : 'Không thể cập nhật cấu hình.', 'err');
      loadConfig();
    }
  }

  Object.keys(cfgSliders).forEach(function (key) {
    const item = cfgSliders[key];
    item.el.addEventListener('input', function () {
      item.val.textContent = item.fmt(item.el.value);
      const value = key === 'trailLength' ? parseInt(item.el.value, 10) : parseFloat(item.el.value);
      queueConfig(key, value);
    });
  });

  Object.keys(cfgToggles).forEach(function (key) {
    cfgToggles[key].addEventListener('change', function () {
      refreshTrailRow();
      queueConfig(key, cfgToggles[key].checked);
    });
  });

  $('cfg-reset').addEventListener('click', async function () {
    const btn = $('cfg-reset');
    btn.disabled = true;
    cfgPending = {};
    clearTimeout(cfgTimer);
    try {
      const res = await fetch('/api/config/reset', { method: 'POST' });
      let data = {};
      try { data = await res.json(); } catch (err) { data = {}; }
      if (res.ok && data.ok) {
        applyConfigToUi(data.config);
        setCfgMsg('Đã đưa cấu hình demo về mặc định.', 'ok');
      } else {
        setCfgMsg(data.error || 'Không thể đặt lại cấu hình.', 'err');
      }
    } catch (err) {
      setCfgMsg('Không thể đặt lại cấu hình.', 'err');
    } finally {
      btn.disabled = false;
    }
  });

  loadConfig();
  loadModels();
  refresh();
  setInterval(refresh, 700);

  setInterval(function () {
    if (!cfgLoaded) {
      loadConfig();
    }
    if (!modelLoaded) {
      loadModels();
    }
  }, 3000);

  setInterval(function () {
    if (img.complete && img.naturalWidth === 0) {
      reloadStream();
    }
  }, 4000);
})();
</script>
</body>
</html>
""";
}

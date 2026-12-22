namespace YOLOByteTrack.App.Web;

/// <summary>
/// Trang nhỏ để xem một link stream bất kỳ (RTSP/HTTP) dưới dạng video thô:
/// không chạy nhận diện, không vẽ bounding box, track ID hay vạch đếm.
/// Luồng hình do /raw.mjpg chuyển tiếp từ link người dùng nhập.
/// </summary>
public static class RawStreamPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="vi">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>YOLOByteTrack · Xem stream thô</title>
<style>
  :root{
    --bg:#0b0f14; --panel:#111821; --panel-2:#0e141c; --line:#1e2a37;
    --text:#e6eef7; --muted:#8798ab; --accent:#22d3ee; --accent-2:#34d399; --danger:#f87171;
  }
  *{box-sizing:border-box}
  body{
    margin:0; min-height:100vh; color:var(--text); font-family:"Segoe UI",system-ui,-apple-system,Arial,sans-serif;
    background:
      radial-gradient(1000px 500px at 10% -10%,rgba(34,211,238,.10),transparent 60%),
      radial-gradient(800px 420px at 95% 0%,rgba(52,211,153,.08),transparent 55%),
      var(--bg);
  }
  header{
    display:flex; align-items:center; justify-content:space-between; gap:16px; flex-wrap:wrap;
    padding:16px 24px; border-bottom:1px solid var(--line); background:rgba(10,15,21,.72);
  }
  .brand{display:flex; align-items:center; gap:12px; min-width:0}
  .logo{
    width:40px;height:40px;border-radius:11px;display:grid;place-items:center;font-weight:800;font-size:19px;
    color:#04121a;background:linear-gradient(145deg,var(--accent),var(--accent-2));
  }
  h1{margin:0;font-size:16.5px}
  .sub{margin:2px 0 0;font-size:12.5px;color:var(--muted)}
  a{color:var(--accent);text-decoration:none;font-size:13px}
  a:hover{text-decoration:underline}
  main{max-width:1200px;margin:0 auto;padding:20px 24px 32px;display:flex;flex-direction:column;gap:14px}
  form{display:flex;gap:8px}
  input{
    flex:1;min-width:0;font-family:Consolas,ui-monospace,monospace;font-size:13px;color:var(--text);
    background:var(--panel-2);border:1px solid var(--line);border-radius:10px;padding:11px 13px;outline:none;
  }
  input:focus{border-color:rgba(34,211,238,.65);box-shadow:0 0 0 3px rgba(34,211,238,.12)}
  button{
    font:inherit;font-size:13px;font-weight:600;color:#06121a;cursor:pointer;
    padding:11px 18px;border-radius:10px;border:0;background:linear-gradient(145deg,var(--accent),#7dd3fc);
  }
  button:hover{filter:brightness(1.08)}
  .msg{margin:0;min-height:17px;font-size:12.5px;color:var(--muted)}
  .msg.err{color:#fecaca}
  .video-wrap{
    position:relative;border-radius:14px;overflow:hidden;background:#05080b;
    border:1px solid #1b2632;aspect-ratio:16/9;
  }
  .video-wrap img{width:100%;height:100%;object-fit:contain;display:block;background:#05080b}
  .video-wrap img:not([src]){display:none}
  .badge{
    position:absolute;left:12px;top:12px;padding:6px 11px;border-radius:8px;font-size:11.5px;font-weight:700;
    letter-spacing:.6px;color:#c7f9ff;background:rgba(4,18,26,.65);border:1px solid rgba(34,211,238,.35);
  }
  .hint{font-size:12px;color:var(--muted);margin:0}
</style>
</head>
<body>

<header>
  <div class="brand">
    <div class="logo">Y</div>
    <div>
      <h1>Xem stream thô</h1>
      <p class="sub">Chỉ phát video từ link — không nhận diện, không đếm</p>
    </div>
  </div>
  <a href="/">← Về dashboard đếm sản phẩm</a>
</header>

<main>
  <form id="form" autocomplete="off">
    <input id="src" type="text" inputmode="url" spellcheck="false"
           placeholder="rtsp://admin:123456@192.168.1.100:554/stream  hoặc  http://…">
    <button type="submit">Xem</button>
  </form>
  <p class="msg" id="msg">Dán link RTSP/HTTP rồi bấm Xem. Hỗ trợ rtsp://, rtsps://, http://, https://</p>

  <div class="video-wrap">
    <img id="stream" alt="Stream thô">
    <div class="badge">RAW · MJPEG</div>
  </div>
</main>

<script>
(function () {
  var form = document.getElementById('form');
  var input = document.getElementById('src');
  var img = document.getElementById('stream');
  var msg = document.getElementById('msg');
  var current = '';

  function setMessage(text, isError) {
    msg.textContent = text;
    msg.className = 'msg' + (isError ? ' err' : '');
  }

  function play(url) {
    current = url;
    input.value = url;
    img.src = '/raw.mjpg?src=' + encodeURIComponent(url);
    setMessage('Đang kết nối tới ' + url, false);
    history.replaceState(null, '', '/view?src=' + encodeURIComponent(url));
  }

  form.addEventListener('submit', function (ev) {
    ev.preventDefault();
    var url = input.value.trim();
    if (!url) {
      setMessage('Nhập link stream trước khi xem.', true);
      input.focus();
      return;
    }
    play(url);
  });

  img.addEventListener('error', function () {
    if (!current) {
      return;
    }
    setMessage('Mất kết nối, đang thử lại…', true);
    setTimeout(function () {
      if (current) {
        img.src = '/raw.mjpg?src=' + encodeURIComponent(current) + '&t=' + Date.now();
      }
    }, 2000);
  });

  var initial = new URLSearchParams(location.search).get('src');
  if (initial) {
    play(initial);
  } else {
    fetch('/api/source', { cache: 'no-store' })
      .then(function (res) { return res.ok ? res.json() : null; })
      .then(function (data) {
        if (data && data.rtspUrl && !input.value) {
          input.value = data.rtspUrl;
        }
      })
      .catch(function () {});
  }
})();
</script>
</body>
</html>
""";
}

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
<meta name="color-scheme" content="dark">
<title>YOLOByteTrack · Giám sát dây chuyền</title>
<style>
  :root{
    /* Bảng điều khiển nhà máy: graphite ấm + vàng cảnh báo + xanh chạy máy + đỏ sự cố. */
    --bg:#141317; --bg-deep:#0e0d11; --panel:#1b1a1f; --panel-2:#211f26;
    --line:#332f38; --line-soft:#272430;
    --paper:#ede7da; --muted:#a49c8e; --faint:#8f8779;
    --signal:#f2b705; --signal-strong:#ffc826; --signal-ink:#1c1503;
    --run:#4ade80; --warn:#fbbf24; --alarm:#ff6b5e;
    --radius:8px; --radius-sm:5px;
    --font-ui:"Bahnschrift","Segoe UI Variable Display","Segoe UI",system-ui,sans-serif;
    --font-body:"Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;
    --font-mono:"Cascadia Mono","Consolas",ui-monospace,monospace;
  }
  *{box-sizing:border-box}
  html,body{height:100%}
  body{
    margin:0;font-family:var(--font-body);font-size:13.5px;line-height:1.45;
    color:var(--paper);background:var(--bg);min-height:100%;
  }
  body::before{
    /* Dải cảnh báo vàng–đen kiểu băng tải: điểm nhấn duy nhất của trang. */
    content:"";display:block;height:5px;
    background:repeating-linear-gradient(-45deg,var(--signal) 0 12px,#17141a 12px 24px);
  }
  a{color:var(--signal);text-decoration:none}
  a:hover{text-decoration:underline}
  :focus-visible{outline:2px solid var(--signal);outline-offset:2px}
  ::-webkit-scrollbar{width:10px;height:10px}
  ::-webkit-scrollbar-track{background:var(--bg-deep)}
  ::-webkit-scrollbar-thumb{background:var(--line);border-radius:999px;border:2px solid var(--bg-deep)}
  ::-webkit-scrollbar-thumb:hover{background:var(--muted)}

  /* ===== Thanh trên: mast của máy ===== */
  .topbar{
    display:flex;align-items:center;justify-content:space-between;gap:20px;
    padding:14px 26px;border-bottom:1px solid var(--line);
    background:var(--bg-deep);position:sticky;top:0;z-index:10;
  }
  .brand{display:flex;align-items:center;gap:14px;min-width:0}
  .logo{
    width:40px;height:40px;border-radius:var(--radius-sm);display:grid;place-items:center;
    font-family:var(--font-ui);font-weight:700;font-size:19px;color:var(--signal-ink);
    background:var(--signal);box-shadow:inset 0 -3px 0 rgba(0,0,0,.18);
  }
  .brand h1{margin:0;font-family:var(--font-ui);font-size:16px;font-weight:600;letter-spacing:.01em;white-space:nowrap}
  .brand p{
    margin:2px 0 0;font-family:var(--font-mono);font-size:11px;color:var(--faint);
    white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:52vw;
  }
  .top-right{display:flex;align-items:center;gap:10px;flex-wrap:wrap;justify-content:flex-end}
  .pill{
    display:flex;align-items:center;gap:8px;padding:6px 12px;border-radius:999px;
    background:transparent;border:1px solid var(--line);
    font-family:var(--font-ui);font-size:12px;font-weight:600;letter-spacing:.02em;
    color:var(--paper);transition:.25s;
  }
  .pill .dot{width:8px;height:8px;border-radius:50%;background:var(--run);box-shadow:0 0 8px rgba(74,222,128,.6)}
  .pill.off{border-color:rgba(255,107,94,.45);color:#fecaca}
  .pill.off .dot{background:var(--alarm);box-shadow:0 0 8px rgba(255,107,94,.6)}

  /* ===== Nút ===== */
  button{
    font-family:var(--font-ui);font-size:12.5px;font-weight:600;cursor:pointer;
    color:var(--signal-ink);padding:8px 14px;border-radius:var(--radius-sm);
    border:1px solid rgba(0,0,0,.25);background:var(--signal);
    transition:background .15s,color .15s,border-color .15s,transform .1s;
  }
  button:hover{background:var(--signal-strong)}
  button:active{transform:translateY(1px)}
  button:disabled{opacity:.5;cursor:progress}
  button.ghost,a.ghost{
    display:inline-block;background:transparent;border:1px solid var(--line);color:var(--paper);
    padding:8px 14px;border-radius:var(--radius-sm);
    font-family:var(--font-ui);font-size:12.5px;font-weight:600;
  }
  button.ghost:hover,a.ghost:hover{border-color:var(--signal);color:var(--signal);text-decoration:none;background:transparent}
  button.danger:hover{border-color:var(--alarm);color:var(--alarm)}

  /* ===== Khung trang ===== */
  main{
    display:grid;grid-template-columns:minmax(0,1fr) 390px;gap:16px;
    padding:16px 26px 8px;max-width:1720px;margin:0 auto;
  }
  .card{
    background:var(--panel);border:1px solid var(--line);border-radius:var(--radius);
    box-shadow:inset 0 1px 0 rgba(255,255,255,.03);
  }
  .main-col{display:flex;flex-direction:column;gap:16px;min-width:0}

  /* ===== Camera ===== */
  .video-card{padding:12px;display:flex;flex-direction:column;gap:10px;min-width:0}
  .video-grid{display:grid;grid-template-columns:1fr 1fr;gap:10px}
  .video-wrap{
    position:relative;border-radius:var(--radius-sm);overflow:hidden;background:#07060a;
    border:1px solid var(--line);aspect-ratio:16/9;
  }
  .video-wrap img{width:100%;height:100%;object-fit:contain;display:block;background:#07060a}
  .video-wrap img.offline{opacity:.35}
  .video-badge{
    position:absolute;left:10px;bottom:10px;display:flex;align-items:center;gap:7px;
    padding:4px 9px;border-radius:3px;font-family:var(--font-mono);font-size:10.5px;
    font-weight:600;letter-spacing:.06em;color:var(--paper);
    background:rgba(10,9,12,.82);border:1px solid rgba(255,255,255,.16);
    transition:color .25s,border-color .25s;
  }
  .video-badge::before{
    content:"";width:6px;height:6px;border-radius:50%;background:var(--run);
    animation:blink 1.6s infinite;
  }
  .video-badge.offline{color:var(--muted)}
  .video-badge.offline::before{background:var(--muted);animation:none}
  @keyframes blink{0%,100%{opacity:1}50%{opacity:.25}}
  .video-tag{
    position:absolute;right:10px;bottom:10px;padding:4px 8px;border-radius:3px;
    font-family:var(--font-mono);font-size:10.5px;color:var(--muted);
    background:rgba(10,9,12,.7);border:1px solid rgba(255,255,255,.1);
  }
  .video-meta{
    display:grid;grid-template-columns:repeat(4,minmax(0,1fr));
    border:1px solid var(--line);border-radius:var(--radius-sm);overflow:hidden;
    background:var(--bg-deep);
  }
  .video-meta > div{
    padding:8px 12px;display:flex;flex-direction:column;gap:2px;min-width:0;
    border-left:1px solid var(--line);
  }
  .video-meta > div:first-child{border-left:0}
  .video-meta .k{font-family:var(--font-ui);font-size:10.5px;letter-spacing:.03em;color:var(--faint)}
  .video-meta span:last-child{
    font-family:var(--font-mono);font-size:12.5px;color:var(--paper);
    white-space:nowrap;overflow:hidden;text-overflow:ellipsis;
  }

  /* ===== Cột phải: đồng hồ đếm + điều khiển ===== */
  .side{display:flex;flex-direction:column;gap:12px;min-width:0}
  .total-card{padding:16px 18px 14px;border-left:3px solid var(--signal)}
  .label{margin:0;font-family:var(--font-ui);font-size:11px;letter-spacing:.03em;color:var(--muted)}
  .total{
    font-family:var(--font-mono);font-size:58px;line-height:1;font-weight:600;
    margin:10px 0 6px;font-variant-numeric:tabular-nums;color:var(--signal);
  }
  .sub{font-family:var(--font-mono);font-size:11.5px;color:var(--muted)}
  .metrics{display:grid;grid-template-columns:1fr 1fr;gap:12px}
  .metric{padding:12px 14px}
  .metric-value{
    font-family:var(--font-mono);font-size:24px;font-weight:600;margin-top:4px;
    font-variant-numeric:tabular-nums;color:var(--paper);
  }
  .card-head{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:11px 14px;border-bottom:1px solid var(--line-soft)}
  .card-head h2{margin:0;font-family:var(--font-ui);font-size:13px;font-weight:600;letter-spacing:.02em}
  .hint,.link{font-size:11.5px;color:var(--faint)}
  .link{color:var(--signal)}

  /* ===== Form & điều khiển ===== */
  input::placeholder{color:var(--faint)}
  .source-form{display:flex;gap:8px;padding:12px 14px 4px}
  .source-form input,.model-select,.bm-select{
    flex:1;min-width:0;font-family:var(--font-mono);font-size:12px;color:var(--paper);
    background:var(--bg-deep);border:1px solid var(--line);border-radius:var(--radius-sm);
    padding:8px 10px;outline:none;transition:border-color .15s,box-shadow .15s;
  }
  .source-form input:focus,.model-select:focus,.bm-select:focus{
    border-color:var(--signal);box-shadow:0 0 0 3px rgba(242,183,5,.12);
  }
  .source-form button{white-space:nowrap;padding:8px 12px}
  .source-msg{margin:0;padding:2px 14px 0;min-height:16px;font-size:11px;line-height:1.4;color:var(--faint)}
  .source-msg.ok{color:var(--run)}
  .source-msg.err{color:var(--alarm)}
  .source-card .source-msg{padding:2px 14px 10px}
  .model-select{width:100%;cursor:pointer}
  .model-select:disabled{opacity:.55;cursor:progress}
  .model-desc{
    font-size:12px;line-height:1.5;color:var(--muted);background:var(--bg-deep);
    border:1px solid var(--line);border-radius:var(--radius-sm);padding:9px 11px;margin-top:6px;
  }
  .model-meta{display:flex;gap:6px;flex-wrap:wrap;margin-top:7px}
  .model-path{
    display:block;margin-top:7px;font-family:var(--font-mono);
    font-size:10.5px;color:var(--faint);word-break:break-all;
  }

  /* ===== Chọn động cơ suy luận (CPU / VGA / iGPU) ===== */
  .device-grid{display:grid;grid-template-columns:1fr;gap:7px}
  .device-btn{
    display:flex;flex-direction:column;align-items:flex-start;gap:3px;width:100%;
    text-align:left;padding:9px 11px;border-radius:var(--radius-sm);
    background:var(--bg-deep);border:1px solid var(--line);color:var(--paper);
    font-family:var(--font-body);font-weight:400;cursor:pointer;
    transition:border-color .15s,background .15s,opacity .15s;
  }
  .device-btn:hover:not(:disabled){border-color:var(--signal);background:rgba(242,183,5,.05)}
  .device-btn.active{
    border-color:var(--signal);background:rgba(242,183,5,.10);
    box-shadow:inset 3px 0 0 var(--signal);
  }
  .device-btn.unavailable{opacity:.52;cursor:not-allowed;background:rgba(14,13,17,.6)}
  .device-btn:disabled:not(.unavailable){opacity:.6;cursor:progress}
  .device-btn-top{display:flex;align-items:center;justify-content:space-between;gap:8px;width:100%}
  .device-btn-title{
    display:inline-flex;align-items:center;gap:7px;
    font-family:var(--font-ui);font-size:12.5px;font-weight:600;letter-spacing:.02em;color:var(--paper);
  }
  .device-dot{width:7px;height:7px;border-radius:50%;background:var(--faint);flex:none}
  .device-btn.ready .device-dot{background:var(--muted)}
  .device-btn.active .device-dot{background:var(--run);box-shadow:0 0 7px rgba(74,222,128,.65)}
  .device-btn.unavailable .device-dot{background:var(--alarm);opacity:.55}
  .device-state{
    font-family:var(--font-mono);font-size:10px;padding:1px 6px;border-radius:3px;
    border:1px solid var(--line);color:var(--muted);white-space:nowrap;
  }
  .device-btn.active .device-state{border-color:rgba(242,183,5,.55);color:var(--signal);background:rgba(242,183,5,.1)}
  .device-btn.unavailable .device-state{border-color:rgba(255,107,94,.3);color:var(--faint)}
  .device-name{
    font-size:11.5px;color:var(--paper);width:100%;
    white-space:nowrap;overflow:hidden;text-overflow:ellipsis;
  }
  .device-btn.unavailable .device-name{color:var(--faint)}
  .device-sub{
    font-family:var(--font-mono);font-size:10.5px;color:var(--faint);
    line-height:1.35;width:100%;
  }
  .bm-dev-badge{
    display:inline-block;padding:1px 6px;border-radius:3px;font-family:var(--font-mono);
    font-size:10px;font-weight:600;border:1px solid var(--line);color:var(--muted);
    background:var(--bg-deep);white-space:nowrap;
  }
  .bm-dev-badge.vga{border-color:rgba(74,222,128,.45);color:var(--run);background:rgba(74,222,128,.08)}
  .bm-dev-badge.igpu{border-color:rgba(242,183,5,.45);color:var(--signal);background:rgba(242,183,5,.08)}
  .bm-dev-badge.cpu{border-color:var(--line);color:var(--muted)}

  /* ===== Cấu hình demo ===== */
  .cfg{padding:10px 14px 14px;display:flex;flex-direction:column;gap:2px}
  .cfg-row{display:flex;flex-direction:column;gap:5px;padding:6px 0}
  .cfg-top{display:flex;justify-content:space-between;align-items:center;gap:10px;font-size:12px}
  .cfg-val{font-family:var(--font-mono);font-size:11.5px;color:var(--signal);font-weight:600}
  .cfg input[type=range]{
    -webkit-appearance:none;appearance:none;width:100%;height:18px;margin:0;background:transparent;cursor:pointer;
  }
  .cfg input[type=range]::-webkit-slider-runnable-track{height:3px;background:var(--line);border-radius:999px}
  .cfg input[type=range]::-webkit-slider-thumb{
    -webkit-appearance:none;appearance:none;width:13px;height:13px;border-radius:50%;
    background:var(--signal);margin-top:-5px;border:2px solid var(--bg);
  }
  .cfg input[type=range]:disabled{opacity:.5;cursor:progress}
  .cfg-row.muted{opacity:.45}
  .cfg-toggles{
    display:grid;grid-template-columns:1fr 1fr;gap:2px 22px;
    border-top:1px solid var(--line-soft);margin-top:6px;padding-top:6px;
  }
  .switch{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:6px 0;cursor:pointer;font-size:12px}
  .switch input{
    -webkit-appearance:none;appearance:none;flex:none;margin:0;width:34px;height:20px;border-radius:999px;
    background:var(--bg-deep);border:1px solid var(--line);position:relative;cursor:pointer;transition:.2s;
  }
  .switch input::after{
    content:"";position:absolute;top:2px;left:2px;width:14px;height:14px;border-radius:50%;
    background:var(--faint);transition:.2s;
  }
  .switch input:checked{background:var(--signal);border-color:var(--signal)}
  .switch input:checked::after{left:16px;background:var(--signal-ink)}
  .switch input:disabled{opacity:.5;cursor:progress}
  .cfg-msg{padding:0;margin-top:4px}

  /* ===== Đếm theo lớp ===== */
  .class-list{display:flex;flex-direction:column;gap:10px;padding:10px 14px 14px;max-height:220px;overflow:auto}
  .class-row{display:flex;flex-direction:column;gap:4px}
  .class-top{display:flex;justify-content:space-between;gap:8px;font-size:12px}
  .class-name{font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
  .class-count{font-family:var(--font-mono);font-size:11px;color:var(--muted);white-space:nowrap;font-variant-numeric:tabular-nums}
  .class-count.ok{color:var(--run);font-weight:600}
  .class-count.warn{color:var(--warn);font-weight:600}
  .class-count.bad{color:var(--alarm);font-weight:600}
  .bar{height:4px;border-radius:999px;background:var(--bg-deep);overflow:hidden;border:1px solid var(--line-soft)}
  .bar > i{display:block;height:100%;border-radius:999px;background:var(--signal);transition:width .4s}
  .bar > i.ok{background:var(--run)}
  .bar > i.warn{background:var(--warn)}
  .bar > i.bad{background:var(--alarm)}
  .empty{margin:4px 0;font-size:11.5px;color:var(--faint)}

  /* ===== Sự kiện gần đây ===== */
  .events{padding:4px 8px 8px;max-height:300px;overflow:auto}
  .events table{width:100%;border-collapse:collapse;font-size:11.5px}
  .events th{
    font-family:var(--font-ui);text-align:left;color:var(--faint);font-weight:600;
    font-size:10px;letter-spacing:.03em;padding:5px 8px;border-bottom:1px solid var(--line);
  }
  .events td{padding:6px 8px;border-top:1px solid var(--line-soft);font-variant-numeric:tabular-nums}
  .events td.mono{font-family:var(--font-mono);color:var(--muted)}
  .events tr.new td{animation:flash 1.2s ease-out}
  @keyframes flash{from{background:rgba(242,183,5,.14)}to{background:transparent}}

  /* ===== Chọn chế độ ===== */
  .mode-switch{
    display:inline-flex;background:var(--bg-deep);border:1px solid var(--line);
    border-radius:var(--radius-sm);padding:2px;gap:2px;
  }
  .mode-btn{
    background:transparent;color:var(--muted);padding:4px 10px;border-radius:3px;
    font-family:var(--font-ui);font-size:11px;font-weight:600;border:0;
  }
  .mode-btn:hover{color:var(--paper);background:transparent}
  .mode-btn.active{background:var(--signal);color:var(--signal-ink)}
  .mode-btn:disabled{opacity:.5}

  /* ===== Benchmark ===== */
  .bm-card{padding:14px;display:flex;flex-direction:column;gap:10px}
  .bm-head{display:flex;justify-content:space-between;align-items:flex-start;gap:12px;flex-wrap:wrap}
  .bm-head-main{display:flex;align-items:center;gap:12px;flex-wrap:wrap}
  .bm-head h2{margin:0;font-family:var(--font-ui);font-size:13.5px;font-weight:600}
  .head-note{color:var(--faint);font-weight:400;font-size:12px}
  .bm-tags{display:flex;gap:6px;align-items:center;flex-wrap:wrap}
  .tag{
    display:inline-flex;align-items:center;gap:4px;font-family:var(--font-mono);
    font-size:10.5px;padding:3px 8px;border-radius:3px;
    border:1px solid var(--line);color:var(--muted);background:var(--bg-deep);
  }
  .tag strong{color:var(--paper);font-weight:600}
  #fusionCountVal{color:var(--signal)}
  #skipPctVal{color:var(--warn)}
  #accVal{color:var(--run)}
  #accVal[data-tone=ok]{color:var(--run)}
  #accVal[data-tone=warn]{color:var(--warn)}
  #accVal[data-tone=bad]{color:var(--alarm)}
  #totalIdsVal{color:var(--muted)}
  .bm-toolbar{
    display:flex;align-items:center;gap:8px;flex-wrap:wrap;
    padding:8px 10px;border-radius:var(--radius-sm);
    background:var(--bg-deep);border:1px solid var(--line);
  }
  .spacer{flex:1}
  .bm-select{flex:none;width:auto;padding:5px 8px;font-size:11.5px;cursor:pointer}
  .bm-check{display:inline-flex;align-items:center;gap:6px;font-size:11.5px;color:var(--muted);cursor:pointer;user-select:none}
  .bm-check input,.bm-chip input{accent-color:var(--signal);margin:0;cursor:pointer}
  .bm-btn-all{background:var(--run);color:#06130c;border-color:rgba(0,0,0,.25);padding:6px 12px;font-size:12px}
  .bm-btn-all:hover{background:#6ee7a0}
  .bm-btn-stop{
    background:transparent;color:var(--alarm);border:1px solid rgba(255,107,94,.5);
    padding:6px 12px;font-size:12px;
  }
  .bm-btn-stop:hover{background:rgba(255,107,94,.12)}
  .bm-models{display:flex;gap:6px;flex-wrap:wrap;align-items:center}
  .bm-chip{
    display:inline-flex;align-items:center;gap:6px;font-family:var(--font-mono);
    font-size:10.5px;color:var(--muted);background:var(--bg-deep);border:1px solid var(--line);
    border-radius:3px;padding:3px 8px;cursor:pointer;user-select:none;
  }
  .bm-chip:hover{border-color:var(--muted)}
  .bm-chip.coco{border-color:rgba(251,191,36,.35);color:var(--warn)}
  .bm-banner{
    padding:9px 11px;border-radius:var(--radius-sm);background:var(--bg-deep);
    border:1px solid var(--line);border-left:3px solid var(--signal);
    font-size:12px;color:var(--paper);display:none;flex-direction:column;gap:6px;
  }
  .bm-banner.done{border-left-color:var(--run)}
  .bm-banner.err{border-left-color:var(--alarm)}
  .bm-banner-top{display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap}
  .bm-progress{height:5px;border-radius:999px;background:#000;overflow:hidden;border:1px solid var(--line)}
  .bm-progress > i{display:block;height:100%;background:var(--signal);transition:width .35s}
  .bm-mode-msg{padding:0;min-height:0}
  .cam2-form{padding:0 0 10px}
  .bm-table-wrap{overflow:auto;max-height:300px;border:1px solid var(--line);border-radius:var(--radius-sm)}
  .bm-table{width:100%;min-width:920px;border-collapse:collapse;font-size:11.5px;text-align:left}
  .bm-table thead th{
    position:sticky;top:0;z-index:1;background:var(--panel-2);
    font-family:var(--font-ui);font-weight:600;font-size:10.5px;color:var(--faint);
    letter-spacing:.03em;padding:6px 8px;border-bottom:1px solid var(--line);white-space:nowrap;
  }
  .bm-table td{padding:6px 8px;border-top:1px solid var(--line-soft);vertical-align:middle}
  .bm-row{cursor:pointer;transition:background .15s}
  .bm-row:hover{background:rgba(242,183,5,.05)}
  .bm-row.best{background:rgba(242,183,5,.07)}
  .bm-row.best td:first-child{border-left:2px solid var(--signal)}
  .bm-best-badge{
    display:inline-block;margin-right:5px;padding:0 5px;border-radius:2px;
    font-family:var(--font-mono);font-size:9.5px;font-weight:600;
    background:var(--signal);color:var(--signal-ink);
  }
  .bm-table .num{font-family:var(--font-mono);font-variant-numeric:tabular-nums;white-space:nowrap}
  .bm-table .num.strong{color:var(--signal);font-weight:600}
  .bm-table .num.ok{color:var(--run)}
  .bm-table .num.warn{color:var(--warn)}
  .bm-table .num.bad{color:var(--alarm)}
  .bm-table .num.muted{color:var(--muted)}
  .bm-note{color:var(--muted);max-width:200px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
  .bm-model{white-space:nowrap}
  .bm-detail td{background:var(--bg-deep);padding:10px 12px}
  .bm-detail-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(230px,1fr));gap:5px}
  .bm-detail-item{
    display:flex;justify-content:space-between;align-items:center;gap:8px;
    font-family:var(--font-mono);font-size:10.5px;padding:4px 8px;border-radius:3px;
    background:var(--panel);border:1px solid var(--line-soft);
  }
  .bm-detail-name{font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
  .bm-detail-nums{white-space:nowrap;font-variant-numeric:tabular-nums}
  .diff.ok{color:var(--run);font-weight:600}
  .diff.warn{color:var(--warn);font-weight:600}
  .diff.bad{color:var(--alarm);font-weight:600}
  .bm-file-hint{margin:0;font-size:11px}

  /* ===== Chân trang ===== */
  footer{
    max-width:1720px;margin:0 auto;padding:12px 26px 22px;color:var(--faint);font-size:11px;
    font-family:var(--font-mono);display:flex;justify-content:space-between;gap:16px;flex-wrap:wrap;
  }
  footer a{color:var(--muted)}
  code{
    font-family:var(--font-mono);font-size:11px;background:var(--bg-deep);
    border:1px solid var(--line);padding:1px 5px;border-radius:3px;color:var(--muted);
  }

  @media (max-width:1180px){
    main{grid-template-columns:1fr}
    .side{display:grid;grid-template-columns:1fr 1fr}
    .grow{grid-column:1/-1}
  }
  @media (max-width:720px){
    .topbar{padding:12px 14px}
    main{padding:12px 14px}
    footer{padding:8px 14px 18px}
    .side{grid-template-columns:1fr}
    .video-grid{grid-template-columns:1fr}
    .video-meta{grid-template-columns:1fr 1fr}
    .video-meta > div:nth-child(3){border-left:0}
    .total{font-size:46px}
    .cfg-toggles{grid-template-columns:1fr}
  }
  @media (prefers-reduced-motion:reduce){
    *,*::before,*::after{
      animation-duration:.01ms !important;animation-iteration-count:1 !important;
      transition-duration:.01ms !important;
    }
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
    <button id="reset" class="ghost danger" type="button">Reset bộ đếm</button>
  </div>
</header>

<main>
  <div class="main-col">
  <section class="card video-card">
    <div class="video-grid">
      <div class="video-wrap">
        <img id="stream" src="/stream.mjpg" alt="Cam 1 - front_line">
        <div class="video-badge" id="live-badge">LIVE · CAM 1</div>
        <div class="video-tag">front_line · YOLO + ByteTrack</div>
      </div>
      <div class="video-wrap">
        <img id="cam2Stream" alt="Cam 2 - front_line_close (đối diện)" class="offline">
        <div class="video-badge offline" id="cam2-badge">CAM 2 · ĐỐI DIỆN</div>
        <div class="video-tag" id="cam2-tag">front_line_close · YOLO + ByteTrack</div>
      </div>
    </div>
    <div class="video-meta">
      <div><span class="k">Nguồn</span><span id="meta-source">–</span></div>
      <div><span class="k">FPS xử lý</span><span id="meta-fps">–</span></div>
      <div><span class="k">Khung hình</span><span id="meta-frames">–</span></div>
      <div><span class="k">Thời gian chạy</span><span id="meta-uptime">–</span></div>
    </div>
  </section>

  <section class="card bm-card">
    <div class="bm-head">
      <div class="bm-head-main">
        <h2>Đối chiếu đáp án 3D &amp; Benchmark <span class="head-note">2 mắt đối diện</span></h2>
        <div class="mode-switch" role="group" aria-label="Chế độ nguồn video">
          <button id="modeVideoBtn" class="mode-btn" type="button">Video Benchmark</button>
          <button id="modeBottleBtn" class="mode-btn" type="button" title="Chuyển sang video demo dây chuyền chai vuông (bottle_conveyor.mp4, GT 11 chai/vòng)">Demo Chai Vuông</button>
          <button id="modeRtspBtn" class="mode-btn" type="button">RTSP Live</button>
        </div>
      </div>
      <div class="bm-tags">
        <span class="tag" id="loopProgressTag" style="display:none;">Frame <strong id="frameIdxVal">0</strong>/<span id="totalFramesVal">0</span> · Vòng <span id="loopCountVal">1</span> · <span id="simTimeVal">0.0s</span></span>
        <span class="tag" id="pacingTag" style="display:none;">Skip <strong id="skipPctVal">0%</strong> · Infer <strong id="inferMsVal">0ms</strong> (<span id="inferFpsVal">0</span> pair/s)</span>
        <span class="tag" id="dualCountsTag" style="display:none;">C1: <strong id="cam1CountVal">0</strong> · C2: <strong id="cam2CountVal">0</strong> · Fusion: <strong id="fusionCountVal">0</strong> · ID: <strong id="totalIdsVal">0</strong></span>
        <span class="tag">Đáp án 3D: <strong id="gtCountVal">0</strong> (<span id="gtClustersVal">0</span> chùm)</span>
        <span class="tag">Độ chính xác: <strong id="accVal">–</strong></span>
      </div>
    </div>

    <div class="bm-toolbar">
      <label class="hint" for="bmDurationSel">Mỗi model:</label>
      <select id="bmDurationSel" class="bm-select" title="Thời lượng test tính theo thời gian dây chuyền">
        <option value="30">30 giây (test nhanh)</option>
        <option value="55">55 giây (1 vòng video)</option>
        <option value="110">110 giây (2 vòng video)</option>
        <option value="120" selected>2 phút (120s)</option>
        <option value="180">3 phút (180s)</option>
        <option value="300">5 phút (300s)</option>
      </select>
      <label class="bm-check" title="Khi model nặng (FPS thấp hơn video gốc), tự skip frame để chạy đúng tốc độ dây chuyền thực tế.">
        <input type="checkbox" id="bmRealTimeChk" checked>
        <span>Skip frame theo dây chuyền thật</span>
      </label>
      <button id="bmAllBtn" class="bm-btn-all" type="button">Benchmark All</button>
      <button id="bmStopBtn" class="bm-btn-stop" type="button" style="display:none;">Dừng</button>
      <span class="spacer"></span>
      <button id="saveBmBtn" class="ghost" type="button">Lưu hiện tại</button>
      <a class="ghost" id="bmExportCsv" href="/api/benchmarks/export.csv">Xuất CSV</a>
      <button id="bmClearBtn" class="ghost" type="button">Xóa</button>
    </div>

    <div class="bm-models" id="bmModelsList"></div>

    <div class="bm-banner" id="bmBatchBanner">
      <div class="bm-banner-top">
        <span id="bmBatchMsg">Đang chuẩn bị…</span>
        <span id="bmBatchMeta" class="hint"></span>
      </div>
      <div class="bm-progress"><i id="bmBatchBar" style="width:0%"></i></div>
    </div>

    <p class="hint source-msg bm-mode-msg" id="mode-msg"></p>
    <form id="cam2-form" class="source-form cam2-form" style="display:none;">
      <input id="cam2-url" type="text" placeholder="rtsp://admin:123456@127.0.0.1:554/front_line_close" spellcheck="false" autocomplete="off">
      <button type="submit" class="ghost">Áp dụng Cam 2</button>
    </form>
    <div class="bm-table-wrap">
      <table class="bm-table">
        <thead>
          <tr>
            <th>Model</th>
            <th>Thiết bị</th>
            <th>FPS</th>
            <th>Infer</th>
            <th>Skip %</th>
            <th>C1 / C2</th>
            <th>Fusion</th>
            <th>GT</th>
            <th>Tổng / Lớp %</th>
            <th>ID</th>
            <th>Thời lượng</th>
            <th>Ghi chú</th>
            <th>Lúc</th>
          </tr>
        </thead>
        <tbody id="bmTableBody"><tr><td colspan="13" class="empty">Chưa có dữ liệu benchmark.</td></tr></tbody>
      </table>
    </div>
    <p class="hint bm-file-hint" id="bmFileHint">Nhấn vào 1 dòng để xem chi tiết số đếm từng lớp so với thực tế (GT).</p>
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
        <div class="cfg-top"><label for="cfg-trail-length">Độ dài vệt di chuyển (số điểm)</label><span class="cfg-val" id="cfg-trail-length-val">60 điểm</span></div>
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
      <div class="card metric"><p class="label">Lượt phát hiện</p><div class="metric-value" id="detections">0</div></div>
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

    <section class="card device-card">
      <div class="card-head"><h2>Động cơ suy luận</h2><span class="hint" id="device-active">–</span></div>
      <div class="cfg">
        <div class="device-grid" id="device-grid">
          <p class="empty">Đang dò phần cứng CPU / VGA / iGPU…</p>
        </div>
        <div style="display:flex;gap:8px;align-items:center;margin-top:8px;flex-wrap:wrap;">
          <button id="machine-check-btn" class="ghost" type="button" title="Đọc CPU/RAM/GPU, cấu hình suy luận và gợi ý tối ưu">Kiểm tra máy</button>
          <span class="hint" id="machine-summary"></span>
        </div>
        <pre class="hint" id="machine-report" style="display:none;white-space:pre-wrap;margin:8px 0 0;line-height:1.45;"></pre>
        <p class="hint source-msg cfg-msg" id="device-msg">Đổi giữa CPU, VGA và iGPU ngay lúc chạy để so sánh tốc độ.</p>
      </div>
    </section>

    <section class="card source-card">
      <div class="card-head"><h2>Đổi link RTSP</h2><span class="hint" id="source-type">–</span></div>
      <form class="source-form" id="source-form" autocomplete="off">
        <input id="rtsp-url" type="text" inputmode="url" spellcheck="false"
               placeholder="rtsp://admin:admin123@192.168.1.108:554/cam/realmonitor?channel=1&subtype=0" aria-label="Link RTSP mới">
        <button id="apply-source" type="submit">Đổi link</button>
      </form>
      <p class="hint source-msg" id="source-msg">Dán link RTSP mới rồi bấm Đổi link, không cần khởi động lại app.</p>
    </section>

    <section class="card">
      <div class="card-head"><h2>Đếm theo lớp</h2></div>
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
  <span>API: <code>/api/stats</code> · <code>/stream.mjpg</code> · <a href="/view" target="_blank" rel="noopener">xem stream thô</a> · <code>POST /api/reset</code> · <code>POST /api/source</code> · <code>/api/models</code> · <code>/api/devices</code> · <code>/api/machine</code> · <code>/api/config</code></span>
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
  let lastClassesSig = '';
  let lastOk = false;
  let lastRtspUrl = null;
  let sourceBusy = false;
  let rawCountedTotal = 0;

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
    const pred = byClass || {};
    const gtMap = window.__gtByClass || {};
    const allKeys = Array.from(new Set(Object.keys(pred).concat(Object.keys(gtMap))));
    const entries = allKeys.map(function (k) {
      return [k, Number(pred[k] || 0), Number(gtMap[k] || 0)];
    }).sort(function (a, b) {
      return (b[2] - a[2]) || (b[1] - a[1]) || a[0].localeCompare(b[0]);
    });

    const total = Object.values(pred).reduce((sum, v) => sum + Number(v || 0), 0);
    const hasGt = Object.values(gtMap).some((v) => Number(v || 0) > 0);
    const sig = entries.map((e) => e[0] + ':' + e[1] + ':' + e[2]).join('|') + '|' + (hasGt ? '1' : '0');
    if (sig === lastClassesSig) {
      return;
    }
    lastClassesSig = sig;
    $('by-class-total').textContent = fmt(entries.filter((e) => e[1] > 0).length);

    if (!entries.length) {
      list.innerHTML = '<p class="empty">Chưa có sản phẩm nào đi qua vạch đếm.</p>';
      return;
    }

    const max = Math.max(1, ...entries.map((e) => Math.max(e[1], e[2])));
    list.replaceChildren(...entries.map(function (entry) {
      const clsName = entry[0], counted = entry[1], expected = entry[2];
      const row = document.createElement('div');
      row.className = 'class-row';

      let tone = '';
      if (hasGt && expected > 0) {
        const relErr = Math.abs(counted - expected) / expected;
        tone = relErr <= 0.15 ? 'ok' : (relErr <= 0.35 ? 'warn' : 'bad');
      }

      const top = document.createElement('div');
      top.className = 'class-top';
      const name = document.createElement('span');
      name.className = 'class-name';
      name.textContent = clsName;
      const count = document.createElement('span');
      count.className = 'class-count' + (tone ? ' ' + tone : '');
      if (hasGt) {
        const diff = counted - expected;
        const diffTxt = diff === 0 ? '✓' : (diff > 0 ? '+' + diff : String(diff));
        count.textContent = fmt(counted) + ' / ' + fmt(expected) + ' (' + diffTxt + ')';
      } else {
        count.textContent = fmt(counted) + ' (' + Math.round(counted * 100 / Math.max(1, total)) + '%)';
      }
      top.append(name, count);

      const bar = document.createElement('div');
      bar.className = 'bar';
      const fill = document.createElement('i');
      if (tone) fill.className = tone;
      const pct = hasGt && expected > 0
        ? Math.min(100, Math.round(counted * 100 / expected))
        : Math.round(counted * 100 / max);
      fill.style.width = Math.max(counted > 0 ? 4 : 0, pct) + '%';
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

    const key = events[0].time + '|' + events[0].trackId + '|' + events[0].total + '|' + events.length;
    if (key === lastEventKey) {
      return;
    }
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
    const isDualVideo = s.mode === 'video';
    const isBottleMode = s.mode === 'bottle';
    const isLoopMode = isDualVideo || isBottleMode;
    liveBadge.classList.toggle('offline', !camOnline);
    liveBadge.textContent = camOnline ? (isBottleMode ? 'SYNC · BOTTLE' : (isDualVideo ? 'SYNC · CAM 1' : 'LIVE · CAM 1')) : 'OFFLINE';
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

    // Đồng bộ thiết bị suy luận (CPU / VGA / iGPU) nếu đổi từ client khác.
    if (!deviceBusy && s.deviceId && s.deviceId !== '-') {
      if (currentDeviceId !== s.deviceId || currentDeviceProvider !== (s.deviceProvider || '')) {
        currentDeviceId = s.deviceId;
        currentDeviceProvider = s.deviceProvider || '';
        renderDevices();
      }
      deviceActive.textContent = (s.deviceProvider && s.deviceProvider !== '-')
        ? s.deviceProvider
        : s.deviceId.toUpperCase();
    }
    $('meta-fps').textContent = (s.fps || 0).toFixed(1);
    $('meta-frames').textContent = fmt(s.frames);
    $('meta-uptime').textContent = hms(s.uptimeSeconds);

    if (s.mode && !modeBusy && typeof applyModeUi === 'function') {
      applyModeUi(s.mode, false);
    }
    if (typeof bmRealTimeChk !== 'undefined' && bmRealTimeChk && typeof s.realTimePacing === 'boolean' && !batchWasRunning && isLoopMode) {
      bmRealTimeChk.checked = s.realTimePacing;
    }

    const displayTotal = isDualVideo ? (s.fusionTotal || 0) : (s.total || 0);
    rawCountedTotal = displayTotal;
    $('total').textContent = fmt(displayTotal);
    $('fps').textContent = (s.fps || 0).toFixed(1);
    $('detections').textContent = fmt(s.detections);
    $('active').textContent = fmt((s.activeTracks || 0) + (isDualVideo ? (s.cam2ActiveTracks || 0) : 0));

    const dualTag = $('dualCountsTag');
    if (dualTag) dualTag.style.display = isDualVideo ? 'inline-flex' : 'none';
    const pacingTag = $('pacingTag');
    if (pacingTag) pacingTag.style.display = isLoopMode ? 'inline-flex' : 'none';
    const avgInfer = Number(s.avgInferMs || 0);
    if ($('skipPctVal')) $('skipPctVal').textContent = (Number(s.skipPct || 0)).toFixed(1) + '%';
    if ($('inferMsVal')) $('inferMsVal').textContent = avgInfer.toFixed(0) + 'ms';
    if ($('inferFpsVal')) $('inferFpsVal').textContent = avgInfer > 0.5 ? (1000 / avgInfer).toFixed(1) : '–';
    if ($('cam1CountVal')) $('cam1CountVal').textContent = fmt(s.cam1Total || 0);
    if ($('cam2CountVal')) $('cam2CountVal').textContent = fmt(s.cam2Total || 0);
    if ($('fusionCountVal')) $('fusionCountVal').textContent = fmt(s.fusionTotal || 0);
    if ($('totalIdsVal')) $('totalIdsVal').textContent = fmt((s.cam1Ids || 0) + (s.cam2Ids || 0));

    // Đồng bộ Ground Truth & tiến độ vòng lặp ngay từ /api/stats (tránh gọi thêm /api/ground-truth trùng lặp).
    if (isLoopMode) {
      latestGt = Number(s.groundTruth || 0);
      window.__gtByClass = s.groundTruthByClass || {};
      if (gtEl) gtEl.textContent = fmt(latestGt);
      if (gtClustersEl) gtClustersEl.textContent = fmt(s.groundTruthClusters || 0);
      if (s.totalFrames > 0) {
        if (frameIdxVal) frameIdxVal.textContent = fmt((s.frameIdx || 0) % s.totalFrames);
        if (totalFramesVal) totalFramesVal.textContent = fmt(s.totalFrames);
        if (loopCountVal) loopCountVal.textContent = fmt(s.loopCount || 1);
        if (simTimeVal) simTimeVal.textContent = Number(s.simTimeSec || 0).toFixed(1) + 's';
      }
      updateAccuracyBadge(rawCountedTotal, latestGt);
    }

    const classSource = isDualVideo && s.fusionByClass && Object.keys(s.fusionByClass).length > 0
      ? s.fusionByClass
      : s.byClass;
    renderClasses(classSource);
    renderEvents(s.recent);

    if (displayTotal !== lastTotal) {
      lastTotal = displayTotal;
      const totalEl = $('total');
      if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
        totalEl.animate(
          [{ transform: 'scale(1)' }, { transform: 'scale(1.06)' }, { transform: 'scale(1)' }],
          { duration: 260, easing: 'ease-out' }
        );
      }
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
        renderBenchmarkModelChecks(models);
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

  // --- Chọn động cơ suy luận (CPU / VGA / iGPU): tự dò phần cứng & đổi live ---
  const deviceGrid = $('device-grid');
  const deviceMsg = $('device-msg');
  const deviceActive = $('device-active');
  let devices = [];
  let currentDeviceId = '';
  let currentDeviceProvider = '';
  let deviceBusy = false;
  let devicesLoaded = false;

  function setDeviceMsg(text, kind) {
    if (!deviceMsg) return;
    deviceMsg.textContent = text;
    deviceMsg.className = 'hint source-msg cfg-msg' + (kind ? ' ' + kind : '');
  }

  function renderDevices() {
    if (!deviceGrid) return;
    if (!devices.length) {
      deviceGrid.innerHTML = '<p class="empty">Không đọc được danh sách thiết bị.</p>';
      return;
    }

    deviceGrid.replaceChildren(...devices.map(function (d) {
      const isActive = currentDeviceId && d.id.toLowerCase() === currentDeviceId.toLowerCase();
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'device-btn ' + (d.available ? (isActive ? 'active' : 'ready') : 'unavailable');
      btn.disabled = !d.available || deviceBusy || batchWasRunning;
      btn.title = d.available
        ? (isActive ? 'Đang chạy trên ' + d.name : 'Nhấn để chuyển sang ' + d.label + ' · ' + d.name)
        : (d.unavailableReason || 'Không khả dụng trên máy này');

      const top = document.createElement('div');
      top.className = 'device-btn-top';
      const title = document.createElement('span');
      title.className = 'device-btn-title';
      const dot = document.createElement('span');
      dot.className = 'device-dot';
      const lbl = document.createElement('span');
      lbl.textContent = d.label;
      title.append(dot, lbl);

      const st = document.createElement('span');
      st.className = 'device-state';
      st.textContent = !d.available ? 'Không có' : (isActive ? 'Đang chạy' : 'Sẵn sàng');
      top.append(title, st);

      const name = document.createElement('div');
      name.className = 'device-name';
      name.textContent = d.name;

      const sub = document.createElement('div');
      sub.className = 'device-sub';
      sub.textContent = d.available
        ? (isActive && currentDeviceProvider ? currentDeviceProvider + (d.detail ? ' · ' + d.detail.split('·')[0].trim() : '') : (d.detail || ''))
        : (d.unavailableReason || 'Không phát hiện trên máy này.');

      btn.append(top, name, sub);
      if (d.available) {
        btn.addEventListener('click', function () {
          switchDevice(d);
        });
      }
      return btn;
    }));
  }

  async function loadDevices() {
    try {
      const res = await fetch('/api/devices', { cache: 'no-store' });
      if (!res.ok) return;
      const data = await res.json();
      devices = data.devices || [];
      if (!deviceBusy && data.current) {
        currentDeviceId = data.current;
      }
      if (!deviceBusy && data.provider) {
        currentDeviceProvider = data.provider;
      }
      if (deviceActive) {
        deviceActive.textContent = currentDeviceProvider || (currentDeviceId ? currentDeviceId.toUpperCase() : '–');
      }
      renderDevices();
      devicesLoaded = true;
    } catch (err) {
      // Thử lại ở lần đồng bộ sau.
    }
  }

  async function switchDevice(target) {
    if (deviceBusy || !target || !target.available) return;
    if (currentDeviceId && target.id.toLowerCase() === currentDeviceId.toLowerCase()) return;

    deviceBusy = true;
    renderDevices();
    setDeviceMsg('Đang nạp lại model trên ' + target.label + ' (' + target.name + ')…', '');
    try {
      const res = await fetch('/api/devices', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ id: target.id })
      });
      let data = {};
      try { data = await res.json(); } catch (err) { data = {}; }
      if (!res.ok || !data.ok) {
        throw new Error(data.error || ('HTTP ' + res.status));
      }

      currentDeviceId = data.id || target.id;
      currentDeviceProvider = data.provider || '';
      if (deviceActive) {
        deviceActive.textContent = currentDeviceProvider || currentDeviceId.toUpperCase();
      }
      if (data.fellBackToCpu) {
        setDeviceMsg(data.warning || ('Đã chuyển về CPU (' + currentDeviceProvider + ').'), 'err');
      } else {
        setDeviceMsg('Đã chuyển sang ' + target.label + ' · ' + (data.provider || target.name) + '.', 'ok');
      }
      await refresh();
    } catch (err) {
      setDeviceMsg(err && err.message ? err.message : 'Không thể đổi thiết bị.', 'err');
    } finally {
      deviceBusy = false;
      renderDevices();
    }
  }

  // --- Kiểm tra trạng thái máy (CPU/RAM/GPU/backend) + gợi ý tối ưu ---
  const machineBtn = $('machine-check-btn');
  const machineSummary = $('machine-summary');
  const machineReport = $('machine-report');
  if (machineBtn) {
    machineBtn.addEventListener('click', async function () {
      machineBtn.disabled = true;
      if (machineSummary) machineSummary.textContent = 'Đang kiểm tra máy…';
      try {
        const res = await fetch('/api/machine', { cache: 'no-store' });
        let data = {};
        try { data = await res.json(); } catch (err) { data = {}; }
        if (!res.ok || !data.ok || !data.machine) {
          throw new Error(data.error || ('HTTP ' + res.status));
        }
        const m = data.machine;
        const inf = m.inference || {};
        const gb = m.totalMemoryBytes ? (m.totalMemoryBytes / 1073741824).toFixed(1) + ' GB' : '—';
        const lines = [];
        lines.push('Hệ điều hành: ' + (m.os || '—'));
        lines.push('CPU: ' + (m.cpuName || '—') + ' (' + m.logicalCores + ' luồng logic)');
        lines.push('RAM: ' + gb + ' · Backend: ' + (m.backend || '—'));
        lines.push('Thiết bị:');
        (m.devices || []).forEach(function (d) {
          const st = d.available ? ('sẵn sàng · ' + (d.detail || '')) : ('không khả dụng · ' + (d.unavailableReason || ''));
          lines.push('  - ' + d.label + ' (' + d.id + '): ' + d.name + ' — ' + st);
        });
        lines.push('Cấu hình suy luận: Device=' + (inf.device || '(trống → cpu)') +
          ' · IntraOpThreads=' + inf.intraOpThreads + '/' + inf.logicalCores + ' (' + inf.threadSource + ')' +
          ' · Graph=' + inf.graphOptimization);
        if (m.activeDeviceId) {
          lines.push('Đang chạy: ' + m.activeDeviceId + ' · ' + (m.activeProvider || '—'));
        }
        if ((m.recommendations || []).length) {
          lines.push('Gợi ý:');
          m.recommendations.forEach(function (tip) { lines.push('  - ' + tip); });
        }
        if (machineReport) {
          machineReport.textContent = lines.join('\n');
          machineReport.style.display = 'block';
        }
        if (machineSummary) machineSummary.textContent = (m.backend || '') + ' · ' + m.logicalCores + ' luồng · ' + gb;
        setDeviceMsg('Đã kiểm tra máy. Chạy app với --probe để đo nhanh từng thiết bị/số luồng.', 'ok');
      } catch (err) {
        if (machineSummary) machineSummary.textContent = '';
        setDeviceMsg(err && err.message ? err.message : 'Không kiểm tra được trạng thái máy.', 'err');
      } finally {
        machineBtn.disabled = false;
      }
    });
  }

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
      lastClassesSig = '';
      window.__gtByClass = {};
      await refresh();
      await refreshGroundTruth();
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

  // Polling thích ứng: giảm tần suất khi tab bị ẩn để tiết kiệm CPU trên máy công nghiệp.
  let statsTimer = null;
  function scheduleStatsPoll() {
    clearTimeout(statsTimer);
    statsTimer = setTimeout(async function () {
      await refresh();
      if (currentMode !== 'video' && currentMode !== 'bottle') {
        await refreshGroundTruth();
      }
      scheduleStatsPoll();
    }, document.hidden ? 2500 : 700);
  }
  document.addEventListener('visibilitychange', function () {
    if (!document.hidden) {
      refresh();
      pollBatchStatus();
    }
  });

  setInterval(function () {
    if (!cfgLoaded) {
      loadConfig();
    }
    if (!modelLoaded) {
      loadModels();
    }
    if (!devicesLoaded) {
      loadDevices();
    }
  }, 3000);

  setInterval(function () {
    if (img.complete && img.naturalWidth === 0) {
      reloadStream();
    }
    if (cam2Img && cam2Img.complete && cam2Img.naturalWidth === 0 && currentMode && currentMode !== 'bottle') {
      loadCam2ForMode(currentMode);
    }
  }, 4000);

  // --- 2-Cam Opposite View + Mode Toggle (Video Benchmark / RTSP Live) + Ground Truth + Benchmark ---
  const gtEl = $('gtCountVal');
  const gtClustersEl = $('gtClustersVal');
  const accEl = $('accVal');
  const bmTableBody = $('bmTableBody');
  const bmBtn = $('saveBmBtn');
  const cam2Img = $('cam2Stream');
  const cam2Badge = $('cam2-badge');
  const cam2Input = $('cam2-url');
  const cam2Form = $('cam2-form');
  const modeVideoBtn = $('modeVideoBtn');
  const modeBottleBtn = $('modeBottleBtn');
  const modeRtspBtn = $('modeRtspBtn');
  const modeMsg = $('mode-msg');
  const loopProgressTag = $('loopProgressTag');
  const frameIdxVal = $('frameIdxVal');
  const totalFramesVal = $('totalFramesVal');
  const loopCountVal = $('loopCountVal');
  const simTimeVal = $('simTimeVal');
  let latestGt = 0;
  let currentMode = null;
  let cam2RtspUrl = '';
  let modeBusy = false;

  function setModeMsg(text, kind) {
    if (!modeMsg) return;
    modeMsg.textContent = text;
    modeMsg.className = 'hint source-msg' + (kind ? ' ' + kind : '');
  }

  function loadCam2ForMode(mode) {
    if (!cam2Img) return;
    if (mode === 'video') {
      cam2Img.src = '/cam2.mjpg?t=' + Date.now();
    } else if (mode === 'bottle') {
      cam2Img.removeAttribute('src');
      cam2Img.classList.add('offline');
      if (cam2Badge) {
        cam2Badge.classList.add('offline');
        cam2Badge.textContent = '1 CAM · BOTTLE DEMO';
      }
    } else if (cam2RtspUrl) {
      cam2Img.src = '/raw.mjpg?src=' + encodeURIComponent(cam2RtspUrl) + '&t=' + Date.now();
    }
  }

  function applyModeUi(mode, forceReloadCam2) {
    const changed = currentMode !== mode;
    currentMode = mode;
    if (modeVideoBtn) modeVideoBtn.classList.toggle('active', mode === 'video');
    if (modeBottleBtn) modeBottleBtn.classList.toggle('active', mode === 'bottle');
    if (modeRtspBtn) modeRtspBtn.classList.toggle('active', mode === 'rtsp');
    if (cam2Form) cam2Form.style.display = mode === 'rtsp' ? 'flex' : 'none';
    if (loopProgressTag) loopProgressTag.style.display = (mode === 'video' || mode === 'bottle') ? 'inline-flex' : 'none';
    if ($('cam2-tag')) {
      $('cam2-tag').textContent = mode === 'bottle'
        ? 'Demo chai vuông chỉ dùng 1 cam'
        : (mode === 'video' ? 'front_line_close · YOLO + ByteTrack' : 'front_line_close · Đối diện');
    }
    if (changed || forceReloadCam2) {
      loadCam2ForMode(mode);
      if (changed) reloadStream();
    }
  }

  async function switchMode(targetMode) {
    if (modeBusy || currentMode === targetMode) return;
    modeBusy = true;
    if (modeVideoBtn) modeVideoBtn.disabled = true;
    if (modeBottleBtn) modeBottleBtn.disabled = true;
    if (modeRtspBtn) modeRtspBtn.disabled = true;
    setModeMsg(targetMode === 'video'
      ? 'Đang chuyển sang Video Benchmark đồng bộ (reset về frame 0)…'
      : (targetMode === 'bottle'
        ? 'Đang chuyển sang Demo Chai Vuông (data/bottle_conveyor.mp4)…'
        : 'Đang kết nối sang chế độ RTSP Live…'), '');
    try {
      const r = await fetch('/api/mode', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          mode: targetMode,
          realTimePacing: (targetMode === 'video' || targetMode === 'bottle') && bmRealTimeChk ? !!bmRealTimeChk.checked : undefined
        })
      });
      const d = await r.json();
      if (!r.ok || !d.ok) {
        setModeMsg(d.error || 'Không thể đổi chế độ.', 'err');
        return;
      }
      window.__gtByClass = {};
      applyModeUi(d.mode, true);
      if (d.warning) {
        setModeMsg(d.warning, 'err');
      } else {
        setModeMsg(d.mode === 'video'
          ? 'Đã bật Video Benchmark đồng bộ 2 cam (đáp án tính chính xác theo frame/loop time).'
          : (d.mode === 'bottle'
            ? 'Đã bật Demo Chai Vuông (GT từ data/bottle_video_labels.json · 11 chai/vòng).'
            : 'Đã bật chế độ RTSP Live.'), 'ok');
      }
      await refresh();
      await refreshGroundTruth();
    } catch (err) {
      setModeMsg('Lỗi kết nối khi đổi chế độ.', 'err');
    } finally {
      modeBusy = false;
      if (modeVideoBtn) modeVideoBtn.disabled = false;
      if (modeBottleBtn) modeBottleBtn.disabled = false;
      if (modeRtspBtn) modeRtspBtn.disabled = false;
    }
  }

  if (modeVideoBtn) modeVideoBtn.addEventListener('click', () => switchMode('video'));
  if (modeBottleBtn) modeBottleBtn.addEventListener('click', () => switchMode('bottle'));
  if (modeRtspBtn) modeRtspBtn.addEventListener('click', () => switchMode('rtsp'));

  if (cam2Img) {
    cam2Img.addEventListener('load', () => {
      cam2Img.classList.remove('offline');
      if (cam2Badge) {
        cam2Badge.classList.remove('offline');
        cam2Badge.textContent = currentMode === 'video' ? 'SYNC · CAM 2' : 'LIVE · CAM 2';
      }
    });
    cam2Img.addEventListener('error', () => {
      cam2Img.classList.add('offline');
      if (cam2Badge) {
        cam2Badge.classList.add('offline');
        cam2Badge.textContent = currentMode === 'bottle' ? '1 CAM · BOTTLE DEMO' : 'CAM 2 · OFFLINE';
      }
      setTimeout(() => { if (currentMode && currentMode !== 'bottle') loadCam2ForMode(currentMode); }, 2500);
    });
  }

  if (cam2Form && cam2Input) {
    cam2Form.addEventListener('submit', async (e) => {
      e.preventDefault();
      const url = cam2Input.value.trim();
      if (!url) return;
      try {
        const r = await fetch('/api/dual-cam', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ cam2Url: url })
        });
        const d = await r.json();
        if (d.ok && d.cam2Url) {
          cam2RtspUrl = d.cam2Url;
          if (currentMode === 'rtsp') loadCam2ForMode('rtsp');
        }
      } catch {}
    });
  }

  function esc(str) {
    return String(str == null ? '' : str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function renderBenchmarkModelChecks(list) {
    const box = $('bmModelsList');
    if (!box) return;
    if (!list || !list.length) {
      box.innerHTML = '';
      return;
    }
    const label = document.createElement('span');
    label.className = 'hint';
    label.textContent = 'Model trong đợt test:';
    const toggleAllBtn = document.createElement('button');
    toggleAllBtn.type = 'button';
    toggleAllBtn.className = 'ghost';
    toggleAllBtn.style.cssText = 'padding:3px 9px;font-size:11px;border-radius:999px;';
    toggleAllBtn.textContent = 'Bỏ/Chọn hết';
    toggleAllBtn.addEventListener('click', function () {
      const cbs = Array.from(box.querySelectorAll('.bm-model-cb'));
      const allChecked = cbs.every(function (cb) { return cb.checked; });
      cbs.forEach(function (cb) { if (!cb.disabled) cb.checked = !allChecked; });
    });
    const items = list.map(function (m) {
      const isGenericCoco = !m.classCount;
      const chip = document.createElement('label');
      chip.className = 'bm-chip' + (isGenericCoco ? ' coco' : '');
      chip.title = isGenericCoco
        ? 'Model nền COCO (0 lớp linh kiện xe máy). Vẫn test được tốc độ FPS/Skip hoặc bỏ tick nếu chỉ muốn chấm 11 lớp.'
        : (m.description || m.name);
      const cb = document.createElement('input');
      cb.type = 'checkbox';
      cb.value = m.id;
      cb.checked = true;
      cb.className = 'bm-model-cb';
      const txt = document.createElement('span');
      txt.textContent = m.name + (isGenericCoco ? ' (COCO)' : '');
      chip.append(cb, txt);
      return chip;
    });
    box.replaceChildren(label, toggleAllBtn, ...items);
  }

  const bmDurationSel = $('bmDurationSel');
  const bmRealTimeChk = $('bmRealTimeChk');
  const bmAllBtn = $('bmAllBtn');
  const bmStopBtn = $('bmStopBtn');
  const bmClearBtn = $('bmClearBtn');
  const bmBatchBanner = $('bmBatchBanner');
  const bmBatchMsg = $('bmBatchMsg');
  const bmBatchMeta = $('bmBatchMeta');
  const bmBatchBar = $('bmBatchBar');
  const bmFileHint = $('bmFileHint');
  let expandedBmIdx = -1;
  let lastBmList = [];
  let batchWasRunning = false;

  if (bmRealTimeChk) {
    bmRealTimeChk.addEventListener('change', async () => {
      if ((currentMode !== 'video' && currentMode !== 'bottle') || modeBusy) return;
      try {
        const r = await fetch('/api/mode', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ mode: currentMode, realTimePacing: bmRealTimeChk.checked })
        });
        const d = await r.json();
        if (r.ok && d.ok) {
          setModeMsg(d.realTimePacing
            ? 'Đã bật tốc độ dây chuyền thật (tự skip frame khi model nặng).'
            : 'Đã chuyển sang chế độ tuần tự (không skip frame, chạy chậm theo model).', 'ok');
          await refresh();
        }
      } catch {}
    });
  }

  async function refreshMode() {
    try {
      const r = await fetch('/api/mode', { cache: 'no-store' });
      if (!r.ok) return;
      const d = await r.json();
      if (d.mode && !modeBusy) applyModeUi(d.mode, false);
      if (bmRealTimeChk && typeof d.realTimePacing === 'boolean' && !batchWasRunning && (d.mode === 'video' || d.mode === 'bottle')) {
        bmRealTimeChk.checked = d.realTimePacing;
      }
      if (modeVideoBtn && d.dualVideoAvailable === false) {
        modeVideoBtn.title = 'Chưa tìm thấy cặp video đồng bộ cam1/cam2 trong data/';
      }
      if (modeBottleBtn && d.bottleVideoAvailable === false) {
        modeBottleBtn.title = 'Chưa tìm thấy file data/bottle_conveyor.mp4';
      }
    } catch {}
  }

  function updateAccuracyBadge(counted, gt) {
    if (!accEl) return;
    if (gt > 0) {
      const acc = Math.max(0, 1 - Math.abs(counted - gt) / gt) * 100;
      const diff = counted - gt;
      const diffTxt = diff === 0 ? '✓' : (diff > 0 ? '+' + diff : String(diff));
      accEl.textContent = acc.toFixed(1) + '% (' + diffTxt + ')';
      accEl.dataset.tone = diff === 0 ? 'ok' : (acc >= 95 ? 'warn' : 'bad');
    } else {
      accEl.textContent = '–';
      accEl.dataset.tone = 'ok';
    }
  }

  async function refreshGroundTruth() {
    try {
      const r = await fetch('/api/ground-truth', { cache: 'no-store' });
      const d = await r.json();
      latestGt = d.groundTruth || 0;
      window.__gtByClass = d.byClass || {};
      if (gtEl) gtEl.textContent = fmt(latestGt);
      if (gtClustersEl) gtClustersEl.textContent = fmt(d.clusters || 0);
      if (d.totalFrames > 0) {
        if (frameIdxVal) frameIdxVal.textContent = fmt((d.frameIdx || 0) % d.totalFrames);
        if (totalFramesVal) totalFramesVal.textContent = fmt(d.totalFrames);
        if (loopCountVal) loopCountVal.textContent = fmt(d.loopCount || 1);
        if (simTimeVal) simTimeVal.textContent = Number(d.simTimeSec || 0).toFixed(1) + 's';
      }
      updateAccuracyBadge(rawCountedTotal, latestGt);
    } catch {}
  }

  function findBestRecordIndex(list) {
    let bestIdx = -1;
    let bestKey = null;
    for (let i = 0; i < list.length; i++) {
      const b = list[i];
      if ((b.status || 'ok') !== 'ok' || !(b.groundTruth > 0)) continue;
      const key = [Number(b.perClassAccuracyPct || 0), Number(b.accuracyPct || 0), Number(b.fps || 0)];
      if (!bestKey || key[0] > bestKey[0] || (key[0] === bestKey[0] && key[1] > bestKey[1]) || (key[0] === bestKey[0] && key[1] === bestKey[1] && key[2] > bestKey[2])) {
        bestKey = key;
        bestIdx = i;
      }
    }
    return bestIdx;
  }

  function renderClassBreakdownHtml(b) {
    const gtMap = b.groundTruthByClass || {};
    const fMap = b.fusionByClass || {};
    const c1Map = b.cam1ByClass || {};
    const c2Map = b.cam2ByClass || {};
    const keys = Array.from(new Set([].concat(Object.keys(gtMap), Object.keys(fMap), Object.keys(c1Map), Object.keys(c2Map)))).sort();
    if (!keys.length) {
      return '<span class="hint">Bản ghi này chưa có chi tiết theo từng lớp.</span>';
    }
    return '<div class="bm-detail-grid">' + keys.map(function (k) {
      const gt = Number(gtMap[k] || 0);
      const fu = Number(fMap[k] || 0);
      const c1 = Number(c1Map[k] || 0);
      const c2 = Number(c2Map[k] || 0);
      const diff = fu - gt;
      const rel = gt > 0 ? Math.abs(diff) / gt : 1;
      const cls = gt === 0 ? '' : (rel <= 0.15 ? 'ok' : (rel <= 0.35 ? 'warn' : 'bad'));
      const diffTxt = gt === 0 ? String(fu) : (diff === 0 ? '✓' : (diff > 0 ? '+' + diff : String(diff)));
      return `<div class="bm-detail-item"><span class="bm-detail-name" title="${esc(k)}">${esc(k)}</span><span class="bm-detail-nums"><span class="hint">${c1}/${c2}</span> · <strong>${fu}</strong>/${gt} <span class="diff ${cls}">(${diffTxt})</span></span></div>`;
    }).join('') + '</div>';
  }

  function renderBenchmarks(list) {
    lastBmList = list || [];
    if (!bmTableBody) return;
    if (!lastBmList.length) {
      bmTableBody.innerHTML = '<tr><td colspan="13" class="empty">Chưa có dữ liệu benchmark.</td></tr>';
      return;
    }

    const bestIdx = findBestRecordIndex(lastBmList);
    const slice = lastBmList.slice(0, 30);
    const rows = [];
    for (let i = 0; i < slice.length; i++) {
      const b = slice[i];
      const isBest = i === bestIdx;
      const isErr = b.status === 'error';
      const devRaw = String(b.device || '').toLowerCase();
      const devCls = devRaw.startsWith('vga') ? 'vga' : (devRaw.startsWith('igpu') ? 'igpu' : 'cpu');
      const devLabel = devRaw ? devRaw.toUpperCase() : '–';
      const devTitle = b.provider ? (devLabel + ' · ' + b.provider) : devLabel;
      const c12 = (b.cam1Count || b.cam2Count) ? `${b.cam1Count || 0} / ${b.cam2Count || 0}` : '–';
      const accPair = isErr ? 'Lỗi' : (b.perClassAccuracyPct ? `${b.accuracyPct}% / ${b.perClassAccuracyPct}%` : `${b.accuracyPct}%`);
      const inferTxt = b.avgInferMs ? `${Number(b.avgInferMs).toFixed(0)}ms` : '–';
      const skipTxt = (b.processedFrames || b.skippedFrames) ? `${Number(b.skipPct || 0).toFixed(1)}%` : '–';
      const durTxt = b.durationSec ? `${Number(b.durationSec).toFixed(0)}s` : '–';
      const badge = isBest ? '<span class="bm-best-badge">★ Tốt nhất</span>' : '';
      rows.push(`<tr class="bm-row${isBest ? ' best' : ''}" data-bm-idx="${i}">` +
        `<td class="bm-model">${badge}${esc(b.modelName)}</td>` +
        `<td><span class="bm-dev-badge ${devCls}" title="${esc(devTitle)}">${esc(devLabel)}</span></td>` +
        `<td class="num">${esc(b.fps)}</td>` +
        `<td class="num">${inferTxt}</td>` +
        `<td class="num${Number(b.skipPct || 0) >= 50 ? ' warn' : ''}">${skipTxt}</td>` +
        `<td class="num">${c12}</td>` +
        `<td class="num strong">${esc(b.counted)}</td>` +
        `<td class="num">${esc(b.groundTruth)}</td>` +
        `<td class="num ${isErr ? 'bad' : 'ok'}">${accPair}</td>` +
        `<td class="num muted">${b.totalTrackIds || '–'}</td>` +
        `<td class="num muted">${durTxt}</td>` +
        `<td class="bm-note" title="${esc(b.notes || '')}">${esc(b.notes || '–')}</td>` +
        `<td class="num muted">${new Date(b.timestamp).toLocaleTimeString('vi-VN')}</td>` +
        `</tr>`);
      if (expandedBmIdx === i) {
        rows.push(`<tr class="bm-detail"><td colspan="13">${renderClassBreakdownHtml(b)}</td></tr>`);
      }
    }
    bmTableBody.innerHTML = rows.join('');
  }

  // Event delegation một lần thay vì gắn lại listener mỗi lần render bảng benchmark.
  if (bmTableBody) {
    bmTableBody.addEventListener('click', function (ev) {
      const tr = ev.target.closest('tr.bm-row');
      if (!tr) return;
      const idx = parseInt(tr.getAttribute('data-bm-idx'), 10);
      expandedBmIdx = expandedBmIdx === idx ? -1 : idx;
      renderBenchmarks(lastBmList);
    });
  }

  async function loadBenchmarks() {
    try {
      const r = await fetch('/api/benchmarks', { cache: 'no-store' });
      const list = await r.json();
      renderBenchmarks(list);
    } catch {}
  }

  async function pollBatchStatus() {
    try {
      const r = await fetch('/api/benchmark/status', { cache: 'no-store' });
      if (!r.ok) return;
      const st = await r.json();
      if (bmFileHint && st.benchmarksFilePath) {
        bmFileHint.textContent = 'Nhấn vào 1 dòng để xem chi tiết từng lớp so với GT · File lưu: ' + st.benchmarksFilePath;
      }

      const running = !!st.running;
      if (bmAllBtn) bmAllBtn.disabled = running;
      if (bmDurationSel) bmDurationSel.disabled = running;
      if (bmRealTimeChk) bmRealTimeChk.disabled = running;
      if (bmStopBtn) bmStopBtn.style.display = running ? 'inline-block' : 'none';
      document.querySelectorAll('.bm-model-cb').forEach(function (cb) { cb.disabled = running; });

      if (bmBatchBanner) {
        const show = running || st.phase === 'done' || st.phase === 'stopped' || st.phase === 'error';
        bmBatchBanner.style.display = show ? 'flex' : 'none';
        bmBatchBanner.className = 'bm-banner' + (st.phase === 'done' ? ' done' : (st.phase === 'error' ? ' err' : ''));
        if (bmBatchMsg) bmBatchMsg.textContent = st.message || '';
        if (bmBatchBar) bmBatchBar.style.width = (st.overallProgressPct || 0) + '%';
        if (bmBatchMeta) {
          if (running && st.phase === 'running') {
            bmBatchMeta.textContent = `${st.currentIndex}/${st.totalModels} · ${Number(st.elapsedSec || 0).toFixed(0)}/${Number(st.durationSec || 0).toFixed(0)}s (còn ${Number(st.remainingSec || 0).toFixed(0)}s) · ${Number(st.currentFps || 0).toFixed(1)} FPS · skip ${Number(st.skipPct || 0).toFixed(1)}% · ${Number(st.avgInferMs || 0).toFixed(0)}ms`;
          } else if (st.phase === 'done' || st.phase === 'stopped') {
            bmBatchMeta.textContent = `${(st.results || []).length}/${st.totalModels || 0} model · ${Number(st.overallProgressPct || 0).toFixed(0)}%`;
          } else {
            bmBatchMeta.textContent = '';
          }
        }
      }

      if (batchWasRunning && !running) {
        await loadBenchmarks();
        await loadModels();
        renderDevices();
      } else if (running && st.results && st.results.length > 0 && (st.results.length !== window.__lastBatchResultCount)) {
        window.__lastBatchResultCount = st.results.length;
        await loadBenchmarks();
      }
      if (!running) {
        window.__lastBatchResultCount = 0;
      }
      const changedRun = batchWasRunning !== running;
      batchWasRunning = running;
      if (changedRun) renderDevices();
    } catch {}
  }

  if (bmAllBtn) {
    bmAllBtn.addEventListener('click', async () => {
      const checkedIds = Array.from(document.querySelectorAll('.bm-model-cb:checked')).map(cb => cb.value);
      if (!checkedIds.length) {
        setModeMsg('Chọn ít nhất 1 model để chạy Benchmark All.', 'err');
        return;
      }
      const durationSec = bmDurationSel ? Number(bmDurationSel.value) || 120 : 120;
      const realTimePacing = bmRealTimeChk ? !!bmRealTimeChk.checked : true;
      const estMin = Math.ceil((checkedIds.length * durationSec) / 60);
      if (!confirm(`Chạy Benchmark tuần tự ${checkedIds.length} model (${durationSec}s dây chuyền/model, ước tính ~${estMin} phút, ${realTimePacing ? 'tự skip frame theo tốc độ dây chuyền thật' : 'không skip frame'})?\n\nHệ thống sẽ tự chuyển sang Video Benchmark, lưu từng model vào benchmarks.json và báo model tốt nhất.`)) {
        return;
      }

      bmAllBtn.disabled = true;
      expandedBmIdx = -1;
      try {
        const r = await fetch('/api/benchmark/all', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            durationSec: durationSec,
            realTimePacing: realTimePacing,
            modelIds: checkedIds,
            restoreOriginal: true
          })
        });
        const d = await r.json();
        if (!r.ok || !d.ok) {
          setModeMsg(d.error || 'Không thể bắt đầu Benchmark All.', 'err');
          bmAllBtn.disabled = false;
          return;
        }
        setModeMsg('Đã bắt đầu Benchmark All. Bạn có thể theo dõi tiến độ ngay bên dưới.', 'ok');
        await pollBatchStatus();
      } catch {
        setModeMsg('Lỗi kết nối khi bắt đầu Benchmark All.', 'err');
        bmAllBtn.disabled = false;
      }
    });
  }

  if (bmStopBtn) {
    bmStopBtn.addEventListener('click', async () => {
      if (!confirm('Dừng đợt Benchmark All? Kết quả các model đã xong vẫn được giữ lại.')) return;
      bmStopBtn.disabled = true;
      try {
        await fetch('/api/benchmark/stop', { method: 'POST' });
        await pollBatchStatus();
      } finally {
        bmStopBtn.disabled = false;
      }
    });
  }

  if (bmClearBtn) {
    bmClearBtn.addEventListener('click', async () => {
      if (!confirm('Xóa toàn bộ lịch sử benchmark đã lưu?')) return;
      bmClearBtn.disabled = true;
      try {
        await fetch('/api/benchmarks/clear', { method: 'POST' });
        expandedBmIdx = -1;
        await loadBenchmarks();
      } finally {
        bmClearBtn.disabled = false;
      }
    });
  }

  if (bmBtn) {
    bmBtn.addEventListener('click', async () => {
      bmBtn.disabled = true;
      try {
        await fetch('/api/benchmark', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ groundTruth: latestGt })
        });
        await loadBenchmarks();
      } finally {
        bmBtn.disabled = false;
      }
    });
  }

  fetch('/api/dual-cam', { cache: 'no-store' }).then(r => r.json()).then(d => {
    cam2RtspUrl = d.cam2Url || '';
    if (cam2Input && cam2RtspUrl) cam2Input.value = cam2RtspUrl;
  }).catch(() => {}).finally(() => {
    refreshMode();
    refreshGroundTruth();
    pollBatchStatus();
  });

  let batchTimer = null;
  function scheduleBatchPoll() {
    clearTimeout(batchTimer);
    batchTimer = setTimeout(async function () {
      await pollBatchStatus();
      scheduleBatchPoll();
    }, batchWasRunning ? 1000 : (document.hidden ? 6000 : 3500));
  }
  scheduleBatchPoll();
  loadBenchmarks();
  loadConfig();
  loadModels();
  loadDevices();
  refresh();
  scheduleStatsPoll();
})();
</script>
</body>
</html>
""";
}

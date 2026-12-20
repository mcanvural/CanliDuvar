// Canlı Duvar: her sayfaya yüklenmeden önce eklenir.
//  - requestAnimationFrame'i FPS sınırına göre kısar (165 Hz ekranda boşuna 165 kare çizilmesin)
//  - "pause"/"resume" mesajlarıyla video, CSS animasyonları ve rAF döngülerini dondurur
//  - hız ve karartma ayarlarını uygular
//  - müziğe tepki veren duvar kâğıtlarına ses spektrumu iletir (__cd.onAudio ya da window.livelyAudioListener ile)
(function () {
  if (window.__cd) return;
  var cfg = window.__cdConfig || { fps: 30, scale: 0.75 };
  var speed = cfg.speed > 0 ? cfg.speed : 1;
  var interval = cfg.fps > 0 ? 1000 / cfg.fps : 0;
  var nativeRaf = window.requestAnimationFrame.bind(window);
  var paused = false, scheduled = false, last = 0, nextId = 1;
  var pending = new Map();

  function pump(t) {
    scheduled = false;
    if (paused) return;
    last = (t - last > interval * 2) ? t : last + interval;
    var cbs = Array.from(pending.values());
    pending.clear();
    for (var i = 0; i < cbs.length; i++) {
      try { cbs[i](t); } catch (e) { setTimeout(function () { throw e; }); }
    }
    schedule();
  }
  function schedule() {
    if (scheduled || paused || pending.size === 0) return;
    scheduled = true;
    var wait = last + interval - performance.now();
    if (wait > 4) setTimeout(function () { nativeRaf(pump); }, wait - 4);
    else nativeRaf(pump);
  }
  window.requestAnimationFrame = function (cb) {
    var id = nextId++;
    pending.set(id, cb);
    schedule();
    return id;
  };
  window.cancelAnimationFrame = function (id) { pending.delete(id); };

  var pausedMedia = new Set(), pausedAnims = [];
  function pauseAll() {
    if (paused) return;
    paused = true;
    document.querySelectorAll('video,audio').forEach(function (m) {
      if (!m.paused) { m.pause(); pausedMedia.add(m); }
    });
    try {
      pausedAnims = document.getAnimations().filter(function (a) { return a.playState === 'running'; });
      pausedAnims.forEach(function (a) { a.pause(); });
    } catch (e) { }
    window.dispatchEvent(new Event('cd-pause'));
  }
  function resumeAll() {
    if (!paused) return;
    paused = false;
    pausedMedia.forEach(function (m) { m.play().catch(function () { }); });
    pausedMedia.clear();
    pausedAnims.forEach(function (a) { try { a.play(); } catch (e) { } });
    pausedAnims = [];
    window.dispatchEvent(new Event('cd-resume'));
    schedule();
  }
  // duraklatılmışken kendiliğinden başlayan videoları da tut; hız ayarını uygula
  document.addEventListener('play', function (e) {
    var m = e.target;
    if (m && m.playbackRate !== undefined && speed !== 1) m.playbackRate = speed;
    if (paused && m && m.pause) { m.pause(); pausedMedia.add(m); }
  }, true);

  // hız (CSS animasyonları) ve karartma
  function applyLook() {
    if (speed !== 1) {
      try { document.getAnimations().forEach(function (a) { a.playbackRate = speed; }); } catch (e) { }
    }
    if (cfg.dim > 0 && document.body && !document.getElementById('__cd_dim')) {
      var d = document.createElement('div');
      d.id = '__cd_dim';
      d.style.cssText = 'position:fixed;inset:0;pointer-events:none;z-index:2147483647;background:#000;opacity:' + (cfg.dim / 100);
      document.body.appendChild(d);
    }
  }
  document.addEventListener('DOMContentLoaded', applyLook);
  window.addEventListener('load', function () { applyLook(); setTimeout(applyLook, 2000); });

  function post(o) {
    try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { }
  }

  // ---- ses spektrumu
  var audioCbs = [], wantsAudio = false;
  function requestAudio() { if (!wantsAudio) { wantsAudio = true; post({ type: 'wantsAudio' }); } }
  function onAudio(cb) { audioCbs.push(cb); requestAudio(); }
  window.addEventListener('load', function () {
    setTimeout(function () { if (typeof window.livelyAudioListener === 'function') requestAudio(); }, 500);
  });

  window.__cd = {
    config: cfg,
    speed: speed,
    get paused() { return paused; },
    pause: pauseAll,
    resume: resumeAll,
    post: post,
    onAudio: onAudio
  };
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', function (e) {
      var d = e.data;
      if (d === 'pause') pauseAll();
      else if (d === 'resume') resumeAll();
      else if (d === 'release') { if (paused) window.dispatchEvent(new Event('cd-release')); }
      else if (d && d.type === 'audio' && !paused) {
        for (var i = 0; i < audioCbs.length; i++) { try { audioCbs[i](d.data); } catch (x) { } }
        if (typeof window.livelyAudioListener === 'function') { try { window.livelyAudioListener(d.data); } catch (x) { } }
      }
    });
  }
  window.addEventListener('error', function (e) {
    post({ type: 'error', msg: String(e.message) + ' @ ' + (e.filename || '') + ':' + (e.lineno || 0) });
  });
})();

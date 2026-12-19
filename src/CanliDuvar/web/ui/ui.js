(function () {
  'use strict';
  var $ = function (s) { return document.querySelector(s); };
  var $$ = function (s) { return Array.prototype.slice.call(document.querySelectorAll(s)); };
  var host = window.chrome && window.chrome.webview;
  var state = null, kindFilter = 'all', query = '', menuItem = null;

  function send(o) { if (host) host.postMessage(o); }

  // ---------------------------------------------------------------- gezinme
  $$('.nav').forEach(function (b) {
    b.addEventListener('click', function () {
      $$('.nav').forEach(function (x) { x.classList.toggle('active', x === b); });
      $$('.page').forEach(function (p) { p.classList.toggle('active', p.id === 'page-' + b.dataset.page); });
    });
  });

  // ---------------------------------------------------------------- kütüphane
  var KIND = { video: 'Video', shader: 'Shader', web: 'Web' };
  var ICON = { video: '▶', shader: '✦', web: '◈' };

  $$('.chip').forEach(function (c) {
    c.addEventListener('click', function () {
      kindFilter = c.dataset.kind;
      $$('.chip').forEach(function (x) { x.classList.toggle('active', x === c); });
      renderGrid();
    });
  });
  $('#search').addEventListener('input', function (e) { query = e.target.value.trim().toLocaleLowerCase('tr'); renderGrid(); });
  $('#addBtn').addEventListener('click', function () { send({ cmd: 'add' }); });

  function renderGrid() {
    if (!state) return;
    var grid = $('#grid');
    var items = state.library.filter(function (i) {
      return (kindFilter === 'all' || i.kind === kindFilter) &&
        (!query || i.title.toLocaleLowerCase('tr').indexOf(query) >= 0);
    });
    $('#empty').hidden = state.library.length > 0;
    $('#libCount').textContent = state.library.length + ' duvar kâğıdı';
    grid.innerHTML = '';
    items.forEach(function (it) {
      var tile = document.createElement('div');
      tile.className = 'tile' + (it.current ? ' current' : '');
      var thumb = document.createElement('div');
      thumb.className = 'thumb';
      if (it.thumb) thumb.style.backgroundImage = 'url("' + it.thumb + '")';
      else if (it.kind === 'video' && it.video) {
        var v = document.createElement('video');
        v.muted = true; v.loop = true; v.preload = 'metadata'; v.playsInline = true;
        v.src = it.video + '#t=1';
        thumb.appendChild(v);
      } else {
        var ph = document.createElement('div'); ph.className = 'ph'; ph.textContent = ICON[it.kind] || '◈';
        thumb.appendChild(ph);
      }
      // video kartlarında üstüne gelince oynat
      if (it.kind === 'video' && it.video) {
        var hv = null;
        tile.addEventListener('mouseenter', function () {
          hv = thumb.querySelector('video');
          if (!hv) { hv = document.createElement('video'); hv.muted = true; hv.loop = true; hv.playsInline = true; hv.src = it.video; thumb.insertBefore(hv, thumb.firstChild); }
          hv.play().catch(function () { });
        });
        tile.addEventListener('mouseleave', function () { if (hv) hv.pause(); });
      }
      var badge = document.createElement('span'); badge.className = 'badge'; badge.textContent = KIND[it.kind] || it.kind;
      thumb.appendChild(badge);
      if (it.current) { var a = document.createElement('span'); a.className = 'active-tag'; a.textContent = 'Aktif'; thumb.appendChild(a); }
      if (it.inRotation) { var r = document.createElement('span'); r.className = 'rot-tag'; r.title = 'Döngü listesinde'; r.textContent = '⟳'; thumb.appendChild(r); }
      var ap = document.createElement('div'); ap.className = 'apply'; ap.innerHTML = '<span>Uygula</span>'; thumb.appendChild(ap);

      var meta = document.createElement('div'); meta.className = 'meta';
      var name = document.createElement('div'); name.className = 'name'; name.textContent = it.title; name.title = it.title;
      var more = document.createElement('button'); more.className = 'more'; more.title = 'Diğer';
      more.innerHTML = '<svg viewBox="0 0 24 24"><path d="M6 10.5a1.5 1.5 0 1 1 0 3 1.5 1.5 0 0 1 0-3zm6 0a1.5 1.5 0 1 1 0 3 1.5 1.5 0 0 1 0-3zm6 0a1.5 1.5 0 1 1 0 3 1.5 1.5 0 0 1 0-3z"/></svg>';
      more.addEventListener('click', function (e) { e.stopPropagation(); openMenu(it, e.clientX, e.clientY); });
      meta.appendChild(name); meta.appendChild(more);

      tile.appendChild(thumb); tile.appendChild(meta);
      tile.addEventListener('click', function () { if (!it.current) send({ cmd: 'select', id: it.id }); });
      tile.addEventListener('contextmenu', function (e) { e.preventDefault(); openMenu(it, e.clientX, e.clientY); });
      grid.appendChild(tile);
    });
  }

  function openMenu(it, x, y) {
    menuItem = it;
    $('#menuRotate').textContent = it.inRotation ? 'Döngü listesinden çıkar' : 'Döngü listesine ekle';
    var m = $('#cardMenu');
    m.hidden = false;
    var w = m.offsetWidth, h = m.offsetHeight;
    m.style.left = Math.min(x, innerWidth - w - 8) + 'px';
    m.style.top = Math.min(y, innerHeight - h - 8) + 'px';
  }
  document.addEventListener('click', function () { $('#cardMenu').hidden = true; });
  $$('#cardMenu button').forEach(function (b) {
    b.addEventListener('click', function () {
      var it = menuItem; if (!it) return;
      if (b.dataset.act === 'apply') send({ cmd: 'select', id: it.id });
      else if (b.dataset.act === 'reveal') send({ cmd: 'reveal', id: it.id });
      else if (b.dataset.act === 'rotate') send({ cmd: 'toggleRotate', id: it.id });
      else if (b.dataset.act === 'delete') confirmDelete(it);
    });
  });
  function confirmDelete(it) {
    $('#modalTitle').textContent = '“' + it.title + '” silinsin mi?';
    $('#modalText').textContent = 'Dosya geri dönüşüm kutusuna taşınır, istersen oradan geri alabilirsin.';
    $('#modal').hidden = false;
    $('#modalYes').onclick = function () { $('#modal').hidden = true; send({ cmd: 'delete', id: it.id }); };
  }
  $('#modalNo').addEventListener('click', function () { $('#modal').hidden = true; });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') { $('#modal').hidden = true; $('#cardMenu').hidden = true; } });

  // ---------------------------------------------------------------- durum / oynat
  $('#playBtn').addEventListener('click', function () { send({ cmd: 'togglePause' }); });
  $('#nextBtn').addEventListener('click', function () { send({ cmd: 'next' }); });

  function renderStatus() {
    var s = state.status, el = $('#status');
    el.classList.toggle('ok', s.playing);
    el.classList.toggle('paused', !s.playing);
    var t;
    if (s.playing) t = 'Oynatılıyor';
    else if (s.userPaused) t = 'Duraklatıldı';
    else t = 'Duraklatıldı: ' + s.reason + (s.hideable ? '. Masaüstü görününce kendiliğinden başlar.' : '');
    $('#statusText').textContent = t;
    $('#nowTitle').textContent = state.currentTitle || '—';
    $('#playBtn').innerHTML = s.userPaused
      ? '<svg viewBox="0 0 24 24"><path d="M8 5v14l11-7z"/></svg>Devam et'
      : '<svg viewBox="0 0 24 24"><path d="M7 5h4v14H7zM13 5h4v14h-4z"/></svg>Duraklat';
  }

  // ---------------------------------------------------------------- ayarlar
  $$('[data-set]').forEach(function (el) {
    var key = el.dataset.set;
    if (el.classList.contains('toggle')) {
      el.addEventListener('change', function () { send({ cmd: 'set', key: key, value: el.checked }); });
    } else if (el.classList.contains('seg')) {
      $$('[data-set="' + key + '"] button').forEach(function (b) {
        b.addEventListener('click', function () {
          var v = b.dataset.v; send({ cmd: 'set', key: key, value: /^\d+(\.\d+)?$/.test(v) ? parseFloat(v) : v });
        });
      });
    }
  });
  var volTimer = 0;
  $('#volume').addEventListener('input', function (e) {
    $('#volVal').textContent = e.target.value + '%';
    clearTimeout(volTimer);
    volTimer = setTimeout(function () { send({ cmd: 'set', key: 'videoVolume', value: parseInt(e.target.value, 10) }); }, 250);
  });
  var dimTimer = 0;
  $('#dim').addEventListener('input', function (e) {
    $('#dimVal').textContent = e.target.value + '%';
    clearTimeout(dimTimer);
    dimTimer = setTimeout(function () { send({ cmd: 'set', key: 'dim', value: parseInt(e.target.value, 10) }); }, 300);
  });
  $$('[data-time]').forEach(function (el) {
    el.addEventListener('change', function () { if (el.value) send({ cmd: 'set', key: el.dataset.time, value: el.value }); });
  });
  $$('[data-pick]').forEach(function (el) {
    el.addEventListener('change', function () { send({ cmd: 'set', key: el.dataset.pick, value: el.value }); });
  });
  $$('[data-cmd]').forEach(function (b) { b.addEventListener('click', function () { send({ cmd: b.dataset.cmd }); }); });

  function renderSettings() {
    var s = state.settings;
    $$('.toggle[data-set]').forEach(function (el) {
      var k = el.dataset.set; el.checked = k === 'startup' ? state.startup : !!s[k];
    });
    $$('.seg[data-set]').forEach(function (el) {
      var v = String(s[el.dataset.set]);
      $$('[data-set="' + el.dataset.set + '"] button').forEach(function (b) { b.classList.toggle('on', b.dataset.v === v); });
    });
    if (document.activeElement !== $('#volume')) $('#volume').value = s.videoVolume;
    if (document.activeElement !== $('#dim')) $('#dim').value = s.dim;
    $('#dimVal').textContent = s.dim + '%';
    $$('.mode-rotate').forEach(function (el) { el.hidden = s.mode !== 'rotate'; });
    $$('.mode-daynight').forEach(function (el) { el.hidden = s.mode !== 'daynight'; });
    $$('[data-time]').forEach(function (el) { if (document.activeElement !== el) el.value = s[el.dataset.time]; });
    $$('[data-pick]').forEach(function (el) {
      var key = JSON.stringify(state.library.map(function (i) { return i.id; }));
      if (el.dataset.lib !== key) {
        el.dataset.lib = key; el.innerHTML = '';
        state.library.forEach(function (i) { var o = document.createElement('option'); o.value = i.id; o.textContent = i.title; el.appendChild(o); });
      }
      if (document.activeElement !== el) el.value = s[el.dataset.pick] || '';
    });
    var rotN = state.library.filter(function (i) { return i.inRotation; }).length;
    $('#nextChange').textContent = (rotN ? rotN + ' duvar kâğıdı döngüde' : 'Döngü listesi boş: bütün duvar kâğıtları sırayla gelir') +
      (state.nextChange ? '. Sıradaki değişim: ' + state.nextChange : '') + '. Kartlardaki ⋯ menüsünden listeyi düzenleyebilirsin.';
    $('#volVal').textContent = s.videoVolume + '%';
    $('#volRow').classList.toggle('disabled', !s.videoAudio);
    $('#rootPath').textContent = state.root;
    $('#ver').textContent = 'v' + state.version;
  }

  // ---------------------------------------------------------------- sürükle-bırak
  var dragDepth = 0;
  window.addEventListener('dragenter', function (e) { e.preventDefault(); dragDepth++; $('#dropOverlay').classList.add('show'); });
  window.addEventListener('dragleave', function (e) { e.preventDefault(); if (--dragDepth <= 0) { dragDepth = 0; $('#dropOverlay').classList.remove('show'); } });
  window.addEventListener('dragover', function (e) { e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy'; });
  window.addEventListener('drop', function (e) {
    e.preventDefault();
    dragDepth = 0; $('#dropOverlay').classList.remove('show');
    var files = e.dataTransfer && e.dataTransfer.files;
    if (files && files.length && host && host.postMessageWithAdditionalObjects)
      host.postMessageWithAdditionalObjects({ cmd: 'drop' }, files);
  });

  // ---------------------------------------------------------------- toast
  var toastTimer = 0;
  function toast(text) {
    var t = $('#toast'); t.textContent = text; t.classList.add('show');
    clearTimeout(toastTimer); toastTimer = setTimeout(function () { t.classList.remove('show'); }, 3200);
  }

  // ---------------------------------------------------------------- host mesajları
  if (host) {
    host.addEventListener('message', function (e) {
      var m = e.data;
      if (m.type === 'state') {
        var libChanged = !state || JSON.stringify(state.library) !== JSON.stringify(m.library);
        state = m;
        if (libChanged) renderGrid();
        renderStatus();
        renderSettings();
      } else if (m.type === 'toast') toast(m.text);
      else if (m.type === 'page') { var b = $('.nav[data-page="' + m.page + '"]'); if (b) b.click(); }
    });
    send({ cmd: 'ready' });
  }
  document.addEventListener('contextmenu', function (e) { if (!e.target.closest('.tile')) e.preventDefault(); });
})();

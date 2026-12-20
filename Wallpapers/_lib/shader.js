// Canlı Duvar – küçük WebGL2 shader çalıştırıcısı (Shadertoy uyumlu mainImage).
// Hafiflik için: düşük çözünürlükte çizip CSS ile büyütür, FPS sınırı uygulama tarafından (inject.js) gelir.
//
// CD.run(src, { buffer: { src, scale, height, once }, uniforms }) – isteğe bağlı ön geçiş:
//   buffer.src    iChannel0 dokusuna çizilen mainImage (pahalı ama yumuşak ya da sabit kısımlar için)
//   buffer.scale  ana tuvale göre boyut (1 = aynı), buffer.height sabit satır sayısı (sadece x'e bağlı hesaplar)
//   buffer.once   true ise sadece boyut değişince çizilir
//   uniforms      { ad: function (t, oran) -> vec4 dizisi (Float32Array) } – kare başına bir kez CPU'da hesaplanır
(function () {
  var CD = window.CD = {};

  function report(msg) {
    if (window.__cd) window.__cd.post({ type: 'error', msg: msg });
    var pre = document.createElement('pre');
    pre.style.cssText = 'position:fixed;left:16px;bottom:16px;max-width:80vw;color:#f88;font:12px monospace;white-space:pre-wrap;z-index:9';
    pre.textContent = msg;
    document.body.appendChild(pre);
  }

  CD.run = function (src, opt) {
    opt = opt || {};
    var cfg = window.__cdConfig || {};
    var q = new URLSearchParams(location.search);
    var scale = (parseFloat(q.get('scale')) || cfg.scale || 0.75) * (opt.scale || 1);
    scale = Math.max(0.25, Math.min(1, scale));

    var canvas = document.createElement('canvas');
    canvas.style.cssText = 'position:fixed;inset:0;width:100vw;height:100vh;display:block';
    document.body.appendChild(canvas);
    var gl = canvas.getContext('webgl2', {
      antialias: false, depth: false, stencil: false, alpha: false,
      premultipliedAlpha: false, preserveDrawingBuffer: false, powerPreference: 'low-power'
    });
    if (!gl) { report('WebGL2 kullanılamıyor'); return; }

    var vsSrc = '#version 300 es\nin vec2 p;\nvoid main(){gl_Position=vec4(p,0.,1.);}';
    var fsSrc = '#version 300 es\nprecision highp float;\n' +
      'uniform vec3 iResolution;\nuniform float iTime;\nuniform float iTimeDelta;\nuniform int iFrame;\n' +
      'uniform vec4 iMouse;\nuniform vec4 iDate;\nuniform sampler2D iChannel0;\nout vec4 cd_FragColor;\n';
    function frag(body, alpha) {
      return fsSrc + body + '\nvoid main(){vec4 c=vec4(0.,0.,0.,1.);mainImage(c,gl_FragCoord.xy);cd_FragColor=' +
        (alpha ? 'c' : 'vec4(c.rgb,1.)') + ';}';
    }

    function sh(type, s) {
      var o = gl.createShader(type);
      gl.shaderSource(o, s);
      gl.compileShader(o);
      if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) { report('Shader hatası:\n' + gl.getShaderInfoLog(o)); return null; }
      return o;
    }
    function program(fsText) {
      var vs = sh(gl.VERTEX_SHADER, vsSrc), fs = sh(gl.FRAGMENT_SHADER, fsText);
      if (!vs || !fs) return null;
      var prog = gl.createProgram();
      gl.attachShader(prog, vs); gl.attachShader(prog, fs);
      gl.bindAttribLocation(prog, 0, 'p');
      gl.linkProgram(prog);
      if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) { report('Link hatası:\n' + gl.getProgramInfoLog(prog)); return null; }
      var o = { prog: prog, u: {} };
      ['iResolution', 'iTime', 'iTimeDelta', 'iFrame', 'iMouse', 'iDate', 'iChannel0'].concat(Object.keys(opt.uniforms || {}))
        .forEach(function (n) { o.u[n] = gl.getUniformLocation(prog, n); });
      return o;
    }
    var main = program(frag(src, false)), pre = null;
    if (!main) return;
    if (opt.buffer) {
      pre = program(frag(opt.buffer.src, true));
      if (!pre) return;
      pre.tex = gl.createTexture();
      pre.fbo = gl.createFramebuffer();
      pre.dirty = true;
      gl.bindTexture(gl.TEXTURE_2D, pre.tex);
      var filter = opt.buffer.height ? gl.NEAREST : gl.LINEAR; // satır dokuları paketli veri taşır, karıştırılamaz
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, filter);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, filter);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    }

    var buf = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);

    function resize() {
      var dpr = window.devicePixelRatio || 1;
      var w = Math.max(1, Math.round(innerWidth * dpr * scale));
      var h = Math.max(1, Math.round(innerHeight * dpr * scale));
      if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
      if (pre) {
        var bs = opt.buffer.scale || 1;
        pre.w = Math.max(1, Math.round(w * bs));
        pre.h = opt.buffer.height || Math.max(1, Math.round(h * bs));
        gl.bindTexture(gl.TEXTURE_2D, pre.tex);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, pre.w, pre.h, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
        gl.bindFramebuffer(gl.FRAMEBUFFER, pre.fbo);
        gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, pre.tex, 0);
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        pre.dirty = true;
      }
    }
    window.addEventListener('resize', resize);
    resize();

    var t = opt.timeOffset || 0, frame = 0, prev = 0;
    function draw(now) {
      var dt = prev ? Math.min((now - prev) / 1000, 0.1) : 0;
      prev = now;
      t += dt * (opt.speed || 1) * ((window.__cd && window.__cd.speed) || 1);
      if (pre && (pre.dirty || !opt.buffer.once)) {
        gl.bindTexture(gl.TEXTURE_2D, null); // çizilen doku aynı anda okunamaz
        gl.bindFramebuffer(gl.FRAMEBUFFER, pre.fbo);
        pass(pre, pre.w, pre.h, dt);
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        pre.dirty = false;
      }
      if (pre) gl.bindTexture(gl.TEXTURE_2D, pre.tex);
      pass(main, canvas.width, canvas.height, dt);
      frame++;
      requestAnimationFrame(draw);
    }
    function pass(p, w, h, dt) {
      var d = new Date(), u = p.u;
      gl.viewport(0, 0, w, h);
      gl.useProgram(p.prog);
      gl.uniform3f(u.iResolution, w, h, 1);
      gl.uniform1f(u.iTime, t);
      gl.uniform1f(u.iTimeDelta, dt);
      gl.uniform1i(u.iFrame, frame);
      gl.uniform1i(u.iChannel0, 0);
      gl.uniform4f(u.iMouse, 0, 0, 0, 0);
      gl.uniform4f(u.iDate, d.getFullYear(), d.getMonth(), d.getDate(),
        d.getHours() * 3600 + d.getMinutes() * 60 + d.getSeconds() + d.getMilliseconds() / 1000);
      for (var n in opt.uniforms || {}) if (u[n]) gl.uniform4fv(u[n], opt.uniforms[n](t, canvas.width / canvas.height));
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }
    // duraklatmadan dönünce zaman sıçramasın
    window.addEventListener('cd-resume', function () { prev = 0; });
    canvas.addEventListener('webglcontextlost', function (e) { e.preventDefault(); });
    canvas.addEventListener('webglcontextrestored', function () { location.reload(); });
    requestAnimationFrame(draw);
  };
})();

// Canlı Duvar – küçük WebGL2 shader çalıştırıcısı (Shadertoy uyumlu mainImage).
// Hafiflik için: düşük çözünürlükte çizip CSS ile büyütür, FPS sınırı uygulama tarafından (inject.js) gelir.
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
      'uniform vec4 iMouse;\nuniform vec4 iDate;\nout vec4 cd_FragColor;\n' +
      src + '\nvoid main(){vec4 c=vec4(0.,0.,0.,1.);mainImage(c,gl_FragCoord.xy);cd_FragColor=vec4(c.rgb,1.);}';

    function sh(type, s) {
      var o = gl.createShader(type);
      gl.shaderSource(o, s);
      gl.compileShader(o);
      if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) { report('Shader hatası:\n' + gl.getShaderInfoLog(o)); return null; }
      return o;
    }
    var vs = sh(gl.VERTEX_SHADER, vsSrc), fs = sh(gl.FRAGMENT_SHADER, fsSrc);
    if (!vs || !fs) return;
    var prog = gl.createProgram();
    gl.attachShader(prog, vs); gl.attachShader(prog, fs);
    gl.bindAttribLocation(prog, 0, 'p');
    gl.linkProgram(prog);
    if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) { report('Link hatası:\n' + gl.getProgramInfoLog(prog)); return; }
    gl.useProgram(prog);

    var buf = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);

    var uRes = gl.getUniformLocation(prog, 'iResolution');
    var uTime = gl.getUniformLocation(prog, 'iTime');
    var uDelta = gl.getUniformLocation(prog, 'iTimeDelta');
    var uFrame = gl.getUniformLocation(prog, 'iFrame');
    var uMouse = gl.getUniformLocation(prog, 'iMouse');
    var uDate = gl.getUniformLocation(prog, 'iDate');

    function resize() {
      var dpr = window.devicePixelRatio || 1;
      var w = Math.max(1, Math.round(innerWidth * dpr * scale));
      var h = Math.max(1, Math.round(innerHeight * dpr * scale));
      if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
      gl.viewport(0, 0, w, h);
    }
    window.addEventListener('resize', resize);
    resize();

    var t = opt.timeOffset || 0, frame = 0, prev = 0;
    function draw(now) {
      var dt = prev ? Math.min((now - prev) / 1000, 0.1) : 0;
      prev = now;
      t += dt * (opt.speed || 1) * ((window.__cd && window.__cd.speed) || 1);
      var d = new Date();
      gl.uniform3f(uRes, canvas.width, canvas.height, 1);
      gl.uniform1f(uTime, t);
      gl.uniform1f(uDelta, dt);
      gl.uniform1i(uFrame, frame++);
      gl.uniform4f(uMouse, 0, 0, 0, 0);
      gl.uniform4f(uDate, d.getFullYear(), d.getMonth(), d.getDate(),
        d.getHours() * 3600 + d.getMinutes() * 60 + d.getSeconds() + d.getMilliseconds() / 1000);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      requestAnimationFrame(draw);
    }
    // duraklatmadan dönünce zaman sıçramasın
    window.addEventListener('cd-resume', function () { prev = 0; });
    canvas.addEventListener('webglcontextlost', function (e) { e.preventDefault(); });
    canvas.addEventListener('webglcontextrestored', function () { location.reload(); });
    requestAnimationFrame(draw);
  };
})();

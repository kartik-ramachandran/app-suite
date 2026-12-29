// The stage behind the top of each page: deep green, drifting light and a
// ribbon of fine lines (the same backdrop as Buddy's). Everything works without
// it: with no graphics, or with reduced motion, look.css draws a still version.
(() => {
  const stage = document.getElementById('backdrop')
  const content = document.querySelector('.content')
  const head = document.querySelector('.page-head')
  if (!stage || !content) return
  const still = matchMedia('(prefers-reduced-motion: reduce)')
  const clamp = (x, a, b) => Math.max(a, Math.min(b, x))
  const ease = (from, to, by) => from + (to - from) * by

  const BACKDROP = `
    precision highp float;
    uniform vec2 R, M;   // its size; where the pointer is
    uniform float T, H;  // time; how far down the stage goes
    float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
    float noise(vec2 p) {
      vec2 i = floor(p), f = fract(p);
      f = f * f * (3. - 2. * f);
      return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
    }
    void main() {
      vec2 px = vec2(gl_FragCoord.x, R.y - gl_FragCoord.y);
      float x = px.x / R.x, y = px.y / (R.y * H), wide = R.x / (R.y * H);
      vec3 c = mix(vec3(.018, .058, .042), vec3(.030, .135, .094), clamp(x * .85 + (1. - y) * .25, 0., 1.));
      vec2 q = vec2(x * wide, y) * .95 + vec2(T * .025, T * .018);
      float n = noise(q + 1.5 * noise(q * 1.6 - T * .04));
      c += vec3(.016, .125, .088) * smoothstep(.42, 1., n) * (.25 + x);
      c += vec3(.17, .34, .11) * exp(-2.5 * length(vec2((x - .83) * wide * .6, y - .30))) * .62;
      c += vec3(.10, .20, .05) * exp(-3.4 * length(vec2((x - M.x) * wide, (px.y / R.y - M.y) / H))) * .55;
      float edge = smoothstep(.12, .72, x);
      float lift = .25 + .75 * sin(clamp(x * 1.05, 0., 1.) * 3.1416);
      vec3 silk = vec3(0.);
      for (int i = 0; i < 20; i++) {
        float k = float(i) / 19.;
        float at = .76 + (k - .5) * .12 - .10 * x
          + sin(x * 4.4 + T * .34 + k * 2.1) * .089 * lift
          + sin(x * 9.5 - T * .52 - k * 2.7) * .035 * lift;
        float off = abs(y - at) * R.y * H;
        float line = smoothstep(1.7, 0., off) * .55 + exp(-off * .11) * .035;
        vec3 tint = mix(vec3(.12, .78, .52), vec3(.82, 1., .30), k);
        silk += tint * line * (.10 + .75 * k * k);
      }
      c += silk * edge * .67;
      c *= 1. - .30 * smoothstep(.75, 1.25, y);
      c += (hash(gl_FragCoord.xy + fract(T)) - .5) * .014;
      gl_FragColor = vec4(c, 1.);
    }`

  // The mascot: Buddy's cousin. A ceramic head with a glass face, square-ish
  // eyes like the window in Atrium's mark, and an antenna with a lime light
  // where Buddy wears headphones. Drawn from scratch for every pixel.
  const MASCOT = `
    precision highp float;
    uniform vec2 R, L;          // its size; where it is looking
    uniform float T, B, J, S;   // time; blinking; happy; busy getting apps ready
    const vec3 LIME = vec3(.60, 1., .075);
    const vec3 TEAL = vec3(.10, .62, .55);

    mat2 turn(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }
    float box(vec3 p, vec3 b, float r) { vec3 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, max(q.y, q.z)), 0.) - r; }
    float box2(vec2 p, vec2 b, float r) { vec2 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - r; }
    float stick(vec3 p, vec3 a, vec3 b, float r) { vec3 pa = p - a, ba = b - a; float h = clamp(dot(pa, ba) / dot(ba, ba), 0., 1.); return length(pa - ba * h) - r; }

    vec3 own(vec3 p) {
      p.y += .10;
      p.y -= sin(T * 1.25) * .035;
      p.xy *= turn(.05 + sin(T * .8) * .025 - L.x * .06);
      p.xz *= turn(L.x * .50);
      p.yz *= turn(L.y * .34);
      return p;
    }
    float face(vec2 p) { return box2(p - vec2(0., -.015), vec2(.565, .430), .26); }
    vec2 him(vec3 w) {
      vec3 p = own(w), m = vec3(abs(p.x), p.yz);
      float head = box(p, vec3(.76, .68, .64), .46);
      if (p.z > 0.) head += .030 * smoothstep(.022, -.022, face(p.xy));
      vec2 d = vec2(head, 1.);
      // The antenna: a dark stalk, leaning with the bob, and its light.
      vec3 tip = vec3(.10 + sin(T * 1.7) * .03, 1.16, -.02);
      float stalk = min(stick(p, vec3(0., .62, -.02), tip, .035), length(p - vec3(0., .66, -.02)) - .11);
      // Two small studs where Buddy's headphones sit.
      float stud = length(vec2(length(m.yz - vec2(-.04, 0.)) , m.x - .80)) - .13;
      float dark = min(stalk, max(stud, .78 - m.x));
      if (dark < d.x) d = vec2(dark, 3.);
      float light = length(p - tip) - .095;
      if (light < d.x) d = vec2(light, 4.);
      return d;
    }
    vec3 facing(vec3 p) {
      vec2 e = vec2(.0025, -.0025);
      return normalize(e.xyy * him(p + e.xyy).x + e.yyx * him(p + e.yyx).x + e.yxy * him(p + e.yxy).x + e.xxx * him(p + e.xxx).x);
    }
    vec3 room(vec3 r) {
      vec3 c = mix(vec3(.006, .030, .018), vec3(.22, .34, .26), smoothstep(-.5, 1., r.y));
      c += vec3(1., .99, .94) * 2.2 * smoothstep(.30, 0., box2(vec2(r.x + .46, r.y - .58), vec2(.20, .14), .05)) * step(0., r.z + .3);
      c += vec3(.75, 1., .50) * .9 * smoothstep(.14, 0., box2(vec2(r.x - .80, r.y - .10), vec2(.04, .40), .04));
      return c;
    }
    vec3 look(vec3 p, vec3 ray, float part) {
      vec3 n = facing(p), r = reflect(ray, n), key = normalize(vec3(-.50, .80, .62));
      float nv = clamp(dot(n, -ray), 0., 1.), f = pow(1. - nv, 5.);
      float ao = clamp(him(p + n * .12).x / .12, 0., 1.) * .5 + clamp(him(p + n * .30).x / .30, 0., 1.) * .5;
      vec3 rim = LIME * pow(1. - nv, 2.4) * smoothstep(-.1, .9, n.x * .8 - n.y * .2 + .15);
      if (part < 1.5) {
        // Ceramic, with a breath of mint.
        float lit = clamp(dot(n, key) * .60 + .40, 0., 1.);
        vec3 c = vec3(.90, .97, .93) * (mix(vec3(.030, .105, .070), vec3(.42, .46, .43), n.y * .5 + .5) * ao + vec3(1., .97, .91) * lit * lit * lit * 1.02);
        c += room(r) * (.030 + .7 * f) + vec3(1.) * pow(clamp(dot(r, key), 0., 1.), 46.) * .45 + rim * .75;
        vec3 q = own(p);
        float g = face(q.xy), glass = smoothstep(.007, -.007, g) * step(0., q.z);
        if (glass > 0.) {
          vec3 k = vec3(.0012, .0060, .0050) + vec3(.0005, .012, .010) * smoothstep(.35, -.5, q.y);
          k += room(r) * (.010 + .8 * f);
          k += vec3(.10, .16, .15) * smoothstep(.25, .75, q.y * .9 - q.x * .75) * smoothstep(0., -.10, g) * .40;
          k += TEAL * .06 * smoothstep(-.06, 0., g);
          vec2 e = q.xy - vec2(L.x * .085, .02 + L.y * .06), side = vec2(abs(e.x) - .235, e.y - .035);
          // Square-ish eyes; a blink squeezes them shut, a happy moment turns them to smiles.
          float tall = mix(.105, .016, B);
          float open = box2(side, vec2(.088, tall), min(.035, tall));
          float smile = max(abs(length(side + vec2(0., .045)) - .098) - .032, -(side.y + .035));
          float eye = mix(open, smile, J);
          vec2 m = e - vec2(0., -.195);
          float grin = max(abs(length(m - vec2(0., .075)) - .115) - .016, m.y + .005);
          float bars = 9.;
          for (int i = -2; i <= 2; i++) { float b = float(i); bars = min(bars, box2(m - vec2(b * .062, 0.), vec2(.016, .018 + .062 * abs(sin(T * (5.2 + b * .9) + b * 1.9))), .016)); }
          float on = min(eye, mix(grin, bars, S));
          k += LIME * (1.15 * smoothstep(.007, -.007, on) + .17 * exp(-max(on, 0.) * 15.) + .030 * exp(-max(on, 0.) * 4.));
          c = mix(c, k, glass);
        }
        return c;
      }
      if (part < 3.5) {
        vec3 c = vec3(.010, .040, .032) * (.35 + 1.2 * clamp(dot(n, key), 0., 1.)) * (.4 + .6 * ao);
        return c + room(r) * (.045 + .7 * f) + rim * .5;
      }
      return LIME * (1. + .35 * sin(T * 2.6) + S * .5);
    }

    void main() {
      vec2 u = (gl_FragCoord.xy * 2. - R) / min(R.x, R.y) * 1.55;
      vec3 from = vec3(0., 0., 5.2), ray = normalize(vec3(u / 5.2, -1.));
      float size = 3.1 / min(R.x, R.y);
      vec4 o = vec4(0.);
      // Behind it: a glow, and rings going out (quicker while it's busy).
      float far = length(u);
      float glow = exp(-far * far * 1.15) * .34 * smoothstep(1.55, .85, far);
      o.rgb += vec3(.36, .80, .20) * glow * .55;
      o.a += glow * .22;
      for (int i = 0; i < 3; i++) {
        float k = fract(T * (.10 + .14 * S) + float(i) / 3.);
        float line = smoothstep(size * 1.6, 0., abs(far - mix(.85, 1.50, k)));
        o.rgb += vec3(.72, 1., .30) * line * (1. - k) * smoothstep(0., .25, k) * (.26 + .30 * S);
        o.a += line * (1. - k) * smoothstep(0., .25, k) * .5;
      }
      float b = dot(from, ray), c = dot(from, from) - 1.75, h = b * b - c;
      if (h > 0.) {
        float t = -b - sqrt(h), near = 1e3, best = t;
        for (int i = 0; i < 72; i++) {
          float d = him(from + ray * t).x;
          if (d < near) { near = d; best = t; }
          if (d < .0004 || t > 7.) break;
          t += d * .85;
        }
        float cover = 1. - smoothstep(0., size * 1.1, near);
        if (cover > 0.) {
          vec3 p = from + ray * best, col = look(p, ray, him(p).y);
          col = col / (1. + col * .10);
          col = pow(clamp(col, 0., 1.), vec3(.4545));
          o = mix(o, vec4(col, 1.), cover);
        }
      }
      gl_FragColor = o;
    }`

  function painter(canvas, program, names) {
    const gl = canvas.getContext('webgl', { alpha: true, antialias: false, depth: false, stencil: false, powerPreference: 'low-power' })
    if (!gl) return null
    const make = (type, text) => {
      const s = gl.createShader(type)
      gl.shaderSource(s, text); gl.compileShader(s)
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s))
      return s
    }
    let at
    const build = () => {
      const p = gl.createProgram()
      gl.attachShader(p, make(gl.VERTEX_SHADER, 'attribute vec2 a; void main() { gl_Position = vec4(a, 0., 1.); }'))
      gl.attachShader(p, make(gl.FRAGMENT_SHADER, program))
      gl.bindAttribLocation(p, 0, 'a'); gl.linkProgram(p)
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p))
      gl.useProgram(p)
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer())
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW)
      gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0)
      at = Object.fromEntries(['R', ...names].map(n => [n, gl.getUniformLocation(p, n)]))
    }
    try { build() } catch (e) { console.warn('[look]', e.message); return null }
    canvas.addEventListener('webglcontextlost', e => e.preventDefault())
    canvas.addEventListener('webglcontextrestored', () => { try { build() } catch { /* stays still */ } })
    return {
      draw(values, scale, most) {
        const k = Math.min(scale, most / Math.max(1, canvas.clientWidth))
        const w = Math.round(canvas.clientWidth * k), h = Math.round(canvas.clientHeight * k)
        if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h }
        gl.viewport(0, 0, w, h)
        gl.uniform2f(at.R, w, h)
        for (const [n, v] of Object.entries(values)) Array.isArray(v) ? gl.uniform2f(at[n], ...v) : gl.uniform1f(at[n], v)
        gl.drawArrays(gl.TRIANGLES, 0, 3)
      },
    }
  }

  const canvas = document.createElement('canvas')
  stage.append(canvas)
  const back = painter(canvas, BACKDROP, ['M', 'T', 'H'])
  if (!back) canvas.remove()
  else stage.classList.add('alive')

  const pointer = { x: .7, y: .3, at: -1e9 }
  addEventListener('pointermove', e => {
    const r = stage.getBoundingClientRect()
    pointer.x = (e.clientX - r.left) / Math.max(1, r.width); pointer.y = (e.clientY - r.top) / Math.max(1, canvas.clientHeight); pointer.at = performance.now()
  }, { passive: true })

  const is = { mx: .7, my: .3, deep: .6, lx: 0, ly: 0, blink: 0, happy: 0, busy: 0 }
  let blinkAt = 2200, happyUntil = 0

  // The mascot lives in whichever page is showing ([data-mascot]); a click makes it happy.
  const face = document.createElement('canvas')
  face.className = 'mascot-canvas'
  face.setAttribute('aria-hidden', 'true')
  const mascot = painter(face, MASCOT, ['L', 'T', 'B', 'J', 'S'])
  face.addEventListener('click', () => { happyUntil = performance.now() + 2200; wake() })
  const realPointer = { x: 0, y: 0 }
  addEventListener('pointermove', e => { realPointer.x = e.clientX; realPointer.y = e.clientY }, { passive: true })
  /** Where it looks: at you, at what you're typing in, or about the place. */
  function lookAt(now) {
    const box = face.getBoundingClientRect(), x = box.left + box.width / 2, y = box.top + box.height / 2
    const typing = document.activeElement?.matches?.('input[type=text], input[type=password], input[type=search], input:not([type])') && document.activeElement.getBoundingClientRect()
    const to = now - pointer.at < 5000 ? [realPointer.x, realPointer.y]
      : typing ? [typing.left + typing.width * .4, typing.top + typing.height / 2] : null
    if (to) return [clamp((to[0] - x) / 620, -1, 1), clamp((y - to[1]) / 420, -1, 1)]
    const s = now / 1000
    return [Math.sin(s * .42) * .45 + Math.sin(s * .17) * .25, Math.sin(s * .31) * .22]
  }
  let last = 0, slow = 0, detail = 1, tired = false, running = false
  const showing = () => !document.hidden && !document.body.classList.contains('app-mode') && (stage.offsetHeight > 0 || face.offsetWidth > 0)

  function paint(now, by) {
    is.mx = ease(is.mx, pointer.x, by * .35); is.my = ease(is.my, pointer.y, by * .35)
    if (back) is.deep = ease(is.deep, clamp(stage.clientHeight / Math.max(1, canvas.clientHeight), .2, 1), still.matches ? 1 : by * .6)
    const t = still.matches ? 4 : now / 1000
    if (back && stage.offsetHeight) back.draw({ M: [is.mx, is.my], T: t, H: is.deep }, Math.min(devicePixelRatio, 1.25) * detail, 1900)
    if (mascot && face.isConnected && face.offsetWidth) {
      const [lx, ly] = still.matches ? [-.35, .1] : lookAt(now)
      is.lx = ease(is.lx, lx, by * .75); is.ly = ease(is.ly, ly, by * .75)
      if (now > blinkAt + 170) blinkAt = now + 1600 + Math.random() * 4200
      is.blink = still.matches ? 0 : now > blinkAt ? Math.sin(Math.PI * (now - blinkAt) / 170) : 0
      const mood = face.parentElement?.dataset.mood
      is.happy = ease(is.happy, now < happyUntil || mood === 'happy' ? 1 : 0, by * 1.2)
      is.busy = ease(is.busy, mood === 'busy' ? 1 : 0, by)
      mascot.draw({ L: [is.lx, is.ly], T: t, B: is.blink, J: is.happy, S: is.busy }, Math.min(Math.max(devicePixelRatio * 1.25, 1.5), 2) * detail, 900)
    }
  }
  function frame(now) {
    if (!showing()) { running = false; return }
    // Smooth while you're moving about, slower when you aren't, and slower still behind other windows.
    const every = !document.hasFocus() ? 66 : now - pointer.at < 2500 ? 0 : 32
    if (now - last >= every - 2) {
      const gap = Math.min(now - last, 100), by = 1 - Math.exp(-gap / 160)
      last = now
      const began = performance.now()
      paint(now, by)
      // Too much for this computer: less detail, and if it still is, no movement.
      slow = performance.now() - began > 24 || (every === 0 && gap > 60) ? slow + 1 : Math.max(0, slow - 1)
      if (slow > 30) { slow = 0; if (detail > .6) detail -= .2; else { tired = true; running = false; paint(now, 1); return } }
    }
    requestAnimationFrame(frame)
  }
  function wake() {
    if ((!back && !mascot) || !showing()) return
    if (still.matches || tired) { requestAnimationFrame(now => paint(now, 1)); return }
    if (running) return
    running = true; last = performance.now(); requestAnimationFrame(frame)
  }
  document.addEventListener('visibilitychange', wake)
  addEventListener('focus', wake)
  still.addEventListener?.('change', wake)

  // The stage reaches just past the top of the page showing: its marker
  // ([data-stage-end]) and a little more, so the first cards rise over its edge.
  function fit() {
    const end = document.querySelector('.panel.active [data-stage-end]')
    const top = content.getBoundingClientRect().top
    const deep = end ? end.getBoundingClientRect().bottom - top + Number(end.dataset.stageEnd || 96) : (head?.offsetHeight || 80) + 160
    const home = document.querySelector('.panel.active [data-mascot]')
    if (mascot && home && face.parentElement !== home) { home.classList.add('alive'); home.append(face) }
    if (home) {
      const warming = document.querySelector('#warm:not(.hidden)')
      const ready = document.querySelector('#footOk:not(.hidden)')
      home.dataset.mood = warming ? 'busy' : ready ? 'happy' : ''
    }
    const tall = `${Math.max(0, Math.round(deep))}px`
    if (stage.style.height !== tall) stage.style.height = tall
    wake()
  }
  let due = 0
  const fitSoon = () => { cancelAnimationFrame(due); due = requestAnimationFrame(fit) }
  const main = document.querySelector('main')
  if (main) new ResizeObserver(fitSoon).observe(main)
  for (const id of ['warm', 'footOk']) { const n = document.getElementById(id); if (n) new MutationObserver(fitSoon).observe(n, { attributes: true, attributeFilter: ['class'] }) }
  for (const p of document.querySelectorAll('.panel')) new MutationObserver(fitSoon).observe(p, { attributes: true, attributeFilter: ['class'] })
  new MutationObserver(fitSoon).observe(document.body, { attributes: true, attributeFilter: ['class'] })
  addEventListener('resize', fitSoon)
  document.fonts?.ready.then(fitSoon)

  // The header floats on the stage, and turns to dark glass once the page scrolls under it.
  const scrolled = () => head?.classList.toggle('scrolled', scrollY > 24)
  addEventListener('scroll', scrolled, { passive: true })
  scrolled(); fit()
})()

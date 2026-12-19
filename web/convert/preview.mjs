// Draws one level of a converted scan with WebGL 2, so the result can be checked on the page.
// Base colours only: the harmonics that change colour with the viewing angle are left out.
//
// preview(canvas, {rec, count, stride, center, radius}) returns {flip(), reset(), dispose()}
// The camera flies: W A S D and the mouse, or fingers on a touch screen.
//   rec  records as pack.mjs writes them: xyz floats, quaternion wxyz as int16, then halves for
//        three log scales, opacity and three DC colours
const ROW = 512, FOV = 50 * Math.PI / 180;

const VERTEX = `#version 300 es
precision highp float; precision highp int;
uniform highp sampler2D data;
uniform mat4 view, proj;
uniform vec2 focal, size;
in vec2 corner;
in uint index;
out vec4 tint;
out vec2 at;
void main() {
  ivec2 p = ivec2(int(index & 511u) * 4, int(index >> 9u));
  vec4 a = texelFetch(data, p, 0), b = texelFetch(data, p + ivec2(1, 0), 0);
  vec4 c = texelFetch(data, p + ivec2(2, 0), 0), d = texelFetch(data, p + ivec2(3, 0), 0);
  vec4 cam = view * vec4(a.xyz, 1.0), clip = proj * cam;
  gl_Position = vec4(0.0, 0.0, 2.0, 1.0);
  float edge = 1.3 * clip.w;
  if (clip.z < -clip.w || abs(clip.x) > edge || abs(clip.y) > edge) return;
  mat3 V = mat3(c.x, c.y, c.z, c.y, c.w, d.x, c.z, d.x, d.y);
  float z = cam.z;
  mat3 J = mat3(-focal.x / z, 0.0, 0.0, 0.0, -focal.y / z, 0.0, focal.x * cam.x / (z * z), focal.y * cam.y / (z * z), 0.0);
  mat3 T = J * mat3(view);
  mat3 S = T * V * transpose(T);
  float sx = S[0][0] + 0.3, sy = S[1][1] + 0.3, sxy = S[0][1];
  float mid = 0.5 * (sx + sy), spread = length(vec2(0.5 * (sx - sy), sxy));
  float major = mid + spread, minor = max(mid - spread, 0.1);
  vec2 axis = abs(sxy) < 1e-6 ? (sx >= sy ? vec2(1.0, 0.0) : vec2(0.0, 1.0)) : normalize(vec2(sxy, major - sx));
  vec2 u = min(sqrt(2.0 * major), 1024.0) * axis, v = min(sqrt(2.0 * minor), 1024.0) * vec2(axis.y, -axis.x);
  tint = vec4(b.rgb, a.w);
  at = corner;
  gl_Position = vec4(clip.xy / clip.w + (corner.x * u + corner.y * v) * 2.0 / size, 0.0, 1.0);
}`;

const FRAGMENT = `#version 300 es
precision highp float;
in vec4 tint;
in vec2 at;
out vec4 color;
void main() {
  float r = dot(at, at);
  if (r > 4.0) discard;
  float alpha = exp(-r) * tint.a;
  color = vec4(tint.rgb * alpha, alpha);
}`;

function unhalf(h) {
  const e = (h >> 10) & 31, m = h & 1023, s = h & 0x8000 ? -1 : 1;
  if (e === 0) return s * m * 2 ** -24;
  if (e === 31) return m ? NaN : s * Infinity;
  return s * (1 + m / 1024) * 2 ** (e - 15);
}

// Four texels per splat: position and opacity, colour, then the six values of the covariance in space.
function texels(rec, count, stride) {
  const rows = Math.ceil(count / ROW), out = new Float32Array(ROW * 16 * rows), where = new Float32Array(count * 3);
  const v = new DataView(rec.buffer, rec.byteOffset, rec.byteLength);
  for (let i = 0; i < count; i++) {
    const o = i * stride, t = i * 16, h = k => unhalf(v.getUint16(o + 20 + 2 * k, true));
    for (let k = 0; k < 3; k++) where[i * 3 + k] = out[t + k] = v.getFloat32(o + 4 * k, true);
    let w = v.getInt16(o + 12, true), x = v.getInt16(o + 14, true), y = v.getInt16(o + 16, true), z = v.getInt16(o + 18, true);
    const n = Math.hypot(w, x, y, z) || 1; w /= n; x /= n; y /= n; z /= n;
    const a = Math.exp(h(0)), b = Math.exp(h(1)), c = Math.exp(h(2));
    // Columns of rotation times scale.
    const m0 = (1 - 2 * (y * y + z * z)) * a, m1 = 2 * (x * y + w * z) * a, m2 = 2 * (x * z - w * y) * a;
    const m3 = 2 * (x * y - w * z) * b, m4 = (1 - 2 * (x * x + z * z)) * b, m5 = 2 * (y * z + w * x) * b;
    const m6 = 2 * (x * z + w * y) * c, m7 = 2 * (y * z - w * x) * c, m8 = (1 - 2 * (x * x + y * y)) * c;
    out[t + 3] = Math.max(0, Math.min(1, h(3)));
    for (let k = 0; k < 3; k++) out[t + 4 + k] = Math.max(0, Math.min(1, .5 + .28209479177387814 * h(4 + k)));
    out[t + 8] = m0 * m0 + m3 * m3 + m6 * m6; out[t + 9] = m0 * m1 + m3 * m4 + m6 * m7; out[t + 10] = m0 * m2 + m3 * m5 + m6 * m8;
    out[t + 11] = m1 * m1 + m4 * m4 + m7 * m7; out[t + 12] = m1 * m2 + m4 * m5 + m7 * m8; out[t + 13] = m2 * m2 + m5 * m5 + m8 * m8;
  }
  return {out, rows, where};
}

function shader(gl, type, source) {
  const s = gl.createShader(type); gl.shaderSource(s, source); gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
  return s;
}

export function preview(canvas, {rec, count, stride, center, radius}) {
  const gl = canvas.getContext('webgl2', {antialias: false, alpha: false});
  if (!gl) throw new Error('This browser has no WebGL 2.');
  const {out, rows, where} = texels(rec, count, stride);
  const program = gl.createProgram();
  gl.attachShader(program, shader(gl, gl.VERTEX_SHADER, VERTEX)); gl.attachShader(program, shader(gl, gl.FRAGMENT_SHADER, FRAGMENT));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);
  const uniform = name => gl.getUniformLocation(program, name);

  gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, ROW * 4, rows, 0, gl.RGBA, gl.FLOAT, out);
  gl.uniform1i(uniform('data'), 0);

  const corner = gl.getAttribLocation(program, 'corner'), index = gl.getAttribLocation(program, 'index');
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-2, -2, 2, -2, -2, 2, 2, 2]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(corner); gl.vertexAttribPointer(corner, 2, gl.FLOAT, false, 0, 0);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.enableVertexAttribArray(index); gl.vertexAttribIPointer(index, 1, gl.UNSIGNED_INT, 0, 0); gl.vertexAttribDivisor(index, 1);
  gl.disable(gl.DEPTH_TEST); gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
  gl.clearColor(.05, .05, .06, 1);

  // A camera that flies: an eye position and two angles. Gaussian scans mostly have Y pointing down. Flip
  // turns the view over for the others.
  // The middle and size of the scan come from the splats themselves, so stray ones far out don't push the
  // start position away.
  const middle = [0, 0, 0]; let reach = radius;
  {
    const step = Math.max(1, Math.floor(count / 50000)), m = Math.ceil(count / step), v = new Float32Array(m);
    for (let d = 0; d < 3; d++) { for (let i = 0; i < m; i++) v[i] = where[i * step * 3 + d]; v.sort(); middle[d] = v[m >> 1]; }
    for (let i = 0; i < m; i++) { const p = i * step * 3; v[i] = Math.hypot(where[p] - middle[0], where[p + 1] - middle[1], where[p + 2] - middle[2]); }
    v.sort(); reach = v[Math.floor(m * .75)] || radius || 1;
  }
  let up = -1, yaw, pitch, eye, queued = 0, gone = false, then = 0, basis = {f: [0, 0, 1], r: [1, 0, 0], u: [0, 1, 0]};
  const forward = () => { const cp = Math.cos(pitch), sp = Math.sin(pitch); return [-cp * Math.sin(yaw), -sp * up, cp * Math.cos(yaw) * up]; };
  // Starts outside, a little above, far enough for three quarters of the splats to fit in the picture.
  const reset = () => {
    yaw = .6; pitch = .3;
    const w = canvas.clientWidth || 16, h = canvas.clientHeight || 10, half = Math.tan(FOV / 2) * Math.min(1, w / h);
    const f = forward(), d = 1.1 * reach / half;
    eye = [middle[0] - f[0] * d, middle[1] - f[1] * d, middle[2] - f[2] * d];
    draw();
  };
  const depth = new Float32Array(count), order = new Uint32Array(count), key = new Uint16Array(count), starts = new Uint32Array(65537);
  const keys = new Set(), MOVES = {KeyW: [0, 0, 1], ArrowUp: [0, 0, 1], KeyS: [0, 0, -1], ArrowDown: [0, 0, -1], KeyD: [1, 0, 0], ArrowRight: [1, 0, 0],
    KeyA: [-1, 0, 0], ArrowLeft: [-1, 0, 0], KeyE: [0, 1, 0], Space: [0, 1, 0], KeyQ: [0, -1, 0]};
  const shift = (v, by) => { for (let k = 0; k < 3; k++) eye[k] += v[k] * by; };

  function frame(now) {
    queued = 0;
    if (gone) return;
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(1, Math.round(canvas.clientWidth * ratio)), h = Math.max(1, Math.round(canvas.clientHeight * ratio));
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    // Held keys move the eye: forwards and sideways as the camera looks, up and down in the scan.
    let moving = false;
    if (keys.size) {
      const dt = then ? Math.min(.1, (now - then) / 1000) : 0, by = reach * (keys.has('ShiftLeft') || keys.has('ShiftRight') ? 3 : 1) * dt;
      for (const code of keys) {
        const m = MOVES[code]; if (!m) continue;
        moving = true; shift(basis.r, m[0] * by); shift([0, up, 0], m[1] * by); shift(basis.f, m[2] * by);
      }
    }
    then = moving ? now : 0;
    // f forwards, r to the right, u upwards.
    const f = forward();
    let r = [-f[2] * up, 0, f[0] * up]; const rl = Math.hypot(r[0], r[2]) || 1; r = [r[0] / rl, 0, r[2] / rl];
    const u = [r[1] * f[2] - r[2] * f[1], r[2] * f[0] - r[0] * f[2], r[0] * f[1] - r[1] * f[0]];
    const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    const view = new Float32Array([r[0], u[0], -f[0], 0, r[1], u[1], -f[1], 0, r[2], u[2], -f[2], 0, -dot(r, eye), -dot(u, eye), dot(f, eye), 1]);
    const away = Math.hypot(eye[0] - center[0], eye[1] - center[1], eye[2] - center[2]);
    const near = reach * .004, far = away + radius * 60 + reach, t = 1 / Math.tan(FOV / 2);
    const proj = new Float32Array([t * h / w, 0, 0, 0, 0, t, 0, 0, 0, 0, (far + near) / (near - far), -1, 0, 0, 2 * far * near / (near - far), 0]);
    basis = {f, r, u};

    // Far splats first, by a counting sort on 16 bits of depth.
    let lo = Infinity, hi = -Infinity;
    for (let i = 0, p = 0; i < count; i++, p += 3) {
      const d = where[p] * f[0] + where[p + 1] * f[1] + where[p + 2] * f[2]; depth[i] = d;
      if (d < lo) lo = d; if (d > hi) hi = d;
    }
    const scale = 65535 / (hi - lo || 1);
    starts.fill(0);
    for (let i = 0; i < count; i++) { const k = ((hi - depth[i]) * scale) | 0; key[i] = k; starts[k + 1]++; }
    for (let k = 1; k < 65537; k++) starts[k] += starts[k - 1];
    for (let i = 0; i < count; i++) order[starts[key[i]]++] = i;
    gl.bufferData(gl.ARRAY_BUFFER, order, gl.DYNAMIC_DRAW);

    gl.viewport(0, 0, w, h);
    gl.uniformMatrix4fv(uniform('view'), false, view); gl.uniformMatrix4fv(uniform('proj'), false, proj);
    gl.uniform2f(uniform('focal'), t * h / 2, t * h / 2); gl.uniform2f(uniform('size'), w, h);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, count);
    if (moving) draw();
  }
  function draw() { if (!queued && !gone) queued = requestAnimationFrame(frame); }

  // Mouse: drag turns the camera the way the mouse goes, the right or middle button slides, the wheel moves forwards.
  // Touch: one finger looks around, two fingers slide, and moving them apart moves forwards.
  const off = new AbortController(), on = (type, fn, to = canvas) => to.addEventListener(type, fn, {signal: off.signal, passive: false});
  const held = new Map(); let gap = 0, mid = null;
  const look = (dx, dy) => { yaw += dx * .003; pitch = Math.max(-1.55, Math.min(1.55, pitch + dy * .003)); };
  const slide = (dx, dy) => { const step = reach * 2 * Math.tan(FOV / 2) / (canvas.clientHeight || 1); shift(basis.r, -dx * step); shift(basis.u, dy * step); };
  canvas.tabIndex = 0;
  on('pointerdown', e => { canvas.focus({preventScroll: true}); canvas.setPointerCapture(e.pointerId); held.set(e.pointerId, [e.clientX, e.clientY]); gap = 0; mid = null; });
  const release = e => { held.delete(e.pointerId); gap = 0; mid = null; };
  on('pointerup', release); on('pointercancel', release);
  on('pointermove', e => {
    const last = held.get(e.pointerId); if (!last) return;
    const dx = e.clientX - last[0], dy = e.clientY - last[1]; held.set(e.pointerId, [e.clientX, e.clientY]);
    if (held.size >= 2) {
      const [a, b] = [...held.values()], now = Math.hypot(a[0] - b[0], a[1] - b[1]), at = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
      if (gap && now) shift(basis.f, reach * .8 * Math.log(now / gap));
      if (mid) slide(at[0] - mid[0], at[1] - mid[1]);
      gap = now; mid = at;
    } else if (e.buttons & 6) slide(dx, dy);
    else look(dx, dy);
    draw();
  });
  on('wheel', e => { e.preventDefault(); shift(basis.f, -e.deltaY * (e.deltaMode ? .05 : .0015) * reach); draw(); });
  on('contextmenu', e => e.preventDefault());
  on('dblclick', reset);
  on('keydown', e => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.code === 'KeyR') { reset(); return; }
    if (!MOVES[e.code] && !e.code.startsWith('Shift')) return;
    e.preventDefault(); keys.add(e.code); draw();
  });
  on('keyup', e => { keys.delete(e.code); });
  on('blur', () => keys.clear());
  const sized = new ResizeObserver(draw); sized.observe(canvas);
  reset();

  return {
    flip() { up = -up; reset(); },
    reset,
    dispose() { gone = true; off.abort(); sized.disconnect(); cancelAnimationFrame(queued); gl.getExtension('WEBGL_lose_context')?.loseContext(); },
  };
}

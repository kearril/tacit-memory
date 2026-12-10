import { useEffect, useRef } from "react";
import { hasActivePaperEffect, type PaperPrefs, usePaperPrefs } from "../lib/paper-prefs";
import { currentDaySlot, getPaperScene, type InkDropKind, subscribePaperWorld } from "../lib/paper-world";

const VERTEX_SHADER = `#version 300 es
in vec2 a_pos;
void main() {
  gl_Position = vec4(a_pos, 0.0, 1.0);
}
`;

const FRAGMENT_SHADER = `#version 300 es
precision highp float;

uniform vec2 u_res;
uniform float u_dpr;
uniform float u_time;
uniform float u_intensity;

uniform float u_dotsWeight;
uniform int u_dotStyle;        // 0 = breath + trail + ripple, 1 = repel + ripple, 2 = ripple only
uniform float u_daylightWeight;
uniform float u_daySlot;       // 0..3 smoothly interpolated
uniform float u_inkWeight;
uniform float u_patinaWeight;
uniform float u_age;           // 0 = fresh .. 1 = aged
uniform float u_reveal;        // 0..1 organic developing sweep
uniform float u_rummageWeight;
uniform float u_rummagePhase;  // 0 = off .. 1 = searching

uniform vec2 u_mouse;
uniform vec2 u_mouseVel;
uniform float u_mouseEnergy;
uniform vec2 u_trail[8];
uniform float u_trailAge[8];
uniform vec4 u_ripples[4];     // (x, y, ageSec, strength)
uniform vec4 u_drops[6];       // (x, y, ageSec, kind: 1=forest, 2=erase)

out vec4 outColor;

float hash21(vec2 p) {
  p = fract(p * vec2(123.34, 456.21));
  p += dot(p, p + 45.32);
  return fract(p.x * p.y);
}

float vnoise(vec2 p) {
  vec2 i = floor(p);
  vec2 f = fract(p);
  vec2 u = f * f * (3.0 - 2.0 * f);
  float a = hash21(i);
  float b = hash21(i + vec2(1.0, 0.0));
  float c = hash21(i + vec2(0.0, 1.0));
  float d = hash21(i + vec2(1.0, 1.0));
  return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm(vec2 p) {
  float v = 0.0;
  float a = 0.5;
  mat2 rot = mat2(0.8, 0.6, -0.6, 0.8);
  for (int i = 0; i < 4; i++) {
    v += a * vnoise(p);
    p = rot * p * 2.03;
    a *= 0.5;
  }
  return v;
}

float paperHeight(vec2 px) {
  float grain = vnoise(px * 0.24) * 0.45 + vnoise(px * 0.075) * 0.35;
  float fiberA = vnoise(vec2(px.x * 0.035, px.y * 0.26));
  float fiberB = vnoise(vec2(px.x * 0.24, px.y * 0.038));
  float fibers = smoothstep(0.62, 0.92, fiberA) * 0.12 + smoothstep(0.64, 0.92, fiberB) * 0.10;
  return grain + fibers;
}

void main() {
  vec2 px = vec2(gl_FragCoord.x, u_res.y - gl_FragCoord.y) / u_dpr;
  vec2 cssRes = u_res / u_dpr;
  vec2 uv = px / cssRes;

  vec3 cPaper   = vec3(0.949, 0.957, 0.941); // #f2f4f0
  vec3 cDot     = vec3(0.827, 0.855, 0.824); // #d3dad2
  vec3 cForest  = vec3(0.184, 0.365, 0.275); // #2f5d46
  vec3 cForestD = vec3(0.122, 0.267, 0.200); // #1f4433
  vec3 cAmber   = vec3(0.710, 0.478, 0.078); // #b57a14
  vec3 cPencil  = vec3(0.561, 0.639, 0.580); // #8fa394

  vec3 col = cPaper;
  float ph = paperHeight(px);

  // B · Ambient cotton paper grain + soft daylight wash
  if (u_daylightWeight > 0.001) {
    float w = u_daylightWeight * u_intensity;
    col += (ph - 0.45) * vec3(0.032, 0.030, 0.024) * clamp(w, 0.0, 1.4);

    float s = clamp(u_daySlot, 0.0, 3.0);
    vec3 tint0 = vec3(0.902, 0.938, 0.955); // night / dawn cool mist
    vec3 tint1 = vec3(0.966, 0.974, 0.955); // morning crisp
    vec3 tint2 = vec3(0.982, 0.962, 0.920); // afternoon warm sun
    vec3 tint3 = vec3(0.916, 0.902, 0.868); // evening warm lamp

    vec3 dayTint;
    vec2 sunDir;
    if (s < 1.0) {
      dayTint = mix(tint0, tint1, s);
      sunDir = normalize(mix(vec2(0.85, 0.52), vec2(0.65, 0.75), s));
    } else if (s < 2.0) {
      dayTint = mix(tint1, tint2, s - 1.0);
      sunDir = normalize(mix(vec2(0.65, 0.75), vec2(-0.55, 0.82), s - 1.0));
    } else {
      dayTint = mix(tint2, tint3, s - 2.0);
      sunDir = normalize(mix(vec2(-0.55, 0.82), vec2(-0.78, 0.45), s - 2.0));
    }

    float proj = dot(uv - vec2(0.5), sunDir);
    float windowWash = smoothstep(-0.65, 0.75, proj);
    float dapple = fbm(uv * vec2(3.2, 2.2) + sunDir * 0.4);
    float sunBeam = windowWash * (0.68 + 0.32 * dapple);

    float eveningAmt = smoothstep(1.8, 3.0, s);
    vec2 lampDelta = (uv - vec2(0.76, 0.16)) * vec2(1.4, 1.1);
    float lampPool = exp(-dot(lampDelta, lampDelta) * 2.4);

    vec3 washed = mix(col, dayTint, 0.54 * clamp(w, 0.0, 1.25));
    washed += vec3(0.044, 0.041, 0.030) * sunBeam * (1.0 - 0.65 * eveningAmt) * w;
    washed += vec3(0.078, 0.056, 0.024) * lampPool * eveningAmt * w;
    washed -= vec3(0.038, 0.034, 0.030) * (1.0 - lampPool) * eveningAmt * 0.52 * w;
    col = washed;
  }

  // D · Temporal patina + organic developing sweep
  if (u_patinaWeight > 0.001) {
    float w = u_patinaWeight * u_intensity;
    float edgeDist = length((uv - 0.5) * vec2(1.18, 1.08));
    float deckle = fbm(px * 0.012);
    float vignette = smoothstep(0.28, 0.86, edgeDist + (deckle - 0.5) * 0.18);
    vec3 oldPaper = vec3(0.924, 0.892, 0.826);
    vec3 teaEdge  = vec3(0.862, 0.814, 0.724);
    col = mix(col, oldPaper, u_age * 0.40 * clamp(w, 0.0, 1.35));
    col = mix(col, teaEdge, u_age * vignette * 0.46 * clamp(w, 0.0, 1.35));
    col += (ph - 0.48) * u_age * 0.040 * w;

    if (u_reveal < 0.999) {
      float waveNoise = fbm(px * 0.007 + vec2(u_age * 7.0, 1.3));
      float front = (uv.x * 0.55 + uv.y * 0.45) + (waveNoise - 0.5) * 0.36;
      float band = exp(-pow((front - (u_reveal * 1.45 - 0.2)) * 7.5, 2.0));
      col = mix(col, vec3(0.975, 0.955, 0.905), band * 0.42 * clamp(w, 0.0, 1.25));
      col = mix(col, mix(cAmber, cForest, 0.5), band * 0.07 * w);
    }
  }

  // F · Memory rummage pine-soot mist
  if (u_rummageWeight > 0.001 && u_rummagePhase > 0.001) {
    float w = u_rummageWeight * u_intensity;
    vec2 center = vec2(cssRes.x * 0.5, min(260.0, cssRes.y * 0.36));
    vec2 rel = (px - center) / vec2(440.0, 210.0);
    float mask = exp(-dot(rel, rel) * 1.15);

    vec2 p = px * 0.0042;
    float t = u_time * 0.28;
    vec2 q = vec2(fbm(p + vec2(t, 0.0)), fbm(p + vec2(5.2, -t * 0.8)));
    float mist = fbm(p + 1.8 * q + vec2(0.0, t * 0.35));
    float wisps = smoothstep(0.36, 0.78, mist) * mask;

    vec3 mistCol = mix(cPencil, cForest, 0.55);
    col = mix(col, mix(col, mistCol, 0.22), wisps * clamp(u_rummagePhase, 0.0, 1.0) * clamp(w, 0.0, 1.35));
  }

  // C · Capillary ink bleed on semantic actions
  if (u_inkWeight > 0.001) {
    float w = u_inkWeight * u_intensity;
    for (int i = 0; i < 6; i++) {
      vec4 drop = u_drops[i];
      if (drop.w < 0.5 || drop.z < 0.0 || drop.z > 8.5) continue;
      float age = drop.z;
      vec2 d = px - drop.xy;
      float dist = length(d);

      float angle = dist > 0.001 ? atan(d.y, d.x) : 0.0;
      float warp1 = fbm(px * 0.018 + vec2(float(i) * 3.1, age * 0.06));
      float warp2 = vnoise(vec2(px.x * 0.03, px.y * 0.14) + float(i) * 2.0);
      float feather = (warp1 - 0.5) * 46.0 + (warp2 - 0.5) * 16.0 + sin(angle * 5.0 + float(i)) * 4.0;

      float maxR = (drop.w > 1.5) ? 140.0 : 185.0;
      float radius = maxR * (1.0 - exp(-age * 2.4)) + 14.0;
      float effDist = dist + feather * clamp(age * 0.8, 0.2, 1.0);

      float body = 1.0 - smoothstep(radius - 26.0, radius + 6.0, effDist);
      float ring = exp(-pow((effDist - (radius - 5.0)) / 11.0, 2.0)) * smoothstep(0.15, 1.4, age);
      float fade = smoothstep(8.5, 2.0, age);

      vec3 inkCol = (drop.w < 1.5) ? cForest : cPencil;
      float alpha = (body * 0.16 + ring * 0.14) * fade * clamp(w, 0.0, 1.35);
      float fiberHold = 0.82 + 0.36 * ph;
      col = mix(col, mix(col * (1.0 - 0.20 * fiberHold), inkCol, 0.56), clamp(alpha, 0.0, 0.42));
    }
  }

  // A · 24px notebook dot grid (3x3 neighbor search keeps displaced dots unclipped across cell edges)
  float gap = 24.0;
  vec2 baseCell = floor(px / gap);
  float dotAlpha = 0.0;
  vec3 dotColor = cDot;
  float interactive = u_dotsWeight * u_intensity;

  for (int oy = -1; oy <= 1; oy++) {
    for (int ox = -1; ox <= 1; ox++) {
      vec2 cell = baseCell + vec2(float(ox), float(oy));
      vec2 anchor = (cell + 0.5) * gap;
      vec2 pos = anchor;
      float r = 1.12;
      vec3 thisCol = cDot;

      if (interactive > 0.001) {
        vec2 toMouse = anchor - u_mouse;
        float distM = length(toMouse);

        // Click wave shared across all three feels (blended gently into breath/repel, solo in ripple).
        float waveSum = 0.0;
        vec2 waveOffset = vec2(0.0);
        for (int k = 0; k < 4; k++) {
          vec4 rp = u_ripples[k];
          if (rp.w <= 0.001 || rp.z < 0.0 || rp.z > 2.4) continue;
          vec2 dr = anchor - rp.xy;
          float dR = length(dr);
          float front = rp.z * 250.0;
          float env = exp(-pow((dR - front) / 40.0, 2.0)) * exp(-rp.z * 1.2) * rp.w;
          float osc = sin((dR - front) * 0.11);
          vec2 rDir = dR > 0.001 ? dr / dR : vec2(0.0);
          waveOffset += rDir * (osc * env * 5.6 * interactive);
          waveSum = max(waveSum, env * (0.5 + 0.5 * osc));
        }

        if (u_dotStyle == 0) {
          // Default: ink breath + trail + blended click ripples
          float rad = 160.0;
          float inf = smoothstep(rad, 0.0, distM);
          vec2 dir = distM > 0.001 ? toMouse / distM : vec2(0.0);
          pos -= dir * (inf * (1.0 - inf) * 13.0 * interactive * mix(0.28, 1.0, u_mouseEnergy));
          pos += waveOffset;

          float inkGlow = inf * 0.72 * u_mouseEnergy;
          for (int t = 0; t < 8; t++) {
            float ta = u_trailAge[t];
            if (ta >= 0.0 && ta < 1.25) {
              float td = length(anchor - u_trail[t]);
              float ti = smoothstep(92.0, 0.0, td) * (1.0 - ta / 1.25);
              inkGlow = max(inkGlow, ti * 0.62);
            }
          }
          float toneMix = max(inkGlow * 0.76, waveSum * 0.82);
          r = 1.12 + max(inkGlow * 0.52, waveSum * 0.56) * clamp(interactive, 0.0, 1.35);
          thisCol = mix(cDot, mix(cForest, cForestD, waveSum), clamp(toneMix * interactive, 0.0, 0.86));
        } else if (u_dotStyle == 1) {
          // Repel indentation + blended click ripples
          float rad = 148.0;
          float inf = smoothstep(rad, 0.0, distM);
          float push = inf * inf * 7.4 * interactive * mix(0.32, 1.0, u_mouseEnergy);
          vec2 dir = distM > 0.001 ? toMouse / distM : vec2(0.0);
          pos += dir * push + u_mouseVel * inf * 0.08 * interactive + waveOffset;

          float rim = exp(-pow((distM - 62.0) / 36.0, 2.0)) * u_mouseEnergy;
          r = mix(1.12, 1.46, max(rim * 0.68, waveSum * 0.75) * clamp(interactive, 0.0, 1.35));
          r = mix(r, 0.86, inf * inf * 0.42 * clamp(interactive, 0.0, 1.2));
          thisCol = mix(cDot, cForest, clamp(max(rim * 0.50, waveSum * 0.78) * interactive, 0.0, 0.85));
        } else {
          // Ripple only: quiet on hover, responsive on click
          pos += waveOffset;
          r = 1.12 + waveSum * 0.62 * clamp(interactive, 0.0, 1.35);
          thisCol = mix(cDot, cForestD, clamp(waveSum * 0.82 * interactive, 0.0, 0.85));
        }
      }

      float d = length(px - pos);
      float aa = 0.75 / u_dpr;
      float a = 1.0 - smoothstep(r - aa, r + aa, d);
      if (a > dotAlpha) {
        dotAlpha = a;
        dotColor = thisCol;
      }
    }
  }

  col = mix(col, dotColor, dotAlpha);
  outColor = vec4(col, 1.0);
}
`;

const INK_KIND_CODE: Record<InkDropKind, number> = {
  forest: 1,
  erase: 2,
};

const DOT_STYLE_CODE = {
  breath: 0,
  repel: 1,
  ripple: 2,
} as const;

interface Uniforms {
  readonly res: WebGLUniformLocation | null;
  readonly dpr: WebGLUniformLocation | null;
  readonly time: WebGLUniformLocation | null;
  readonly intensity: WebGLUniformLocation | null;
  readonly dotsWeight: WebGLUniformLocation | null;
  readonly dotStyle: WebGLUniformLocation | null;
  readonly daylightWeight: WebGLUniformLocation | null;
  readonly daySlot: WebGLUniformLocation | null;
  readonly inkWeight: WebGLUniformLocation | null;
  readonly patinaWeight: WebGLUniformLocation | null;
  readonly age: WebGLUniformLocation | null;
  readonly reveal: WebGLUniformLocation | null;
  readonly rummageWeight: WebGLUniformLocation | null;
  readonly rummagePhase: WebGLUniformLocation | null;
  readonly mouse: WebGLUniformLocation | null;
  readonly mouseVel: WebGLUniformLocation | null;
  readonly mouseEnergy: WebGLUniformLocation | null;
  readonly trail: WebGLUniformLocation | null;
  readonly trailAge: WebGLUniformLocation | null;
  readonly ripples: WebGLUniformLocation | null;
  readonly drops: WebGLUniformLocation | null;
}

interface Pipeline {
  readonly gl: WebGL2RenderingContext;
  readonly program: WebGLProgram;
  readonly buffer: WebGLBuffer;
  readonly uniforms: Uniforms;
}

function compileShader(gl: WebGL2RenderingContext, type: number, source: string): WebGLShader | null {
  const shader = gl.createShader(type);
  if (!shader) {
    return null;
  }
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
    gl.deleteShader(shader);
    return null;
  }
  return shader;
}

function buildPipeline(gl: WebGL2RenderingContext): Pipeline | null {
  const vs = compileShader(gl, gl.VERTEX_SHADER, VERTEX_SHADER);
  const fs = compileShader(gl, gl.FRAGMENT_SHADER, FRAGMENT_SHADER);
  if (!vs || !fs) {
    if (vs) gl.deleteShader(vs);
    if (fs) gl.deleteShader(fs);
    return null;
  }
  const program = gl.createProgram();
  if (!program) {
    gl.deleteShader(vs);
    gl.deleteShader(fs);
    return null;
  }
  gl.attachShader(program, vs);
  gl.attachShader(program, fs);
  gl.linkProgram(program);
  gl.deleteShader(vs);
  gl.deleteShader(fs);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
    gl.deleteProgram(program);
    return null;
  }
  const buffer = gl.createBuffer();
  if (!buffer) {
    gl.deleteProgram(program);
    return null;
  }
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  const posLoc = gl.getAttribLocation(program, "a_pos");
  gl.enableVertexAttribArray(posLoc);
  gl.vertexAttribPointer(posLoc, 2, gl.FLOAT, false, 0, 0);

  const u = (name: string) => gl.getUniformLocation(program, name);
  return {
    gl,
    program,
    buffer,
    uniforms: {
      res: u("u_res"),
      dpr: u("u_dpr"),
      time: u("u_time"),
      intensity: u("u_intensity"),
      dotsWeight: u("u_dotsWeight"),
      dotStyle: u("u_dotStyle"),
      daylightWeight: u("u_daylightWeight"),
      daySlot: u("u_daySlot"),
      inkWeight: u("u_inkWeight"),
      patinaWeight: u("u_patinaWeight"),
      age: u("u_age"),
      reveal: u("u_reveal"),
      rummageWeight: u("u_rummageWeight"),
      rummagePhase: u("u_rummagePhase"),
      mouse: u("u_mouse"),
      mouseVel: u("u_mouseVel"),
      mouseEnergy: u("u_mouseEnergy"),
      trail: u("u_trail"),
      trailAge: u("u_trailAge"),
      ripples: u("u_ripples"),
      drops: u("u_drops"),
    },
  };
}

function readReducedMotion(): boolean {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") {
    return false;
  }
  return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}

/**
 * Full-viewport WebGL2 paper canvas rendered behind the UI. Sleeps at 0 FPS whenever motion settles, pauses when hidden,
 * respects `prefers-reduced-motion: reduce`, and falls back silently to the CSS `bg-dotted` background when disabled or
 * unavailable.
 */
export function PaperCanvas() {
  const prefs = usePaperPrefs();
  const active = hasActivePaperEffect(prefs);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const prefsRef = useRef<PaperPrefs>(prefs);
  const wakeRef = useRef<(() => void) | null>(null);

  // Keep latest preferences visible to the render loop and wake one redraw when settings change.
  useEffect(() => {
    prefsRef.current = prefs;
    wakeRef.current?.();
  }, [prefs]);

  useEffect(() => {
    if (!active) {
      return;
    }
    const node = canvasRef.current;
    if (!node) {
      return;
    }
    const el: HTMLCanvasElement = node;

    let gl: WebGL2RenderingContext | null = null;
    try {
      gl = el.getContext("webgl2", { alpha: false, antialias: false, powerPreference: "low-power" });
    } catch {
      gl = null;
    }
    if (!gl) {
      el.hidden = true;
      return;
    }

    let pipeline = buildPipeline(gl);
    if (!pipeline) {
      el.hidden = true;
      return;
    }
    el.hidden = false;

    const initialScene = getPaperScene();
    const state = {
      reduced: readReducedMotion(),
      daySlotTarget: initialScene.daySlotOverride ?? currentDaySlot(),
      daySlot: initialScene.daySlotOverride ?? currentDaySlot(),
      ageTarget: initialScene.age,
      age: initialScene.age,
      reveal: 1,
      rummaging: initialScene.rummaging,
      rummagePhase: initialScene.rummaging ? 1 : 0,
      mouse: { x: -500, y: -500, tx: -500, ty: -500, vx: 0, vy: 0, energy: 0, snap: true },
      trail: Array.from({ length: 8 }, () => ({ x: -500, y: -500, age: 99 })),
      trailIdx: 0,
      lastTrail: { x: -500, y: -500 },
      ripples: Array.from({ length: 4 }, () => ({ x: 0, y: 0, age: 99, strength: 0 })),
      rippleIdx: 0,
      drops: Array.from({ length: 6 }, () => ({ x: 0, y: 0, age: 99, kind: 0 })),
      dropIdx: 0,
      rafId: 0,
      lastTs: 0,
      elapsed: 0,
      contextLost: false,
    };

    const trailFlat = new Float32Array(16);
    const trailAges = new Float32Array(8);
    const ripFlat = new Float32Array(16);
    const dropFlat = new Float32Array(24);

    function defaultPoint(): { x: number; y: number } {
      return { x: window.innerWidth * 0.5, y: Math.min(window.innerHeight * 0.42, 360) };
    }

    function stopLoop(): void {
      if (state.rafId !== 0) {
        cancelAnimationFrame(state.rafId);
        state.rafId = 0;
      }
    }

    function syncSize(): number {
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      const cssW = el.clientWidth || window.innerWidth;
      const cssH = el.clientHeight || window.innerHeight;
      const targetW = Math.max(1, Math.floor(cssW * dpr));
      const targetH = Math.max(1, Math.floor(cssH * dpr));
      if (el.width !== targetW || el.height !== targetH) {
        el.width = targetW;
        el.height = targetH;
        if (pipeline && !state.contextLost) {
          pipeline.gl.viewport(0, 0, targetW, targetH);
        }
      }
      return dpr;
    }

    function drawStaticOrStep(dt: number): boolean {
      if (!pipeline || state.contextLost) {
        return false;
      }
      const dpr = syncSize();
      const p = prefsRef.current;
      const reduced = state.reduced;
      let moving = false;

      if (reduced) {
        // Reduced motion: snap static tints immediately, keep all dynamic motion off, never schedule a loop.
        state.daySlot = state.daySlotTarget;
        state.age = state.ageTarget;
        state.reveal = 1;
        state.rummagePhase = 0;
        state.mouse.energy = 0;
      } else {
        state.elapsed += dt;

        const dx = state.mouse.tx - state.mouse.x;
        const dy = state.mouse.ty - state.mouse.y;
        state.mouse.x += dx * Math.min(1, dt * 16);
        state.mouse.y += dy * Math.min(1, dt * 16);
        // Clamp velocity so fast sweeps stay within the 3x3 neighbor cell radius (no grid clipping).
        const targetVx = Math.max(-40, Math.min(40, dx * 0.55));
        const targetVy = Math.max(-40, Math.min(40, dy * 0.55));
        state.mouse.vx += (targetVx - state.mouse.vx) * Math.min(1, dt * 12);
        state.mouse.vy += (targetVy - state.mouse.vy) * Math.min(1, dt * 12);
        if (Math.hypot(dx, dy) > 0.2 || Math.hypot(state.mouse.vx, state.mouse.vy) > 0.15) {
          moving = true;
        }
        if (state.mouse.energy > 0.005) {
          state.mouse.energy = Math.max(0, state.mouse.energy - dt * 0.72);
          moving = true;
        }

        for (const t of state.trail) {
          if (t.age < 1.3) {
            t.age += dt;
            if (p.effects.dots && p.dotStyle === "breath") {
              moving = true;
            }
          }
        }
        for (const rp of state.ripples) {
          if (rp.age < 2.45 && rp.strength > 0) {
            rp.age += dt;
            if (p.effects.dots) {
              moving = true;
            }
          }
        }
        for (const dr of state.drops) {
          if (dr.age < 8.6 && dr.kind > 0) {
            dr.age += dt;
            if (p.effects.ink) {
              moving = true;
            }
          }
        }

        const dSlot = state.daySlotTarget - state.daySlot;
        if (Math.abs(dSlot) > 0.002) {
          state.daySlot += dSlot * Math.min(1, dt * 5.0);
          moving = true;
        } else {
          state.daySlot = state.daySlotTarget;
        }

        const dAge = state.ageTarget - state.age;
        if (Math.abs(dAge) > 0.002) {
          state.age += dAge * Math.min(1, dt * 4.5);
          moving = true;
        } else {
          state.age = state.ageTarget;
        }
        if (state.reveal < 1) {
          state.reveal = Math.min(1, state.reveal + dt * 1.15);
          moving = true;
        }

        const targetRum = state.rummaging ? 1 : 0;
        const dRum = targetRum - state.rummagePhase;
        if (Math.abs(dRum) > 0.003) {
          state.rummagePhase += dRum * Math.min(1, dt * 3.2);
          moving = true;
        } else {
          state.rummagePhase = targetRum;
        }
        if (p.effects.rummage && state.rummagePhase > 0.01) {
          moving = true;
        }
      }

      const { gl: ctx, uniforms: u } = pipeline;
      ctx.uniform2f(u.res, el.width, el.height);
      ctx.uniform1f(u.dpr, dpr);
      ctx.uniform1f(u.time, state.elapsed);
      ctx.uniform1f(u.intensity, p.intensity);

      ctx.uniform1f(u.dotsWeight, !reduced && p.effects.dots ? 1 : 0);
      ctx.uniform1i(u.dotStyle, DOT_STYLE_CODE[p.dotStyle]);
      ctx.uniform1f(u.daylightWeight, p.effects.daylight ? 1 : 0);
      ctx.uniform1f(u.daySlot, state.daySlot);
      ctx.uniform1f(u.inkWeight, !reduced && p.effects.ink ? 1 : 0);
      ctx.uniform1f(u.patinaWeight, p.effects.patina ? 1 : 0);
      ctx.uniform1f(u.age, state.age);
      ctx.uniform1f(u.reveal, state.reveal);
      ctx.uniform1f(u.rummageWeight, !reduced && p.effects.rummage ? 1 : 0);
      ctx.uniform1f(u.rummagePhase, state.rummagePhase);

      ctx.uniform2f(u.mouse, state.mouse.x, state.mouse.y);
      ctx.uniform2f(u.mouseVel, state.mouse.vx, state.mouse.vy);
      ctx.uniform1f(u.mouseEnergy, state.mouse.energy);

      for (let i = 0; i < 8; i++) {
        trailFlat[i * 2] = state.trail[i].x;
        trailFlat[i * 2 + 1] = state.trail[i].y;
        trailAges[i] = state.trail[i].age;
      }
      ctx.uniform2fv(u.trail, trailFlat);
      ctx.uniform1fv(u.trailAge, trailAges);

      for (let i = 0; i < 4; i++) {
        const rp = state.ripples[i];
        ripFlat[i * 4] = rp.x;
        ripFlat[i * 4 + 1] = rp.y;
        ripFlat[i * 4 + 2] = rp.age;
        ripFlat[i * 4 + 3] = rp.strength;
      }
      ctx.uniform4fv(u.ripples, ripFlat);

      for (let i = 0; i < 6; i++) {
        const dr = state.drops[i];
        dropFlat[i * 4] = dr.x;
        dropFlat[i * 4 + 1] = dr.y;
        dropFlat[i * 4 + 2] = dr.age;
        dropFlat[i * 4 + 3] = dr.kind;
      }
      ctx.uniform4fv(u.drops, dropFlat);

      ctx.drawArrays(ctx.TRIANGLES, 0, 3);
      return moving;
    }

    function frame(now: number): void {
      state.rafId = 0;
      if (document.hidden || state.contextLost) {
        return;
      }
      const dt = Math.max(0, Math.min((now - state.lastTs) / 1000, 0.05));
      state.lastTs = now;
      if (drawStaticOrStep(dt)) {
        state.rafId = requestAnimationFrame(frame);
      }
    }

    function wake(): void {
      if (document.hidden || state.contextLost || !pipeline) {
        return;
      }
      if (state.reduced) {
        stopLoop();
        drawStaticOrStep(0);
        return;
      }
      if (state.rafId === 0) {
        state.lastTs = performance.now();
        state.rafId = requestAnimationFrame(frame);
      }
    }

    wakeRef.current = wake;

    function resize(): void {
      syncSize();
      if (pipeline && !state.contextLost) {
        if (drawStaticOrStep(0)) {
          wake();
        }
      }
    }

    function spawnRipple(x: number, y: number, strength = 0.85): void {
      if (state.reduced || !prefsRef.current.effects.dots) {
        return;
      }
      state.ripples[state.rippleIdx] = { x, y, age: 0, strength };
      state.rippleIdx = (state.rippleIdx + 1) % 4;
      wake();
    }

    function spawnDrop(x: number, y: number, kind: InkDropKind): void {
      if (state.reduced || !prefsRef.current.effects.ink) {
        return;
      }
      state.drops[state.dropIdx] = { x, y, age: 0, kind: INK_KIND_CODE[kind] };
      state.dropIdx = (state.dropIdx + 1) % 6;
      wake();
    }

    const onPointerMove = (event: PointerEvent) => {
      if (state.reduced || !prefsRef.current.effects.dots || prefsRef.current.dotStyle === "ripple") {
        return;
      }
      if (state.mouse.snap || state.mouse.x < -100) {
        state.mouse.x = event.clientX;
        state.mouse.y = event.clientY;
        state.mouse.vx = 0;
        state.mouse.vy = 0;
        state.mouse.snap = false;
      }
      state.mouse.tx = event.clientX;
      state.mouse.ty = event.clientY;
      state.mouse.energy = 1;
      const dist = Math.hypot(event.clientX - state.lastTrail.x, event.clientY - state.lastTrail.y);
      if (dist > 22) {
        state.trail[state.trailIdx] = { x: event.clientX, y: event.clientY, age: 0 };
        state.trailIdx = (state.trailIdx + 1) % 8;
        state.lastTrail = { x: event.clientX, y: event.clientY };
      }
      wake();
    };

    const onPointerReset = () => {
      state.mouse.snap = true;
      state.mouse.vx = 0;
      state.mouse.vy = 0;
    };

    const onPointerDown = (event: PointerEvent) => {
      spawnRipple(event.clientX, event.clientY, 0.8);
    };

    const onVisibilityChange = () => {
      if (document.hidden) {
        stopLoop();
      } else {
        // Refresh real-time daylight slot when returning to the tab if no period override is active.
        const current = getPaperScene();
        if (current.daySlotOverride === null) {
          state.daySlotTarget = currentDaySlot();
        }
        wake();
      }
    };

    const onContextLost = (event: Event) => {
      event.preventDefault();
      state.contextLost = true;
      stopLoop();
      el.hidden = true;
    };

    const onContextRestored = () => {
      if (!gl) {
        return;
      }
      pipeline = buildPipeline(gl);
      if (!pipeline) {
        el.hidden = true;
        return;
      }
      state.contextLost = false;
      el.hidden = false;
      resize();
      wake();
    };

    const mediaQuery =
      typeof window.matchMedia === "function" ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
    const onMotionChange = (event: MediaQueryListEvent) => {
      state.reduced = event.matches;
      wake();
    };
    mediaQuery?.addEventListener("change", onMotionChange);

    const unsubscribeWorld = subscribePaperWorld((event) => {
      if (event.type === "scene") {
        state.daySlotTarget = event.scene.daySlotOverride ?? currentDaySlot();
        state.ageTarget = event.scene.age;
        state.rummaging = event.scene.rummaging;
        if (event.sweep && !state.reduced) {
          state.reveal = 0;
        }
        wake();
      } else if (event.type === "ink") {
        const pt = event.point ?? defaultPoint();
        spawnDrop(pt.x, pt.y, event.kind);
      }
    });

    // Update automatic daylight slot every 5 minutes while open without driving a continuous render loop.
    const clockTimer = window.setInterval(() => {
      if (getPaperScene().daySlotOverride === null) {
        const nextSlot = currentDaySlot();
        if (nextSlot !== state.daySlotTarget) {
          state.daySlotTarget = nextSlot;
          wake();
        }
      }
    }, 5 * 60_000);

    const resizeObserver = typeof ResizeObserver === "function" ? new ResizeObserver(resize) : null;
    resizeObserver?.observe(el);

    window.addEventListener("resize", resize);
    window.addEventListener("blur", onPointerReset);
    document.addEventListener("pointerleave", onPointerReset);
    window.addEventListener("pointermove", onPointerMove, { passive: true });
    window.addEventListener("pointerdown", onPointerDown, { passive: true });
    document.addEventListener("visibilitychange", onVisibilityChange);
    el.addEventListener("webglcontextlost", onContextLost);
    el.addEventListener("webglcontextrestored", onContextRestored);

    resize();

    return () => {
      wakeRef.current = null;
      stopLoop();
      resizeObserver?.disconnect();
      window.clearInterval(clockTimer);
      unsubscribeWorld();
      mediaQuery?.removeEventListener("change", onMotionChange);
      window.removeEventListener("resize", resize);
      window.removeEventListener("blur", onPointerReset);
      document.removeEventListener("pointerleave", onPointerReset);
      window.removeEventListener("pointermove", onPointerMove);
      window.removeEventListener("pointerdown", onPointerDown);
      document.removeEventListener("visibilitychange", onVisibilityChange);
      el.removeEventListener("webglcontextlost", onContextLost);
      el.removeEventListener("webglcontextrestored", onContextRestored);
      if (pipeline && !state.contextLost) {
        pipeline.gl.deleteBuffer(pipeline.buffer);
        pipeline.gl.deleteProgram(pipeline.program);
      }
    };
  }, [active]);

  if (!active) {
    return null;
  }

  return (
    <canvas
      ref={canvasRef}
      aria-hidden="true"
      data-testid="paper-canvas"
      className="pointer-events-none fixed inset-0 z-0 size-full"
    />
  );
}

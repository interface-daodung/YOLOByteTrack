/**
 * Post-processing for the paintline renderer (WebGL2).
 * - SSAA (supersampled offscreen HDR target -> downsample)
 * - FXAA-like edge smoothing + unsharp clarity ("DLSS-like" sharpness in WebGL)
 * - Subtle highlight bloom
 * - ACES Filmic tone mapping + sRGB output + gentle color grade / vignette
 */
import * as THREE from 'three';

const VERT = /* glsl */`
  varying vec2 vUv;
  void main() {
    vUv = uv;
    gl_Position = vec4(position.xy, 0.0, 1.0);
  }
`;

const FRAG = /* glsl */`
  uniform sampler2D tDiffuse;
  uniform vec2 resolution;
  uniform float time;
  uniform float exposure;
  uniform float sharpen;
  uniform float vignette;
  uniform float grain;
  uniform float saturation;
  uniform float contrast;
  uniform float bloomStrength;
  varying vec2 vUv;

  vec3 acesFilmic(vec3 x) {
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
  }

  vec3 linearToSRGB(vec3 c) {
    return mix(
      c * 12.92,
      1.055 * pow(max(c, vec3(0.00001)), vec3(1.0 / 2.4)) - 0.055,
      step(vec3(0.0031308), c)
    );
  }

  float luma(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }

  // Sample HDR linear scene -> display-referred sRGB
  vec3 sampleDisplay(vec2 uv, vec2 px, out float hdrLuma) {
    vec3 hdr = texture2D(tDiffuse, uv).rgb;
    hdrLuma = luma(hdr);
    vec3 bloom = max(hdr - vec3(0.85), vec3(0.0)) * bloomStrength;
    return linearToSRGB(acesFilmic((hdr + bloom) * exposure));
  }

  void main() {
    vec2 px = 1.0 / resolution;
    float dummy;

    vec3 rgbM  = sampleDisplay(vUv, px, dummy);
    vec3 rgbNW = sampleDisplay(vUv + vec2(-1.0, -1.0) * px, px, dummy);
    vec3 rgbNE = sampleDisplay(vUv + vec2( 1.0, -1.0) * px, px, dummy);
    vec3 rgbSW = sampleDisplay(vUv + vec2(-1.0,  1.0) * px, px, dummy);
    vec3 rgbSE = sampleDisplay(vUv + vec2( 1.0,  1.0) * px, px, dummy);

    // FXAA-like smoothing on high-contrast edges only
    float lumaM = luma(rgbM);
    float lumaMin = min(lumaM, min(min(luma(rgbNW), luma(rgbNE)), min(luma(rgbSW), luma(rgbSE))));
    float lumaMax = max(lumaM, max(max(luma(rgbNW), luma(rgbNE)), max(luma(rgbSW), luma(rgbSE))));
    float edge = smoothstep(0.03, 0.20, lumaMax - lumaMin);
    vec3 avg = (rgbNW + rgbNE + rgbSW + rgbSE + rgbM) * 0.2;
    vec3 col = mix(rgbM, avg, edge * 0.28);

    // Unsharp mask for crisp thin motorcycle shell edges
    vec3 blur = (
      sampleDisplay(vUv + vec2(px.x, 0.0), px, dummy) +
      sampleDisplay(vUv - vec2(px.x, 0.0), px, dummy) +
      sampleDisplay(vUv + vec2(0.0, px.y), px, dummy) +
      sampleDisplay(vUv - vec2(0.0, px.y), px, dummy)
    ) * 0.25;
    col += (col - blur) * sharpen;

    // Gentle cinematic grade: contrast + saturation
    col = (col - 0.5) * contrast + 0.5;
    float g = luma(col);
    col = mix(vec3(g), col, saturation);

    // Split toning: deep cool teal shadows, warm highlights (deeper / richer look)
    col += vec3(-0.014, 0.032, 0.052) * (1.0 - smoothstep(0.0, 0.55, g));
    col += vec3(0.045, 0.018, -0.014) * smoothstep(0.42, 1.0, g);

    // Subtle toe crush for deeper blacks
    col = max(col - 0.012, 0.0) / 0.988;

    // Subtle sensor grain (deterministic per frame)
    float n = fract(sin(dot(vUv * resolution + time * 37.0, vec2(12.9898, 78.233))) * 43758.5453);
    col += (n - 0.5) * grain;

    // Vignette
    vec2 d = vUv - 0.5;
    d.x *= resolution.x / resolution.y;
    float vig = 1.0 - smoothstep(0.35, 1.0, dot(d, d) * 1.3);
    col *= mix(1.0, vig, vignette);

    gl_FragColor = vec4(clamp(col, 0.0, 1.0), 1.0);
  }
`;

export class PaintlinePostFX {
  constructor(renderer, scene, camera, opts = {}) {
    this.renderer = renderer;
    this.scene = scene;
    this.camera = camera;
    this.enabled = opts.enabled !== false;
    this.scale = Math.max(1, Math.min(2, opts.scale || 1.5));
    this.width = 1280;
    this.height = 720;
    this._lastW = 0;
    this._lastH = 0;

    this.target = null;
    this._quadScene = new THREE.Scene();
    this._quadCam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
    this.material = new THREE.ShaderMaterial({
      uniforms: {
        tDiffuse: { value: null },
        resolution: { value: new THREE.Vector2(1280, 720) },
        time: { value: 0 },
        exposure: { value: 0.9 },
        sharpen: { value: 0.42 },
        vignette: { value: 0.42 },
        grain: { value: 0.012 },
        saturation: { value: 1.18 },
        contrast: { value: 1.14 },
        bloomStrength: { value: 0.22 },
      },
      vertexShader: VERT,
      fragmentShader: FRAG,
      depthTest: false,
      depthWrite: false,
      toneMapped: false,
    });
    this._quadScene.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), this.material));
  }

  setSize(w, h) {
    this.width = w;
    this.height = h;
  }

  setScale(scale) {
    this.scale = Math.max(1, Math.min(2, scale || 1));
    this._lastW = 0; // force target rebuild
  }

  setExposure(v) {
    this.material.uniforms.exposure.value = v;
  }

  _ensureTarget() {
    const w = Math.max(2, Math.round(this.width * this.scale));
    const h = Math.max(2, Math.round(this.height * this.scale));
    if (this.target && this._lastW === w && this._lastH === h) return;
    if (this.target) this.target.dispose();
    const hdr = this.renderer.capabilities.isWebGL2 && (
      this.renderer.extensions.has('EXT_color_buffer_float') ||
      this.renderer.extensions.has('EXT_color_buffer_half_float')
    );
    this.target = new THREE.WebGLRenderTarget(w, h, {
      minFilter: THREE.LinearFilter,
      magFilter: THREE.LinearFilter,
      format: THREE.RGBAFormat,
      type: hdr ? THREE.HalfFloatType : THREE.UnsignedByteType,
      depthBuffer: true,
      stencilBuffer: false,
      samples: 4,
    });
    this.material.uniforms.tDiffuse.value = this.target.texture;
    this.material.uniforms.resolution.value.set(w, h);
    this._lastW = w;
    this._lastH = h;
  }

  render(time = 0) {
    if (!this.enabled) {
      this.renderer.setRenderTarget(null);
      this.renderer.render(this.scene, this.camera);
      return;
    }
    this._ensureTarget();
    this.material.uniforms.time.value = time;
    this.renderer.setRenderTarget(this.target);
    this.renderer.clear();
    this.renderer.render(this.scene, this.camera);
    this.renderer.setRenderTarget(null);
    this.renderer.render(this._quadScene, this._quadCam);
  }

  dispose() {
    if (this.target) this.target.dispose();
    this.material.dispose();
  }
}

import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { presetPrefs, resetPaperPrefs, writePaperPrefs } from "../lib/paper-prefs";
import { emitInkDrop, resetPaperScene, resetWebGL2Probe } from "../lib/paper-world";
import { PaperCanvas } from "./PaperCanvas";

function stubWebGL2(): WebGL2RenderingContext {
  return {
    VERTEX_SHADER: 0x8b31,
    FRAGMENT_SHADER: 0x8b30,
    COMPILE_STATUS: 0x8b81,
    LINK_STATUS: 0x8b82,
    ARRAY_BUFFER: 0x8892,
    STATIC_DRAW: 0x88e4,
    FLOAT: 0x1406,
    TRIANGLES: 0x0004,
    createShader: vi.fn(() => ({}) as WebGLShader),
    shaderSource: vi.fn(),
    compileShader: vi.fn(),
    getShaderParameter: vi.fn(() => true),
    deleteShader: vi.fn(),
    createProgram: vi.fn(() => ({}) as WebGLProgram),
    attachShader: vi.fn(),
    linkProgram: vi.fn(),
    getProgramParameter: vi.fn(() => true),
    deleteProgram: vi.fn(),
    useProgram: vi.fn(),
    createBuffer: vi.fn(() => ({}) as WebGLBuffer),
    bindBuffer: vi.fn(),
    bufferData: vi.fn(),
    deleteBuffer: vi.fn(),
    getAttribLocation: vi.fn(() => 0),
    enableVertexAttribArray: vi.fn(),
    vertexAttribPointer: vi.fn(),
    getUniformLocation: vi.fn(() => ({}) as WebGLUniformLocation),
    viewport: vi.fn(),
    uniform1f: vi.fn(),
    uniform1i: vi.fn(),
    uniform2f: vi.fn(),
    uniform1fv: vi.fn(),
    uniform2fv: vi.fn(),
    uniform4fv: vi.fn(),
    drawArrays: vi.fn(),
  } as unknown as WebGL2RenderingContext;
}

afterEach(() => {
  cleanup();
  resetPaperPrefs();
  resetPaperScene();
  resetWebGL2Probe();
  vi.restoreAllMocks();
});

describe("PaperCanvas", () => {
  it("falls back silently when WebGL2 is unavailable without throwing", () => {
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(null);
    render(<PaperCanvas />);
    const canvas = screen.getByTestId("paper-canvas");
    expect(canvas.hidden).toBe(true);
  });

  it("unmounts the canvas completely when the off preset is selected", () => {
    writePaperPrefs(presetPrefs("off"));
    render(<PaperCanvas />);
    expect(screen.queryByTestId("paper-canvas")).toBeNull();
  });

  it("hides the canvas and cancels default on webglcontextlost", () => {
    const gl = stubWebGL2();
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(gl as unknown as RenderingContext);

    render(<PaperCanvas />);
    const canvas = screen.getByTestId("paper-canvas");
    expect(canvas.hidden).toBe(false);

    const lost = new Event("webglcontextlost", { cancelable: true });
    canvas.dispatchEvent(lost);
    expect(lost.defaultPrevented).toBe(true);
    expect(canvas.hidden).toBe(true);
  });

  it("does not schedule a continuous animation loop under prefers-reduced-motion: reduce", () => {
    const gl = stubWebGL2();
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(gl as unknown as RenderingContext);
    const rafSpy = vi.spyOn(window, "requestAnimationFrame");
    const originalMatchMedia = window.matchMedia;
    window.matchMedia = vi.fn().mockImplementation((query: string) => ({
      matches: query.includes("prefers-reduced-motion"),
      media: query,
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    })) as unknown as typeof window.matchMedia;

    try {
      render(<PaperCanvas />);
      emitInkDrop("forest", { x: 200, y: 200 });
      window.dispatchEvent(new Event("pointerdown"));
      expect(rafSpy).not.toHaveBeenCalled();
    } finally {
      window.matchMedia = originalMatchMedia;
    }
  });
});

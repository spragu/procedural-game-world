import test, { afterEach, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const source = await readFile(new URL('../../src/ProceduralWorld.Web/wwwroot/js/world-canvas.js', import.meta.url), 'utf8');
const renderer = await import(`data:text/javascript;base64,${Buffer.from(source).toString('base64')}`);
const originalOffscreen = globalThis.OffscreenCanvas;
const originalImageData = globalThis.ImageData;
const originalResizeObserver = globalThis.ResizeObserver;

class Canvas {
    constructor(width = 0, height = 0) {
        this.width = width;
        this.height = height;
        this.dataset = {};
        this.listeners = new Map();
        this.classList = { add() {}, remove() {} };
        this.draws = [];
        this.context = {
            clearRect() {},
            putImageData: pixels => { this.pixels = pixels; },
            drawImage: (scratch, ...dimensions) => { this.draws.push({ color: scratch.pixels.data[0], dimensions }); }
        };
    }
    getContext() { return this.context; }
    getBoundingClientRect() { return { left: 10, top: 20, width: this.width / 2, height: this.height / 2 }; }
    addEventListener(name, handler) { this.listeners.set(name, handler); }
    removeEventListener(name) { this.listeners.delete(name); }
    setPointerCapture(id) { this.capture = id; }
    hasPointerCapture(id) { return this.capture === id; }
    releasePointerCapture() { this.capture = null; }
    focus() {}
}

beforeEach(() => {
    globalThis.OffscreenCanvas = Canvas;
    globalThis.ImageData = class {
        constructor(data, width, height) { this.data = data; this.width = width; this.height = height; }
    };
    globalThis.ResizeObserver = class { observe() {} disconnect() {} };
});

afterEach(() => {
    globalThis.OffscreenCanvas = originalOffscreen;
    globalThis.ImageData = originalImageData;
    globalThis.ResizeObserver = originalResizeObserver;
});

function frame() {
    return { canvasWidth: 800, canvasHeight: 600, displayScale: 4, offsetX: 0, offsetY: 0, zoom: 4,
        region: { x: 2000, y: 1900, width: 200, height: 150, stride: 1 } };
}

function stream(color) {
    return { arrayBuffer: async () => new Uint8Array(200 * 150 * 4).fill(color).buffer };
}

test('a high zoom draws a small crop into a bounded canvas', async () => {
    const canvas = new Canvas();
    renderer.beginFrame(canvas, 1);
    assert.equal(await renderer.drawWorld(canvas, stream(42), 200, 150, frame(), 1), true);
    assert.equal(canvas.width, 800);
    assert.equal(canvas.height, 600);
    assert.deepEqual(canvas.draws[0].dimensions, [0, 0, 800, 600]);
    assert.equal(canvas.dataset.regionX, '2000');
    assert.equal(canvas.dataset.stride, '1');
});

test('an older asynchronous pixel transfer cannot replace a newer frame', async () => {
    const canvas = new Canvas();
    let release;
    renderer.beginFrame(canvas, 1);
    const oldDraw = renderer.drawWorld(canvas, { arrayBuffer: () => new Promise(resolve => { release = resolve; }) }, 200, 150, frame(), 1);
    renderer.beginFrame(canvas, 2);
    assert.equal(await renderer.drawWorld(canvas, stream(22), 200, 150, frame(), 2), true);
    release(new Uint8Array(200 * 150 * 4).fill(11).buffer);
    assert.equal(await oldDraw, false);
    assert.equal(canvas.draws.length, 1);
    assert.equal(canvas.draws[0].color, 22);
    assert.equal(canvas.dataset.frameId, '2');
});

test('invalid or oversized frames leave the previous displayed frame intact', async () => {
    const canvas = new Canvas();
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(33), 200, 150, frame(), 1);
    renderer.beginFrame(canvas, 2);
    await assert.rejects(renderer.drawWorld(canvas, stream(44), 200, 150, { ...frame(), canvasWidth: 4096 }, 2), RangeError);
    await assert.rejects(renderer.drawWorld(canvas, { arrayBuffer: async () => new ArrayBuffer(3) }, 200, 150, frame(), 2), RangeError);
    assert.equal(canvas.dataset.frameId, '1');
    assert.equal(canvas.draws.length, 1);
});

test('disposed canvases discard pending transfers', async () => {
    const canvas = new Canvas();
    let release;
    renderer.beginFrame(canvas, 1);
    const pending = renderer.drawWorld(canvas, { arrayBuffer: () => new Promise(resolve => { release = resolve; }) }, 200, 150, frame(), 1);
    renderer.disposeCanvas(canvas);
    release(new ArrayBuffer(200 * 150 * 4));
    assert.equal(await pending, false);
    assert.equal(canvas.draws.length, 0);
});

test('letterboxing uses the same offset and scale as the viewport frame', async () => {
    const canvas = new Canvas();
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(55), 200, 150,
        { ...frame(), displayScale: 2, offsetX: 200, offsetY: 150 }, 1);
    assert.deepEqual(canvas.draws[0].dimensions, [200, 150, 400, 300]);
});

test('viewport measurement is bounded and handles hidden containers', () => {
    assert.deepEqual(renderer.viewportSize({ clientWidth: 6000, clientHeight: 4000 }), { width: 1400, height: 1400 });
    assert.deepEqual(renderer.viewportSize({ clientWidth: 0, clientHeight: 0 }), { width: 1, height: 1 });
});

test('pointer drag converts CSS pixels to frame pixels and tags the gesture with its displayed frame', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 7);
    await renderer.drawWorld(canvas, stream(20), 200, 150, frame(), 7);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });
    const event = { pointerId: 1, pointerType: 'touch', button: 0, clientX: 100, clientY: 100, preventDefault() {} };
    canvas.listeners.get('pointerdown')(event);
    canvas.listeners.get('pointermove')({ ...event, clientX: 140, clientY: 120 });
    canvas.listeners.get('pointerup')({ ...event, clientX: 140, clientY: 120 });
    assert.deepEqual(calls.find(call => call[0] === 'NavigateViewport'), ['NavigateViewport', 7, 'pan', 80, 40]);
    renderer.disposeCanvas(canvas);
    assert.equal(canvas.listeners.size, 0);
});

test('generation disables navigation and cancelled drags do not pan the map', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, frame(), 1);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });
    const event = { pointerId: 1, button: 0, clientX: 100, clientY: 100, preventDefault() {} };
    canvas.dataset.generating = 'true';
    canvas.listeners.get('pointerdown')(event);
    assert.equal(canvas.capture, undefined);
    canvas.listeners.get('keydown')({ key: 'ArrowRight', preventDefault() {} });
    assert.equal(calls.length, 0);
    canvas.dataset.generating = 'false';
    canvas.listeners.get('pointerdown')(event);
    canvas.listeners.get('pointermove')({ ...event, clientX: 140 });
    canvas.listeners.get('pointercancel')(event);
    assert.equal(calls.filter(call => call[0] === 'NavigateViewport').length, 0);
    renderer.disposeCanvas(canvas);
});

test('a queued wheel event cannot navigate a replacement frame', async context => {
    const scheduled = [];
    context.mock.method(globalThis, 'setTimeout', callback => { scheduled.push(callback); return scheduled.length; });
    context.mock.method(globalThis, 'clearTimeout', () => {});
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, frame(), 1);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });
    const event = { deltaY: -100, clientX: 100, clientY: 100, preventDefault() {} };
    canvas.listeners.get('wheel')(event);
    renderer.beginFrame(canvas, 2);
    await renderer.drawWorld(canvas, stream(30), 200, 150, frame(), 2);
    scheduled.shift()();
    assert.equal(calls.filter(call => call[0] === 'NavigateViewport').length, 0);
    canvas.listeners.get('wheel')(event);
    scheduled.shift()();
    assert.deepEqual(calls.find(call => call[0] === 'NavigateViewport'), ['NavigateViewport', 2, 'zoom-in', 180, 160]);
    renderer.disposeCanvas(canvas);
});

test('touch lift-off keeps inspection open while mouse leave dismisses it', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, frame(), 1);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });
    const event = { pointerId: 2, pointerType: 'touch', button: 0, clientX: 100, clientY: 100, preventDefault() {} };
    canvas.listeners.get('pointerdown')(event);
    canvas.listeners.get('pointerup')(event);
    canvas.listeners.get('pointerleave')(event);
    assert.deepEqual(calls.map(call => call[0]), ['InspectViewport']);
    canvas.listeners.get('pointerleave')({ pointerType: 'mouse' });
    assert.deepEqual(calls.map(call => call[0]), ['InspectViewport', 'ClearViewportInspection']);
    renderer.disposeCanvas(canvas);
});
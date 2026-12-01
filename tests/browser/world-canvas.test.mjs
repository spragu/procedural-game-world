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
    assert.deepEqual(calls.find(call => call[0] === 'SetViewport'), ['SetViewport', 7, 2080, 1965, 4, 1]);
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
    assert.equal(calls.filter(call => call[0] === 'SetViewport').length, 0);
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
    assert.equal(calls.filter(call => call[0] === 'SetViewport').length, 0);
    canvas.listeners.get('wheel')(event);
    scheduled.shift()();
    const setCall = calls.find(call => call[0] === 'SetViewport');
    assert.ok(setCall);
    assert.equal(setCall[1], 2);
    assert.ok(setCall[4] > 4);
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

test('stageOverview renders overview background beneath the detailed crop', async () => {
    const canvas = new Canvas();
    renderer.beginFrame(canvas, 1);
    const overviewFrame = {
        canvasWidth: 320, canvasHeight: 320, displayScale: 1, offsetX: 0, offsetY: 0, zoom: -1,
        mapWidth: 4096, mapHeight: 4096,
        region: { x: 0, y: 0, width: 4096, height: 4096, stride: 13, pixelWidth: 316, pixelHeight: 316 }
    };
    const overviewStream = { arrayBuffer: async () => new Uint8Array(316 * 316 * 4).fill(10).buffer };
    await renderer.stageOverview(canvas, overviewStream, 316, 316, overviewFrame, 1);
    await renderer.drawWorld(canvas, stream(42), 200, 150, { ...frame(), mapWidth: 4096, mapHeight: 4096 }, 1);
    assert.equal(canvas.draws.length, 2);
    assert.equal(canvas.draws[0].color, 10);
    assert.equal(canvas.draws[1].color, 42);
    renderer.disposeCanvas(canvas);
});

test('arrow keys pan granularly and holding Shift moves farther', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, { ...frame(), mapWidth: 4096, mapHeight: 4096 }, 1);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });

    canvas.listeners.get('keydown')({ key: 'ArrowRight', shiftKey: false, preventDefault() {} });
    const normalPan = calls.find(call => call[0] === 'SetViewport');
    assert.ok(normalPan);
    assert.equal(normalPan[2], 2110);

    await new Promise(resolve => setTimeout(resolve, 0));
    calls.length = 0;
    canvas.listeners.get('keydown')({ key: 'ArrowRight', shiftKey: true, preventDefault() {} });
    const fastPan = calls.find(call => call[0] === 'SetViewport');
    assert.ok(fastPan);
    assert.equal(fastPan[2], 2160);
    renderer.disposeCanvas(canvas);
});

test('toolbar navigation controls trigger granular zoom, fit, and input updates', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, { ...frame(), mapWidth: 4096, mapHeight: 4096 }, 1);

    class FakeElement {
        constructor() { this.listeners = new Map(); this.value = ''; }
        addEventListener(name, handler) { this.listeners.set(name, handler); }
        removeEventListener(name) { this.listeners.delete(name); }
    }
    const fitBtn = new FakeElement();
    const zoomInBtn = new FakeElement();
    const zoomOutBtn = new FakeElement();
    const rangeInput = new FakeElement();
    const numberInput = new FakeElement();
    const controls = {
        querySelector(selector) {
            if (selector === '[data-map-action="fit"]') return fitBtn;
            if (selector === '[data-map-action="zoom-in"]') return zoomInBtn;
            if (selector === '[data-map-action="zoom-out"]') return zoomOutBtn;
            if (selector === '[data-zoom-range]') return rangeInput;
            if (selector === '[data-zoom-input]') return numberInput;
            return null;
        }
    };

    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } }, controls);

    assert.equal(numberInput.value, '4.00');

    zoomInBtn.listeners.get('click')({ preventDefault() {} });
    const inCall = calls.find(call => call[0] === 'SetViewport');
    assert.ok(inCall);
    assert.equal(inCall[4], 5);

    await new Promise(resolve => setTimeout(resolve, 0));
    calls.length = 0;
    fitBtn.listeners.get('click')({ preventDefault() {} });
    const fitCall = calls.find(call => call[0] === 'SetViewport');
    assert.ok(fitCall);
    assert.equal(fitCall[4], -1);

    await new Promise(resolve => setTimeout(resolve, 0));
    calls.length = 0;
    numberInput.value = '7.5';
    numberInput.listeners.get('change')();
    const exactCall = calls.find(call => call[0] === 'SetViewport');
    assert.ok(exactCall);
    assert.equal(exactCall[4], 7.5);

    renderer.disposeCanvas(canvas);
});

test('dragging gesture continues smoothly across asynchronous frame arrival without snapping back', async () => {
    const canvas = new Canvas();
    const calls = [];
    renderer.beginFrame(canvas, 1);
    await renderer.drawWorld(canvas, stream(20), 200, 150, { ...frame(), mapWidth: 4096, mapHeight: 4096 }, 1);
    renderer.attachViewport(canvas, { clientWidth: 800, clientHeight: 600 },
        { invokeMethodAsync: (...args) => { calls.push(args); return Promise.resolve(); } });

    const event = { pointerId: 1, pointerType: 'mouse', button: 0, clientX: 100, clientY: 100, preventDefault() {} };
    canvas.listeners.get('pointerdown')(event);
    canvas.listeners.get('pointermove')({ ...event, clientX: 140, clientY: 100 });

    assert.equal(canvas.classList.hasPanning, undefined);

    // Frame 2 arrives while drag is still active
    renderer.beginFrame(canvas, 2);
    const frame2 = {
        ...frame(),
        mapWidth: 4096, mapHeight: 4096,
        centerX: 2080, centerY: 1975,
        region: { x: 1980, y: 1900, width: 200, height: 150, stride: 1 }
    };
    await renderer.drawWorld(canvas, stream(25), 200, 150, frame2, 2, 1);

    // Continue dragging further
    canvas.listeners.get('pointermove')({ ...event, clientX: 180, clientY: 100 });
    await new Promise(resolve => setTimeout(resolve, 0));
    canvas.listeners.get('pointerup')({ ...event, clientX: 180, clientY: 100 });

    const lastCall = calls[calls.length - 1];
    assert.ok(lastCall);
    assert.equal(lastCall[0], 'SetViewport');
    // Total drag was (180 - 100) * 2 = 160 CSS pixels = 40 tiles at zoom 4. CenterX started at 2100 -> 2060.
    assert.equal(lastCall[2], 2060);
    renderer.disposeCanvas(canvas);
});

test('downloadStream converts arrayBuffer to object URL and triggers anchor download', async () => {
    let clicked = false;
    let removed = false;
    let appended = false;
    let downloadHref = '';
    let downloadName = '';
    const fakeAnchor = {
        set href(val) { downloadHref = val; },
        set download(val) { downloadName = val; },
        click() { clicked = true; },
        remove() { removed = true; }
    };
    const originalDocument = globalThis.document;
    const originalCreateObjectURL = URL.createObjectURL;
    const originalRevokeObjectURL = URL.revokeObjectURL;

    try {
        URL.createObjectURL = () => 'blob:http://localhost/fake-uuid';
        URL.revokeObjectURL = () => {};
        globalThis.document = {
            createElement: tag => tag === 'a' ? fakeAnchor : {},
            body: { appendChild: el => { if (el === fakeAnchor) appended = true; } }
        };

        const testData = new Uint8Array([1, 2, 3, 4]).buffer;
        await renderer.downloadStream('test-world.pworld', { arrayBuffer: async () => testData });

        assert.equal(appended, true);
        assert.equal(clicked, true);
        assert.equal(removed, true);
        assert.equal(downloadHref, 'blob:http://localhost/fake-uuid');
        assert.equal(downloadName, 'test-world.pworld');
    } finally {
        globalThis.document = originalDocument;
        URL.createObjectURL = originalCreateObjectURL;
        URL.revokeObjectURL = originalRevokeObjectURL;
    }
});
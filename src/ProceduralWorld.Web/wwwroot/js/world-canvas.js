const canvases = new WeakMap();
const maxCanvasEdge = 1400;

function stateFor(canvas) {
    let state = canvases.get(canvas);
    if (!state) {
        state = { latestRequest: 0, frameId: 0, frame: null, scratch: null, disposed: false };
        canvases.set(canvas, state);
    }
    return state;
}

export function beginFrame(canvas, requestId) {
    if (!canvas) return;
    const state = stateFor(canvas);
    state.latestRequest = Math.max(state.latestRequest, requestId);
}

export function viewportSize(viewport) {
    return {
        width: Math.max(1, Math.min(maxCanvasEdge, Math.floor(viewport.clientWidth))),
        height: Math.max(1, Math.min(maxCanvasEdge, Math.floor(viewport.clientHeight)))
    };
}

function paint(canvas, state, dragX = 0, dragY = 0) {
    const frame = state.frame;
    const context = canvas.getContext('2d');
    context.imageSmoothingEnabled = false;
    context.clearRect(0, 0, canvas.width, canvas.height);
    context.drawImage(state.scratch, frame.offsetX + dragX, frame.offsetY + dragY,
        state.scratch.width * frame.displayScale, state.scratch.height * frame.displayScale);
}

export async function drawWorld(canvas, streamRef, width, height, frame, requestId) {
    if (!canvas) return false;
    const state = stateFor(canvas);
    if (state.disposed || requestId !== state.latestRequest) return false;
    if (![width, height, frame.canvasWidth, frame.canvasHeight].every(value =>
        Number.isInteger(value) && value > 0 && value <= maxCanvasEdge) ||
        !Number.isFinite(frame.displayScale) || frame.displayScale <= 0 ||
        !Number.isFinite(frame.offsetX) || !Number.isFinite(frame.offsetY) ||
        frame.offsetX < 0 || frame.offsetY < 0 ||
        frame.offsetX + width * frame.displayScale > frame.canvasWidth + 0.001 ||
        frame.offsetY + height * frame.displayScale > frame.canvasHeight + 0.001) {
        throw new RangeError('Map frame exceeds the canvas budget.');
    }

    const buffer = await streamRef.arrayBuffer();
    if (state.disposed || requestId !== state.latestRequest) return false;
    if (buffer.byteLength !== width * height * 4) throw new RangeError('Pixel buffer does not match the map frame.');
    state.cancelGesture?.(false);
    if (!state.scratch || state.scratch.width !== width || state.scratch.height !== height) {
        state.scratch = new OffscreenCanvas(width, height);
    }
    const pixels = new ImageData(new Uint8ClampedArray(buffer), width, height);
    state.scratch.getContext('2d').putImageData(pixels, 0, 0);
    if (canvas.width !== frame.canvasWidth) canvas.width = frame.canvasWidth;
    if (canvas.height !== frame.canvasHeight) canvas.height = frame.canvasHeight;
    state.frame = frame;
    state.frameId = requestId;
    paint(canvas, state);
    canvas.dataset.frameId = String(requestId);
    canvas.dataset.regionX = String(frame.region.x);
    canvas.dataset.regionY = String(frame.region.y);
    canvas.dataset.regionWidth = String(frame.region.width);
    canvas.dataset.regionHeight = String(frame.region.height);
    canvas.dataset.stride = String(frame.region.stride);
    canvas.dataset.zoom = String(frame.zoom);
    return true;
}

export function attachViewport(canvas, viewport, reference) {
    const state = stateFor(canvas);
    state.cleanup?.();
    let drag = null;
    let hoverTimer = 0;
    let resizeTimer = 0;
    let wheelTimer = 0;
    let pendingHover = null;
    let pendingWheel = null;
    let size = viewportSize(viewport);
    const listeners = [];
    const interactive = () => state.frame && !state.disposed && canvas.dataset.generating !== 'true';

    function invoke(method, ...args) {
        if (state.disposed) return;
        reference.invokeMethodAsync(method, ...args).catch(error => {
            if (!state.disposed) console.error('Map interaction failed.', error);
        });
    }

    function point(event) {
        const bounds = canvas.getBoundingClientRect();
        return {
            x: (event.clientX - bounds.left) * canvas.width / bounds.width,
            y: (event.clientY - bounds.top) * canvas.height / bounds.height,
            clientX: event.clientX,
            clientY: event.clientY
        };
    }

    function inspect(position, frameId = state.frameId) {
        invoke('InspectViewport', frameId, position.x, position.y, position.clientX, position.clientY);
    }

    function clearHover() {
        clearTimeout(hoverTimer);
        hoverTimer = 0;
        pendingHover = null;
        invoke('ClearViewportInspection');
    }

    function navigate(action, position) {
        if (!interactive()) return;
        clearHover();
        invoke('NavigateViewport', state.frameId, action, position.x, position.y);
    }

    function cancelGesture(restore = true) {
        const previous = drag;
        drag = null;
        canvas.classList.remove('panning');
        if (previous && canvas.hasPointerCapture?.(previous.id)) canvas.releasePointerCapture(previous.id);
        if (restore && state.frame && !state.disposed) paint(canvas, state);
    }
    state.cancelGesture = cancelGesture;

    function onPointerDown(event) {
        if (!interactive() || drag || (event.button !== 0 && event.button !== 1)) return;
        canvas.focus({ preventScroll: true });
        const start = point(event);
        drag = { id: event.pointerId, start, frameId: state.frameId, moved: false };
        canvas.setPointerCapture(event.pointerId);
        event.preventDefault();
    }

    function onPointerMove(event) {
        if (!interactive()) return;
        const position = point(event);
        if (drag) {
            if (drag.id !== event.pointerId || drag.frameId !== state.frameId) return;
            const deltaX = position.x - drag.start.x;
            const deltaY = position.y - drag.start.y;
            if (Math.hypot(deltaX, deltaY) >= 3) drag.moved = true;
            if (drag.moved) {
                clearHover();
                if (state.frame.zoom > 0) {
                    canvas.classList.add('panning');
                    paint(canvas, state, deltaX, deltaY);
                }
            }
            return;
        }
        if (event.pointerType === 'touch') return;
        pendingHover = { position, frameId: state.frameId };
        if (!hoverTimer) hoverTimer = setTimeout(() => {
            hoverTimer = 0;
            if (pendingHover && interactive()) inspect(pendingHover.position, pendingHover.frameId);
            pendingHover = null;
        }, 32);
    }

    function onPointerUp(event) {
        if (!drag || drag.id !== event.pointerId) return;
        const previous = drag;
        const position = point(event);
        cancelGesture();
        if (!interactive() || previous.frameId !== state.frameId) return;
        if (previous.moved && state.frame.zoom > 0)
            navigate('pan', { x: position.x - previous.start.x, y: position.y - previous.start.y });
        else if (!previous.moved) inspect(position);
    }

    function onWheel(event) {
        if (!interactive() || event.deltaY === 0) return;
        event.preventDefault();
        pendingWheel = { action: event.deltaY < 0 ? 'zoom-in' : 'zoom-out', position: point(event), frameId: state.frameId };
        if (!wheelTimer) wheelTimer = setTimeout(() => {
            wheelTimer = 0;
            if (pendingWheel && pendingWheel.frameId === state.frameId) navigate(pendingWheel.action, pendingWheel.position);
            pendingWheel = null;
        }, 32);
    }

    function onKeyDown(event) {
        if (!interactive()) return;
        const center = { x: canvas.width / 2, y: canvas.height / 2 };
        const moves = {
            ArrowLeft: { x: canvas.width * 0.25, y: 0 },
            ArrowRight: { x: -canvas.width * 0.25, y: 0 },
            ArrowUp: { x: 0, y: canvas.height * 0.25 },
            ArrowDown: { x: 0, y: -canvas.height * 0.25 }
        };
        if (moves[event.key]) navigate('pan', moves[event.key]);
        else if (event.key === '+' || event.key === '=') navigate('zoom-in', center);
        else if (event.key === '-') navigate('zoom-out', center);
        else if (event.key === 'Home') navigate('fit', center);
        else return;
        event.preventDefault();
    }

    function listen(name, handler, options) {
        canvas.addEventListener(name, handler, options);
        listeners.push(() => canvas.removeEventListener(name, handler, options));
    }

    listen('pointerdown', onPointerDown);
    listen('pointermove', onPointerMove);
    listen('pointerup', onPointerUp);
    listen('pointercancel', () => cancelGesture());
    listen('lostpointercapture', () => { if (drag) cancelGesture(); });
    listen('pointerleave', event => { if (!drag && event.pointerType !== 'touch') clearHover(); });
    listen('dblclick', event => { event.preventDefault(); navigate('zoom-in', point(event)); });
    listen('wheel', onWheel, { passive: false });
    listen('keydown', onKeyDown);

    const observer = new ResizeObserver(() => {
        clearTimeout(resizeTimer);
        resizeTimer = setTimeout(() => {
            const next = viewportSize(viewport);
            if (next.width === size.width && next.height === size.height) return;
            size = next;
            invoke('ViewportResized', next.width, next.height);
        }, 80);
    });
    observer.observe(viewport);
    state.cleanup = () => {
        cancelGesture(false);
        clearTimeout(hoverTimer);
        clearTimeout(resizeTimer);
        clearTimeout(wheelTimer);
        observer.disconnect();
        listeners.forEach(remove => remove());
        state.cancelGesture = null;
    };
    return size;
}

export function disposeCanvas(canvas) {
    const state = canvases.get(canvas);
    if (!state) return;
    state.disposed = true;
    state.cleanup?.();
    canvases.delete(canvas);
}

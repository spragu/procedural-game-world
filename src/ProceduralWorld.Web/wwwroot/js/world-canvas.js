const canvases = new WeakMap();
const maxCanvasEdge = 1400;
const maxZoom = 16;

function stateFor(canvas) {
    let state = canvases.get(canvas);
    if (!state) {
        state = {
            latestRequest: 0,
            frameId: 0,
            frame: null,
            scratch: null,
            overviewScratch: null,
            overviewFrame: null,
            disposed: false,
            camera: { centerX: 0, centerY: 0, zoom: -1 },
            controls: null,
            cleanup: null,
            cancelGesture: null,
            updateControls: null,
            isGesturing: null
        };
        canvases.set(canvas, state);
    }
    return state;
}

function clamp(val, min, max) {
    return Math.max(min, Math.min(max, val));
}

function getFitScale(frame) {
    const mapWidth = frame.mapWidth || (frame.region.x + frame.region.width);
    const mapHeight = frame.mapHeight || (frame.region.y + frame.region.height);
    return Math.min(frame.canvasWidth / mapWidth, frame.canvasHeight / mapHeight);
}

function calculatePan(frame, camera, dragX, dragY) {
    if (camera.zoom < 0) return { ...camera };
    const frameCenterX = Number.isFinite(frame.centerX) ? frame.centerX : (frame.region.x + frame.region.width * 0.5);
    const frameCenterY = Number.isFinite(frame.centerY) ? frame.centerY : (frame.region.y + frame.region.height * 0.5);
    const camCenterX = Number.isFinite(camera.centerX) ? camera.centerX : frameCenterX;
    const camCenterY = Number.isFinite(camera.centerY) ? camera.centerY : frameCenterY;
    const mapWidth = frame.mapWidth || (frame.region.x + frame.region.width);
    const mapHeight = frame.mapHeight || (frame.region.y + frame.region.height);
    const tileScale = 1.0 / camera.zoom;

    const visibleWidth = Math.min(mapWidth, frame.canvasWidth / camera.zoom);
    const visibleHeight = Math.min(mapHeight, frame.canvasHeight / camera.zoom);

    let left = camCenterX - visibleWidth * 0.5 - dragX * tileScale;
    let top = camCenterY - visibleHeight * 0.5 - dragY * tileScale;

    left = clamp(left, 0, Math.max(0, mapWidth - visibleWidth));
    top = clamp(top, 0, Math.max(0, mapHeight - visibleHeight));

    return {
        centerX: left + visibleWidth * 0.5,
        centerY: top + visibleHeight * 0.5,
        zoom: camera.zoom
    };
}

function calculateZoomAt(frame, camera, canvasX, canvasY, nextZoom) {
    const frameCenterX = Number.isFinite(frame.centerX) ? frame.centerX : (frame.region.x + frame.region.width * 0.5);
    const frameCenterY = Number.isFinite(frame.centerY) ? frame.centerY : (frame.region.y + frame.region.height * 0.5);
    const camCenterX = Number.isFinite(camera.centerX) ? camera.centerX : frameCenterX;
    const camCenterY = Number.isFinite(camera.centerY) ? camera.centerY : frameCenterY;
    const mapWidth = frame.mapWidth || (frame.region.x + frame.region.width);
    const mapHeight = frame.mapHeight || (frame.region.y + frame.region.height);
    const fitScale = getFitScale(frame);

    if (nextZoom < 0) {
        return {
            centerX: mapWidth * 0.5,
            centerY: mapHeight * 0.5,
            zoom: -1
        };
    }

    nextZoom = clamp(nextZoom, fitScale, maxZoom);
    const baseZoom = camera.zoom > 0 ? camera.zoom : fitScale;

    const visW = Math.min(mapWidth, frame.canvasWidth / baseZoom);
    const visH = Math.min(mapHeight, frame.canvasHeight / baseZoom);
    const left = clamp(camCenterX - visW * 0.5, 0, Math.max(0, mapWidth - visW));
    const top = clamp(camCenterY - visH * 0.5, 0, Math.max(0, mapHeight - visH));
    const offX = (frame.canvasWidth - visW * baseZoom) * 0.5;
    const offY = (frame.canvasHeight - visH * baseZoom) * 0.5;

    const tileX = clamp(left + (canvasX - offX) / baseZoom, 0, mapWidth);
    const tileY = clamp(top + (canvasY - offY) / baseZoom, 0, mapHeight);

    const nextVisW = Math.min(mapWidth, frame.canvasWidth / nextZoom);
    const nextVisH = Math.min(mapHeight, frame.canvasHeight / nextZoom);
    const nextOffX = (frame.canvasWidth - nextVisW * nextZoom) * 0.5;
    const nextOffY = (frame.canvasHeight - nextVisH * nextZoom) * 0.5;

    let nextLeft = tileX - (canvasX - nextOffX) / nextZoom;
    let nextTop = tileY - (canvasY - nextOffY) / nextZoom;

    nextLeft = clamp(nextLeft, 0, Math.max(0, mapWidth - nextVisW));
    nextTop = clamp(nextTop, 0, Math.max(0, mapHeight - nextVisH));

    return {
        centerX: nextLeft + nextVisW * 0.5,
        centerY: nextTop + nextVisH * 0.5,
        zoom: nextZoom
    };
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

function paint(canvas, state) {
    if (!state.frame || !state.scratch) return;
    const context = canvas.getContext('2d');
    context.imageSmoothingEnabled = false;
    context.clearRect(0, 0, canvas.width, canvas.height);

    const frame = state.frame;
    const camera = state.camera;
    const frameCenterX = Number.isFinite(frame.centerX) ? frame.centerX : (frame.region.x + frame.region.width * 0.5);
    const frameCenterY = Number.isFinite(frame.centerY) ? frame.centerY : (frame.region.y + frame.region.height * 0.5);
    const mapWidth = frame.mapWidth || (frame.region.x + frame.region.width);
    const mapHeight = frame.mapHeight || (frame.region.y + frame.region.height);
    const tileScale = frame.displayScale / frame.region.stride;

    let deltaX = 0;
    let deltaY = 0;
    let scaleRatio = 1;
    let anchorX = canvas.width * 0.5;
    let anchorY = canvas.height * 0.5;

    if (state.isGesturing?.()) {
        const camCenterX = Number.isFinite(camera.centerX) ? camera.centerX : frameCenterX;
        const camCenterY = Number.isFinite(camera.centerY) ? camera.centerY : frameCenterY;

        if (camera.zoom > 0 && frame.zoom > 0) {
            scaleRatio = camera.zoom / frame.zoom;
            const deltaTileX = camCenterX - frameCenterX;
            const deltaTileY = camCenterY - frameCenterY;
            deltaX = -deltaTileX * tileScale * scaleRatio;
            deltaY = -deltaTileY * tileScale * scaleRatio;
        } else if (frame.zoom < 0 && camera.zoom > 0) {
            const fitScale = frame.displayScale / frame.region.stride;
            scaleRatio = camera.zoom / fitScale;
            const deltaTileX = camCenterX - mapWidth * 0.5;
            const deltaTileY = camCenterY - mapHeight * 0.5;
            deltaX = -deltaTileX * fitScale * scaleRatio;
            deltaY = -deltaTileY * fitScale * scaleRatio;
        }
    }

    if (state.overviewScratch) {
        let worldX, worldY, worldW, worldH;
        if (frame.zoom < 0) {
            worldX = frame.offsetX;
            worldY = frame.offsetY;
            worldW = frame.region.pixelWidth * frame.displayScale;
            worldH = frame.region.pixelHeight * frame.displayScale;
        } else {
            worldX = frame.offsetX - frame.region.x * tileScale;
            worldY = frame.offsetY - frame.region.y * tileScale;
            worldW = mapWidth * tileScale;
            worldH = mapHeight * tileScale;
        }
        const drawWorldX = anchorX + (worldX - anchorX) * scaleRatio + deltaX;
        const drawWorldY = anchorY + (worldY - anchorY) * scaleRatio + deltaY;
        const drawWorldW = worldW * scaleRatio;
        const drawWorldH = worldH * scaleRatio;
        context.drawImage(state.overviewScratch, drawWorldX, drawWorldY, drawWorldW, drawWorldH);
    }

    const cropX = frame.offsetX;
    const cropY = frame.offsetY;
    const cropW = state.scratch.width * frame.displayScale;
    const cropH = state.scratch.height * frame.displayScale;

    const drawCropX = anchorX + (cropX - anchorX) * scaleRatio + deltaX;
    const drawCropY = anchorY + (cropY - anchorY) * scaleRatio + deltaY;
    const drawCropW = cropW * scaleRatio;
    const drawCropH = cropH * scaleRatio;

    context.drawImage(state.scratch, drawCropX, drawCropY, drawCropW, drawCropH);
}

export async function stageOverview(canvas, streamRef, width, height, overviewFrame, requestId) {
    if (!canvas) return;
    const state = stateFor(canvas);
    if (state.disposed) return;
    const buffer = await streamRef.arrayBuffer();
    if (state.disposed) return;
    if (buffer.byteLength !== width * height * 4) return;
    if (!state.overviewScratch || state.overviewScratch.width !== width || state.overviewScratch.height !== height) {
        state.overviewScratch = new OffscreenCanvas(width, height);
    }
    const pixels = new ImageData(new Uint8ClampedArray(buffer), width, height);
    state.overviewScratch.getContext('2d').putImageData(pixels, 0, 0);
    state.overviewFrame = overviewFrame;
    if (state.frame) {
        paint(canvas, state);
    }
}

export async function drawWorld(canvas, streamRef, width, height, frame, requestId, navigationId = 0) {
    if (!canvas) return false;
    const state = stateFor(canvas);
    if (state.disposed || requestId !== state.latestRequest) return false;
    if (![width, height, frame.canvasWidth, frame.canvasHeight].every(value =>
        Number.isInteger(value) && value > 0 && value <= maxCanvasEdge) ||
        !Number.isFinite(frame.displayScale) || frame.displayScale <= 0 ||
        !Number.isFinite(frame.offsetX) || !Number.isFinite(frame.offsetY) ||
        frame.offsetX < -frame.displayScale - 2 || frame.offsetY < -frame.displayScale - 2 ||
        frame.offsetX > frame.canvasWidth || frame.offsetY > frame.canvasHeight) {
        throw new RangeError('Map frame exceeds the canvas budget.');
    }

    const buffer = await streamRef.arrayBuffer();
    if (state.disposed || requestId !== state.latestRequest) return false;
    if (buffer.byteLength !== width * height * 4) throw new RangeError('Pixel buffer does not match the map frame.');
    if (!state.scratch || state.scratch.width !== width || state.scratch.height !== height) {
        state.scratch = new OffscreenCanvas(width, height);
    }
    const pixels = new ImageData(new Uint8ClampedArray(buffer), width, height);
    state.scratch.getContext('2d').putImageData(pixels, 0, 0);
    if (canvas.width !== frame.canvasWidth) canvas.width = frame.canvasWidth;
    if (canvas.height !== frame.canvasHeight) canvas.height = frame.canvasHeight;
    state.frame = frame;
    state.frameId = requestId;

    const frameCenterX = Number.isFinite(frame.centerX) ? frame.centerX : (frame.region.x + frame.region.width * 0.5);
    const frameCenterY = Number.isFinite(frame.centerY) ? frame.centerY : (frame.region.y + frame.region.height * 0.5);

    if (!state.isGesturing?.()) {
        state.camera.centerX = frameCenterX;
        state.camera.centerY = frameCenterY;
        state.camera.zoom = frame.zoom;
        state.updateControls?.();
    }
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

export function attachViewport(canvas, viewport, reference, controls = null) {
    const state = stateFor(canvas);
    state.cleanup?.();
    state.controls = controls;

    let drag = null;
    let pinch = null;
    const activePointers = new Map();
    let navCounter = 0;
    let inFlight = false;
    let navTimer = 0;
    let lastSentCamera = null;
    let hoverTimer = 0;
    let resizeTimer = 0;
    let wheelTimer = 0;
    let pendingHover = null;
    let pendingWheel = null;
    let size = viewportSize(viewport);
    const listeners = [];
    const interactive = () => state.frame && !state.disposed && canvas.dataset.generating !== 'true';

    state.isGesturing = () => (drag && drag.moved) || Boolean(pinch);

    function updateControls() {
        if (!controls || !state.frame) return;
        const range = controls.querySelector('[data-zoom-range]');
        const input = controls.querySelector('[data-zoom-input]');
        const fitScale = getFitScale(state.frame);
        const curZoom = state.camera.zoom > 0 ? state.camera.zoom : (state.frame.zoom > 0 ? state.frame.zoom : fitScale);
        const activeEl = typeof document !== 'undefined' ? document.activeElement : null;

        if (range && activeEl !== range) {
            if (state.camera.zoom < 0) {
                range.value = '0';
            } else {
                const ratio = Math.max(1.0001, maxZoom / fitScale);
                const t = Math.log(curZoom / fitScale) / Math.log(ratio);
                range.value = String(Math.round(clamp(t, 0, 1) * 1000));
            }
        }
        if (input && activeEl !== input) {
            input.value = curZoom.toFixed(2);
        }
    }
    state.updateControls = updateControls;

    if (state.frame) {
        state.camera.centerX = Number.isFinite(state.frame.centerX) ? state.frame.centerX : (state.frame.region.x + state.frame.region.width * 0.5);
        state.camera.centerY = Number.isFinite(state.frame.centerY) ? state.frame.centerY : (state.frame.region.y + state.frame.region.height * 0.5);
        state.camera.zoom = state.frame.zoom;
        updateControls();
    }

    function invoke(method, ...args) {
        if (state.disposed) return Promise.resolve(false);
        return reference.invokeMethodAsync(method, ...args).catch(error => {
            if (!state.disposed) console.error('Map interaction failed.', error);
            return false;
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

    function sendViewportUpdate() {
        if (state.disposed || inFlight || !state.frame || canvas.dataset.generating === 'true') {
            return;
        }

        const cam = state.camera;
        if (lastSentCamera) {
            const zoomMatches = (cam.zoom < 0 && lastSentCamera.zoom < 0) || Math.abs(cam.zoom - lastSentCamera.zoom) < 0.0001;
            const centerMatches = Math.abs(cam.centerX - lastSentCamera.centerX) < 0.001 && Math.abs(cam.centerY - lastSentCamera.centerY) < 0.001;
            if (zoomMatches && centerMatches) return;
        } else {
            const frame = state.frame;
            const zoomMatches = (cam.zoom < 0 && frame.zoom < 0) || Math.abs(cam.zoom - frame.zoom) < 0.0001;
            const centerMatches = Math.abs(cam.centerX - frame.centerX) < 0.001 && Math.abs(cam.centerY - frame.centerY) < 0.001;
            if (zoomMatches && centerMatches) return;
        }

        inFlight = true;
        const navId = ++navCounter;
        const currentFrameId = state.frameId;
        lastSentCamera = { centerX: cam.centerX, centerY: cam.centerY, zoom: cam.zoom };

        invoke('SetViewport', currentFrameId, cam.centerX, cam.centerY, cam.zoom, navId)
            .then(() => {
                inFlight = false;
                if (state.disposed) return;
                const latestCam = state.camera;
                const stillDiffers = (latestCam.zoom < 0 !== lastSentCamera.zoom < 0) ||
                    Math.abs(latestCam.zoom - lastSentCamera.zoom) >= 0.0001 ||
                    Math.abs(latestCam.centerX - lastSentCamera.centerX) >= 0.001 ||
                    Math.abs(latestCam.centerY - lastSentCamera.centerY) >= 0.001;

                if (stillDiffers) {
                    requestViewportUpdate(true);
                }
            })
            .catch(() => {
                inFlight = false;
            });
    }

    function requestViewportUpdate(immediate = false, delayMs = 50) {
        if (!state.frame || state.disposed || canvas.dataset.generating === 'true') return;
        clearTimeout(navTimer);
        if (immediate && !inFlight) {
            navTimer = 0;
            sendViewportUpdate();
        } else {
            navTimer = setTimeout(() => {
                navTimer = 0;
                sendViewportUpdate();
            }, delayMs);
        }
    }

    function cancelGesture(restore = true) {
        const previous = drag;
        drag = null;
        pinch = null;
        activePointers.clear();
        canvas.classList.remove('panning');
        if (previous && canvas.hasPointerCapture?.(previous.id)) {
            try { canvas.releasePointerCapture(previous.id); } catch (_) {}
        }
        if (restore && state.frame && !state.disposed) {
            state.camera.centerX = state.frame.centerX;
            state.camera.centerY = state.frame.centerY;
            state.camera.zoom = state.frame.zoom;
            paint(canvas, state);
            updateControls();
        }
    }
    state.cancelGesture = cancelGesture;

    function onPointerDown(event) {
        if (!interactive() || (event.button !== 0 && event.button !== 1)) return;
        canvas.focus({ preventScroll: true });
        const p = point(event);
        activePointers.set(event.pointerId, p);

        if (activePointers.size === 1) {
            drag = { id: event.pointerId, start: p, startCamera: { ...state.camera }, moved: false };
            canvas.setPointerCapture(event.pointerId);
        } else if (activePointers.size === 2) {
            canvas.classList.remove('panning');
            const [p1, p2] = Array.from(activePointers.values());
            pinch = {
                startDistance: Math.hypot(p2.x - p1.x, p2.y - p1.y),
                startCenter: { x: (p1.x + p2.x) * 0.5, y: (p1.y + p2.y) * 0.5 },
                startCamera: { ...state.camera }
            };
        }
        event.preventDefault();
    }

    function onPointerMove(event) {
        if (!interactive()) return;
        const p = point(event);
        if (activePointers.has(event.pointerId)) {
            activePointers.set(event.pointerId, p);
        }

        if (pinch && activePointers.size >= 2) {
            const [p1, p2] = Array.from(activePointers.values());
            const curDist = Math.hypot(p2.x - p1.x, p2.y - p1.y);
            const curCenter = { x: (p1.x + p2.x) * 0.5, y: (p1.y + p2.y) * 0.5 };
            if (pinch.startDistance > 0) {
                const scale = curDist / pinch.startDistance;
                const fitScale = getFitScale(state.frame);
                const baseZoom = pinch.startCamera.zoom > 0 ? pinch.startCamera.zoom : fitScale;
                const nextZoom = clamp(baseZoom * scale, fitScale, maxZoom);
                const zoomed = calculateZoomAt(state.frame, pinch.startCamera, pinch.startCenter.x, pinch.startCenter.y, nextZoom);
                const dragX = curCenter.x - pinch.startCenter.x;
                const dragY = curCenter.y - pinch.startCenter.y;
                state.camera = calculatePan(state.frame, zoomed, dragX, dragY);
                clearHover();
                paint(canvas, state);
                updateControls();
                requestViewportUpdate(false, 80);
            }
            return;
        }

        if (drag && drag.id === event.pointerId) {
            const deltaX = p.x - drag.start.x;
            const deltaY = p.y - drag.start.y;
            if (!drag.moved && Math.hypot(deltaX, deltaY) >= 3) {
                drag.moved = true;
            }
            if (drag.moved) {
                clearHover();
                if (state.camera.zoom > 0 || state.frame.zoom > 0) {
                    canvas.classList.add('panning');
                    state.camera = calculatePan(state.frame, drag.startCamera, deltaX, deltaY);
                    paint(canvas, state);
                    requestViewportUpdate(false, 100);
                }
            }
            return;
        }

        if (event.pointerType === 'touch') return;
        pendingHover = { position: p, frameId: state.frameId };
        if (!hoverTimer) {
            hoverTimer = setTimeout(() => {
                hoverTimer = 0;
                if (pendingHover && interactive()) inspect(pendingHover.position, pendingHover.frameId);
                pendingHover = null;
            }, 32);
        }
    }

    function onPointerUp(event) {
        activePointers.delete(event.pointerId);
        if (pinch && activePointers.size < 2) {
            pinch = null;
            requestViewportUpdate(true);
            if (activePointers.size === 1) {
                const [id, remainingPoint] = Array.from(activePointers.entries())[0];
                drag = { id, start: remainingPoint, startCamera: { ...state.camera }, moved: true };
            }
            return;
        }

        if (!drag || drag.id !== event.pointerId) return;
        const previous = drag;
        const p = point(event);
        drag = null;
        canvas.classList.remove('panning');
        if (canvas.hasPointerCapture?.(previous.id)) {
            try { canvas.releasePointerCapture(previous.id); } catch (_) {}
        }

        if (!interactive()) return;
        if (previous.moved) {
            requestViewportUpdate(true);
        } else {
            inspect(p);
        }
    }

    function onWheel(event) {
        if (!interactive() || event.deltaY === 0) return;
        event.preventDefault();
        clearHover();

        const pos = point(event);
        const fitScale = getFitScale(state.frame);
        const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;

        const factor = Math.exp(-event.deltaY * 0.002);
        let nextZoom = curZoom * factor;
        if (nextZoom <= fitScale * 1.02 && event.deltaY > 0) {
            nextZoom = -1;
        } else {
            nextZoom = clamp(nextZoom, fitScale, maxZoom);
        }

        state.camera = calculateZoomAt(state.frame, state.camera, pos.x, pos.y, nextZoom);
        paint(canvas, state);
        updateControls();

        pendingWheel = { frameId: state.frameId };
        clearTimeout(wheelTimer);
        wheelTimer = setTimeout(() => {
            wheelTimer = 0;
            if (pendingWheel && pendingWheel.frameId === state.frameId) {
                requestViewportUpdate(true);
            }
            pendingWheel = null;
        }, 32);
    }

    function onKeyDown(event) {
        if (!interactive()) return;
        const center = { x: canvas.width * 0.5, y: canvas.height * 0.5 };
        const panFactor = event.shiftKey ? 0.25 : 0.05;
        const moves = {
            ArrowLeft: { x: canvas.width * panFactor, y: 0 },
            ArrowRight: { x: -canvas.width * panFactor, y: 0 },
            ArrowUp: { x: 0, y: canvas.height * panFactor },
            ArrowDown: { x: 0, y: -canvas.height * panFactor }
        };

        if (moves[event.key]) {
            state.camera = calculatePan(state.frame, state.camera, moves[event.key].x, moves[event.key].y);
            paint(canvas, state);
            requestViewportUpdate(true);
        } else if (event.key === '+' || event.key === '=') {
            const fitScale = getFitScale(state.frame);
            const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;
            const nextZoom = clamp(curZoom * 1.25, fitScale, maxZoom);
            state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, nextZoom);
            paint(canvas, state);
            updateControls();
            requestViewportUpdate(true);
        } else if (event.key === '-') {
            const fitScale = getFitScale(state.frame);
            const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;
            if (curZoom / 1.25 <= fitScale * 1.05) {
                const mapWidth = state.frame.mapWidth || (state.frame.region.x + state.frame.region.width);
                const mapHeight = state.frame.mapHeight || (state.frame.region.y + state.frame.region.height);
                state.camera = { centerX: mapWidth * 0.5, centerY: mapHeight * 0.5, zoom: -1 };
            } else {
                state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, curZoom / 1.25);
            }
            paint(canvas, state);
            updateControls();
            requestViewportUpdate(true);
        } else if (event.key === 'Home') {
            const mapWidth = state.frame.mapWidth || (state.frame.region.x + state.frame.region.width);
            const mapHeight = state.frame.mapHeight || (state.frame.region.y + state.frame.region.height);
            state.camera = { centerX: mapWidth * 0.5, centerY: mapHeight * 0.5, zoom: -1 };
            paint(canvas, state);
            updateControls();
            requestViewportUpdate(true);
        } else {
            return;
        }
        event.preventDefault();
    }

    function wireControls() {
        if (!controls) return;
        const fitBtn = controls.querySelector('[data-map-action="fit"]');
        const zoomOutBtn = controls.querySelector('[data-map-action="zoom-out"]');
        const zoomInBtn = controls.querySelector('[data-map-action="zoom-in"]');
        const zoomRange = controls.querySelector('[data-zoom-range]');
        const zoomInput = controls.querySelector('[data-zoom-input]');

        if (fitBtn) {
            const onFit = e => {
                e.preventDefault();
                if (!interactive()) return;
                const mapWidth = state.frame.mapWidth || (state.frame.region.x + state.frame.region.width);
                const mapHeight = state.frame.mapHeight || (state.frame.region.y + state.frame.region.height);
                state.camera = { centerX: mapWidth * 0.5, centerY: mapHeight * 0.5, zoom: -1 };
                paint(canvas, state);
                updateControls();
                requestViewportUpdate(true);
            };
            fitBtn.addEventListener('click', onFit);
            listeners.push(() => fitBtn.removeEventListener('click', onFit));
        }

        if (zoomInBtn) {
            const onZoomIn = e => {
                e.preventDefault();
                if (!interactive()) return;
                const center = { x: canvas.width * 0.5, y: canvas.height * 0.5 };
                const fitScale = getFitScale(state.frame);
                const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;
                const nextZoom = clamp(curZoom * 1.25, fitScale, maxZoom);
                state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, nextZoom);
                paint(canvas, state);
                updateControls();
                requestViewportUpdate(true);
            };
            zoomInBtn.addEventListener('click', onZoomIn);
            listeners.push(() => zoomInBtn.removeEventListener('click', onZoomIn));
        }

        if (zoomOutBtn) {
            const onZoomOut = e => {
                e.preventDefault();
                if (!interactive()) return;
                const center = { x: canvas.width * 0.5, y: canvas.height * 0.5 };
                const fitScale = getFitScale(state.frame);
                const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;
                if (curZoom / 1.25 <= fitScale * 1.05) {
                    const mapWidth = state.frame.mapWidth || (state.frame.region.x + state.frame.region.width);
                    const mapHeight = state.frame.mapHeight || (state.frame.region.y + state.frame.region.height);
                    state.camera = { centerX: mapWidth * 0.5, centerY: mapHeight * 0.5, zoom: -1 };
                } else {
                    state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, curZoom / 1.25);
                }
                paint(canvas, state);
                updateControls();
                requestViewportUpdate(true);
            };
            zoomOutBtn.addEventListener('click', onZoomOut);
            listeners.push(() => zoomOutBtn.removeEventListener('click', onZoomOut));
        }

        if (zoomRange) {
            const onRangeInput = () => {
                if (!interactive()) return;
                const fitScale = getFitScale(state.frame);
                const val = Number(zoomRange.value);
                const center = { x: canvas.width * 0.5, y: canvas.height * 0.5 };
                let nextZoom;
                if (val <= 0) {
                    nextZoom = -1;
                } else {
                    const ratio = Math.max(1.0001, maxZoom / fitScale);
                    const t = val / 1000;
                    nextZoom = fitScale * Math.pow(ratio, t);
                }
                state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, nextZoom);
                paint(canvas, state);
                if (zoomInput) zoomInput.value = (state.camera.zoom > 0 ? state.camera.zoom : fitScale).toFixed(2);
                requestViewportUpdate(false, 60);
            };
            const onRangeChange = () => {
                requestViewportUpdate(true);
            };
            zoomRange.addEventListener('input', onRangeInput);
            zoomRange.addEventListener('change', onRangeChange);
            listeners.push(() => {
                zoomRange.removeEventListener('input', onRangeInput);
                zoomRange.removeEventListener('change', onRangeChange);
            });
        }

        if (zoomInput) {
            const onInputChange = () => {
                if (!interactive()) return;
                const val = parseFloat(zoomInput.value);
                if (Number.isFinite(val) && val > 0) {
                    const fitScale = getFitScale(state.frame);
                    const nextZoom = clamp(val, fitScale, maxZoom);
                    const center = { x: canvas.width * 0.5, y: canvas.height * 0.5 };
                    state.camera = calculateZoomAt(state.frame, state.camera, center.x, center.y, nextZoom);
                    paint(canvas, state);
                    updateControls();
                    requestViewportUpdate(true);
                } else {
                    updateControls();
                }
            };
            const onInputKeyDown = e => {
                if (e.key === 'Enter') {
                    e.preventDefault();
                    zoomInput.blur();
                }
            };
            zoomInput.addEventListener('change', onInputChange);
            zoomInput.addEventListener('keydown', onInputKeyDown);
            listeners.push(() => {
                zoomInput.removeEventListener('change', onInputChange);
                zoomInput.removeEventListener('keydown', onInputKeyDown);
            });
        }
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
    listen('dblclick', event => {
        event.preventDefault();
        if (!interactive()) return;
        const pos = point(event);
        const fitScale = getFitScale(state.frame);
        const curZoom = state.camera.zoom > 0 ? state.camera.zoom : fitScale;
        const nextZoom = clamp(curZoom * 2, fitScale, maxZoom);
        state.camera = calculateZoomAt(state.frame, state.camera, pos.x, pos.y, nextZoom);
        paint(canvas, state);
        updateControls();
        requestViewportUpdate(true);
    });
    listen('wheel', onWheel, { passive: false });
    listen('keydown', onKeyDown);
    wireControls();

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
        clearTimeout(navTimer);
        observer.disconnect();
        listeners.forEach(remove => remove());
        state.cleanup = null;
        state.cancelGesture = null;
        state.updateControls = null;
        state.isGesturing = null;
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

export async function snapshotOverview(canvas, frameId) {
    const state = canvases.get(canvas);
    if (!state?.overviewScratch || state.disposed || state.frameId !== frameId) return null;
    const blob = await state.overviewScratch.convertToBlob({ type: 'image/png' });
    if (state.disposed || state.frameId !== frameId) return null;
    return await new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(reader.result);
        reader.onerror = () => reject(reader.error);
        reader.readAsDataURL(blob);
    });
}

export async function copyRecipeLink(url) {
    try {
        await navigator.clipboard.writeText(url);
        return true;
    } catch {
        return false;
    }
}

export async function downloadStream(filename, streamRef) {
    if (typeof window !== 'undefined' && typeof window.downloadStream === 'function' && window.downloadStream !== downloadStream) {
        return await window.downloadStream(filename, streamRef);
    }
    if (!streamRef) return;
    const arrayBuffer = await streamRef.arrayBuffer();
    const blob = new Blob([arrayBuffer], { type: 'application/octet-stream' });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = filename || 'world.pworld';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
}

if (typeof window !== 'undefined') {
    window.downloadStream = downloadStream;
}

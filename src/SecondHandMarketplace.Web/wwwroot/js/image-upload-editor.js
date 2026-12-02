/**
 * Re:Market Client-Side Image Upload Editor (Crop / Rotate / Flip / Compress)
 * Zero external dependency (HTML5 Canvas + Pointer Events + DataTransfer).
 *
 * Usage: add attribute `data-rm-image-editor` on any <input type="file">:
 *   data-editor-aspect="free|1:1|4:3|3:4|16:9"  (default: free)
 *   data-editor-max-width="1600"               (default: 1600)
 *   data-editor-quality="0.82"                 (default: 0.82)
 */
(function () {
    'use strict';

    if (window.__rmImageEditorInitialized) return;
    window.__rmImageEditorInitialized = true;

    const ASPECT_MAP = {
        'free': null,
        '1:1': 1,
        '4:3': 4 / 3,
        '3:4': 3 / 4,
        '16:9': 16 / 9
    };

    const STAGE_W = 520;
    const STAGE_H = 380;

    let modalEl = null;
    let canvas = null;
    let ctx = null;

    let activeInput = null;
    let queueFiles = [];
    let processedFiles = [];
    let currentIndex = 0;

    let img = null;
    let imgOriginalSize = 0;
    let rotation = 0;       // 0, 90, 180, 270
    let flipH = false;
    let flipV = false;
    let zoom = 1;
    let panX = 0;
    let panY = 0;
    let aspectKey = 'free';
    let quality = 0.82;
    let outputFormat = 'image/webp';
    let maxDimension = 1600;

    let isDragging = false;
    let dragStartX = 0;
    let dragStartY = 0;
    let dragOriginPanX = 0;
    let dragOriginPanY = 0;
    let estimateTimer = null;

    function formatBytes(bytes) {
        if (!bytes || bytes <= 0) return '0 B';
        if (bytes < 1024) return bytes + ' B';
        if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(1) + ' KB';
        return (bytes / (1024 * 1024)).toFixed(2) + ' MB';
    }

    function ensureModal() {
        if (modalEl) return modalEl;

        const wrap = document.createElement('div');
        wrap.className = 'rm-imged-backdrop';
        wrap.id = 'rmImageEditorModal';
        wrap.hidden = true;
        wrap.innerHTML = `
            <div class="rm-imged-modal" role="dialog" aria-modal="true" aria-labelledby="rmImgedTitle">
                <div class="rm-imged-header">
                    <h2 class="rm-imged-title" id="rmImgedTitle">
                        <i class="bi bi-crop text-primary"></i>
                        <span>Chỉnh sửa &amp; nén ảnh trước khi tải lên</span>
                        <span class="rm-imged-counter" id="rmImgedCounter" hidden>1 / 1</span>
                    </h2>
                    <button type="button" class="rm-imged-close" id="rmImgedCloseBtn" aria-label="Đóng">&times;</button>
                </div>

                <div class="rm-imged-body">
                    <div class="rm-imged-stage-wrap" id="rmImgedStageWrap">
                        <canvas class="rm-imged-canvas" id="rmImgedCanvas" width="${STAGE_W}" height="${STAGE_H}"></canvas>
                        <div class="rm-imged-stage-hint"><i class="bi bi-arrows-move me-1"></i>Kéo để căn chỉnh vùng cắt &middot; Cuộn chuột để phóng to</div>
                    </div>

                    <div class="rm-imged-controls">
                        <div>
                            <div class="rm-imged-group-label"><span>Tỷ lệ cắt (Crop)</span></div>
                            <div class="rm-imged-btn-row" id="rmImgedAspectRow">
                                <button type="button" class="rm-imged-chip" data-aspect="free">Tự do</button>
                                <button type="button" class="rm-imged-chip" data-aspect="1:1">1:1</button>
                                <button type="button" class="rm-imged-chip" data-aspect="4:3">4:3</button>
                                <button type="button" class="rm-imged-chip" data-aspect="3:4">3:4</button>
                                <button type="button" class="rm-imged-chip" data-aspect="16:9">16:9</button>
                            </div>
                        </div>

                        <div>
                            <div class="rm-imged-group-label"><span>Xoay &amp; Lật ảnh</span></div>
                            <div class="rm-imged-btn-row">
                                <button type="button" class="rm-imged-chip" id="rmImgedRotLeft" title="Xoay trái 90°"><i class="bi bi-arrow-counterclockwise"></i> -90°</button>
                                <button type="button" class="rm-imged-chip" id="rmImgedRotRight" title="Xoay phải 90°"><i class="bi bi-arrow-clockwise"></i> +90°</button>
                                <button type="button" class="rm-imged-chip" id="rmImgedFlipH" title="Lật ngang"><i class="bi bi-symmetry-vertical"></i></button>
                                <button type="button" class="rm-imged-chip" id="rmImgedFlipV" title="Lật dọc"><i class="bi bi-symmetry-horizontal"></i></button>
                                <button type="button" class="rm-imged-chip" id="rmImgedReset" title="Đặt lại">Đặt lại</button>
                            </div>
                        </div>

                        <div>
                            <div class="rm-imged-group-label">
                                <span>Phóng to (Zoom)</span>
                                <span id="rmImgedZoomVal">100%</span>
                            </div>
                            <input type="range" class="rm-imged-slider" id="rmImgedZoom" min="1" max="3" step="0.05" value="1" />
                        </div>

                        <div>
                            <div class="rm-imged-group-label">
                                <span>Chất lượng nén</span>
                                <span id="rmImgedQualityVal">82%</span>
                            </div>
                            <input type="range" class="rm-imged-slider" id="rmImgedQuality" min="0.45" max="0.95" step="0.05" value="0.82" />
                        </div>

                        <div>
                            <div class="rm-imged-group-label"><span>Định dạng xuất</span></div>
                            <div class="rm-imged-btn-row" id="rmImgedFormatRow">
                                <button type="button" class="rm-imged-chip is-active" data-format="image/webp">WebP (Nhẹ nhất)</button>
                                <button type="button" class="rm-imged-chip" data-format="image/jpeg">JPEG</button>
                            </div>
                        </div>

                        <div class="rm-imged-stats">
                            <div>Ảnh gốc: <strong id="rmImgedOrigSize">--</strong></div>
                            <div>Sau nén: <strong id="rmImgedEstSize">Đang tính...</strong> <span class="rm-imged-savings" id="rmImgedSavings"></span></div>
                            <div class="text-muted" id="rmImgedDimInfo" style="font-size:11px;"></div>
                        </div>
                    </div>
                </div>

                <div class="rm-imged-footer">
                    <div class="d-flex flex-wrap gap-2">
                        <button type="button" class="btn btn-outline-secondary btn-sm rounded-pill px-3" id="rmImgedCancelBtn">Hủy</button>
                        <button type="button" class="btn btn-outline-primary btn-sm rounded-pill px-3" id="rmImgedQuickAllBtn" hidden>
                            <i class="bi bi-lightning-charge me-1"></i>Nén nhanh tất cả ảnh còn lại
                        </button>
                    </div>
                    <div class="d-flex flex-wrap gap-2">
                        <button type="button" class="btn btn-outline-dark btn-sm rounded-pill px-3" id="rmImgedKeepOrigBtn">Giữ ảnh gốc</button>
                        <button type="button" class="btn btn-primary btn-sm rounded-pill px-4 fw-semibold" id="rmImgedApplyBtn">
                            <i class="bi bi-check2-circle me-1"></i><span id="rmImgedApplyLabel">Áp dụng ảnh</span>
                        </button>
                    </div>
                </div>
            </div>
        `;

        document.body.appendChild(wrap);
        modalEl = wrap;
        canvas = document.getElementById('rmImgedCanvas');
        ctx = canvas.getContext('2d');

        bindModalEvents();
        return modalEl;
    }

    function bindModalEvents() {
        document.getElementById('rmImgedCloseBtn').addEventListener('click', closeWithoutApply);
        document.getElementById('rmImgedCancelBtn').addEventListener('click', closeWithoutApply);

        document.getElementById('rmImgedAspectRow').addEventListener('click', (e) => {
            const btn = e.target.closest('[data-aspect]');
            if (!btn) return;
            aspectKey = btn.getAttribute('data-aspect');
            panX = 0;
            panY = 0;
            updateAspectChips();
            renderStage();
            scheduleEstimate();
        });

        document.getElementById('rmImgedFormatRow').addEventListener('click', (e) => {
            const btn = e.target.closest('[data-format]');
            if (!btn) return;
            outputFormat = btn.getAttribute('data-format');
            document.querySelectorAll('#rmImgedFormatRow .rm-imged-chip').forEach(b =>
                b.classList.toggle('is-active', b === btn));
            scheduleEstimate();
        });

        document.getElementById('rmImgedRotLeft').addEventListener('click', () => {
            rotation = (rotation + 270) % 360;
            panX = 0; panY = 0;
            renderStage();
            scheduleEstimate();
        });

        document.getElementById('rmImgedRotRight').addEventListener('click', () => {
            rotation = (rotation + 90) % 360;
            panX = 0; panY = 0;
            renderStage();
            scheduleEstimate();
        });

        document.getElementById('rmImgedFlipH').addEventListener('click', () => {
            flipH = !flipH;
            renderStage();
            scheduleEstimate();
        });

        document.getElementById('rmImgedFlipV').addEventListener('click', () => {
            flipV = !flipV;
            renderStage();
            scheduleEstimate();
        });

        document.getElementById('rmImgedReset').addEventListener('click', () => {
            rotation = 0;
            flipH = false;
            flipV = false;
            zoom = 1;
            panX = 0;
            panY = 0;
            document.getElementById('rmImgedZoom').value = '1';
            document.getElementById('rmImgedZoomVal').textContent = '100%';
            renderStage();
            scheduleEstimate();
        });

        const zoomEl = document.getElementById('rmImgedZoom');
        zoomEl.addEventListener('input', () => {
            zoom = parseFloat(zoomEl.value) || 1;
            document.getElementById('rmImgedZoomVal').textContent = Math.round(zoom * 100) + '%';
            renderStage();
            scheduleEstimate();
        });

        const qualityEl = document.getElementById('rmImgedQuality');
        qualityEl.addEventListener('input', () => {
            quality = parseFloat(qualityEl.value) || 0.82;
            document.getElementById('rmImgedQualityVal').textContent = Math.round(quality * 100) + '%';
            scheduleEstimate();
        });

        // Pointer drag to pan image inside crop frame
        canvas.addEventListener('pointerdown', (e) => {
            isDragging = true;
            dragStartX = e.clientX;
            dragStartY = e.clientY;
            dragOriginPanX = panX;
            dragOriginPanY = panY;
            canvas.setPointerCapture(e.pointerId);
        });

        canvas.addEventListener('pointermove', (e) => {
            if (!isDragging) return;
            const rect = canvas.getBoundingClientRect();
            const scaleX = STAGE_W / Math.max(1, rect.width);
            const scaleY = STAGE_H / Math.max(1, rect.height);
            panX = dragOriginPanX + (e.clientX - dragStartX) * scaleX;
            panY = dragOriginPanY + (e.clientY - dragStartY) * scaleY;
            renderStage();
        });

        const endDrag = () => {
            if (!isDragging) return;
            isDragging = false;
            scheduleEstimate();
        };
        canvas.addEventListener('pointerup', endDrag);
        canvas.addEventListener('pointercancel', endDrag);

        canvas.addEventListener('wheel', (e) => {
            e.preventDefault();
            const delta = e.deltaY < 0 ? 0.1 : -0.1;
            zoom = Math.min(3, Math.max(1, +(zoom + delta).toFixed(2)));
            zoomEl.value = String(zoom);
            document.getElementById('rmImgedZoomVal').textContent = Math.round(zoom * 100) + '%';
            renderStage();
            scheduleEstimate();
        }, { passive: false });

        document.getElementById('rmImgedKeepOrigBtn').addEventListener('click', () => {
            processedFiles.push(queueFiles[currentIndex]);
            advanceOrFinish();
        });

        document.getElementById('rmImgedApplyBtn').addEventListener('click', async () => {
            const btn = document.getElementById('rmImgedApplyBtn');
            btn.disabled = true;
            try {
                const file = await exportCurrentFile();
                processedFiles.push(file);
                advanceOrFinish();
            } finally {
                btn.disabled = false;
            }
        });

        document.getElementById('rmImgedQuickAllBtn').addEventListener('click', async () => {
            const btn = document.getElementById('rmImgedQuickAllBtn');
            btn.disabled = true;
            try {
                const currentEdited = await exportCurrentFile();
                processedFiles.push(currentEdited);
                for (let i = currentIndex + 1; i < queueFiles.length; i++) {
                    const compressed = await quickCompressFile(queueFiles[i]);
                    processedFiles.push(compressed);
                }
                finishQueue();
            } finally {
                btn.disabled = false;
            }
        });
    }

    function updateAspectChips() {
        document.querySelectorAll('#rmImgedAspectRow .rm-imged-chip').forEach(b => {
            b.classList.toggle('is-active', b.getAttribute('data-aspect') === aspectKey);
        });
    }

    function getRotatedDimensions(imageObj, deg) {
        const swapped = deg === 90 || deg === 270;
        return {
            w: swapped ? imageObj.naturalHeight : imageObj.naturalWidth,
            h: swapped ? imageObj.naturalWidth : imageObj.naturalHeight
        };
    }

    function getCropRect() {
        const pad = 28;
        const maxW = STAGE_W - pad * 2;
        const maxH = STAGE_H - pad * 2;
        const targetRatio = ASPECT_MAP[aspectKey];

        if (!targetRatio && img) {
            const rotDim = getRotatedDimensions(img, rotation);
            const imgRatio = rotDim.w / Math.max(1, rotDim.h);
            let cw = maxW;
            let ch = cw / imgRatio;
            if (ch > maxH) {
                ch = maxH;
                cw = ch * imgRatio;
            }
            return { x: (STAGE_W - cw) / 2, y: (STAGE_H - ch) / 2, w: cw, h: ch };
        }

        const r = targetRatio || 1;
        let cw = maxW;
        let ch = cw / r;
        if (ch > maxH) {
            ch = maxH;
            cw = ch * r;
        }
        return { x: (STAGE_W - cw) / 2, y: (STAGE_H - ch) / 2, w: cw, h: ch };
    }

    function getDrawScale(cropRect) {
        if (!img) return 1;
        const rotDim = getRotatedDimensions(img, rotation);
        // Scale image so it covers the crop rect at zoom = 1
        const coverScale = Math.max(cropRect.w / rotDim.w, cropRect.h / rotDim.h);
        return coverScale * zoom;
    }

    function clampPan(cropRect, drawScale) {
        if (!img) return;
        const rotDim = getRotatedDimensions(img, rotation);
        const drawnW = rotDim.w * drawScale;
        const drawnH = rotDim.h * drawScale;
        const maxPanX = Math.max(0, (drawnW - cropRect.w) / 2);
        const maxPanY = Math.max(0, (drawnH - cropRect.h) / 2);
        panX = Math.min(maxPanX, Math.max(-maxPanX, panX));
        panY = Math.min(maxPanY, Math.max(-maxPanY, panY));
    }

    function renderStage() {
        if (!ctx || !img) return;
        ctx.clearRect(0, 0, STAGE_W, STAGE_H);
        ctx.fillStyle = '#0f172a';
        ctx.fillRect(0, 0, STAGE_W, STAGE_H);

        const crop = getCropRect();
        const drawScale = getDrawScale(crop);
        clampPan(crop, drawScale);

        const cx = STAGE_W / 2 + panX;
        const cy = STAGE_H / 2 + panY;

        ctx.save();
        ctx.translate(cx, cy);
        ctx.rotate((rotation * Math.PI) / 180);
        ctx.scale(flipH ? -drawScale : drawScale, flipV ? -drawScale : drawScale);
        ctx.drawImage(img, -img.naturalWidth / 2, -img.naturalHeight / 2);
        ctx.restore();

        // Dim outside crop rect
        ctx.save();
        ctx.fillStyle = 'rgba(0, 0, 0, 0.52)';
        ctx.beginPath();
        ctx.rect(0, 0, STAGE_W, STAGE_H);
        ctx.rect(crop.x, crop.y, crop.w, crop.h);
        ctx.fill('evenodd');
        ctx.restore();

        // Crop border & rule-of-thirds grid
        ctx.save();
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = 2;
        ctx.strokeRect(crop.x, crop.y, crop.w, crop.h);

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.35)';
        ctx.lineWidth = 1;
        for (let i = 1; i <= 2; i++) {
            const gx = crop.x + (crop.w * i) / 3;
            const gy = crop.y + (crop.h * i) / 3;
            ctx.beginPath(); ctx.moveTo(gx, crop.y); ctx.lineTo(gx, crop.y + crop.h); ctx.stroke();
            ctx.beginPath(); ctx.moveTo(crop.x, gy); ctx.lineTo(crop.x + crop.w, gy); ctx.stroke();
        }
        ctx.restore();
    }

    function buildExportCanvas() {
        const crop = getCropRect();
        const drawScale = getDrawScale(crop);
        clampPan(crop, drawScale);

        // Real pixel size of crop box on original image
        let outW = Math.round(crop.w / drawScale);
        let outH = Math.round(crop.h / drawScale);

        // Cap to maxDimension to keep upload lightweight
        const maxSide = Math.max(outW, outH);
        if (maxSide > maxDimension) {
            const ratio = maxDimension / maxSide;
            outW = Math.max(1, Math.round(outW * ratio));
            outH = Math.max(1, Math.round(outH * ratio));
        }

        const outCanvas = document.createElement('canvas');
        outCanvas.width = outW;
        outCanvas.height = outH;
        const octx = outCanvas.getContext('2d');

        if (outputFormat === 'image/jpeg') {
            octx.fillStyle = '#ffffff';
            octx.fillRect(0, 0, outW, outH);
        }

        const scaleFactor = outW / crop.w;
        const cx = (STAGE_W / 2 + panX - crop.x) * scaleFactor;
        const cy = (STAGE_H / 2 + panY - crop.y) * scaleFactor;
        const finalScale = drawScale * scaleFactor;

        octx.save();
        octx.translate(cx, cy);
        octx.rotate((rotation * Math.PI) / 180);
        octx.scale(flipH ? -finalScale : finalScale, flipV ? -finalScale : finalScale);
        octx.drawImage(img, -img.naturalWidth / 2, -img.naturalHeight / 2);
        octx.restore();

        return outCanvas;
    }

    function canvasToBlob(c, mime, q) {
        return new Promise((resolve) => {
            c.toBlob((blob) => {
                if (blob) return resolve(blob);
                // Fallback to JPEG if browser lacks WebP encoding
                c.toBlob((fb) => resolve(fb), 'image/jpeg', q);
            }, mime, q);
        });
    }

    async function exportCurrentFile() {
        const outCanvas = buildExportCanvas();
        const blob = await canvasToBlob(outCanvas, outputFormat, quality);
        const origFile = queueFiles[currentIndex];
        const ext = blob.type === 'image/webp' ? '.webp' : '.jpg';
        const baseName = origFile.name.replace(/\.[^.]+$/, '');
        return new File([blob], baseName + ext, { type: blob.type, lastModified: Date.now() });
    }

    async function quickCompressFile(file) {
        const loaded = await loadImageFromFile(file);
        let w = loaded.naturalWidth;
        let h = loaded.naturalHeight;
        const maxSide = Math.max(w, h);
        if (maxSide > maxDimension) {
            const r = maxDimension / maxSide;
            w = Math.max(1, Math.round(w * r));
            h = Math.max(1, Math.round(h * r));
        }
        const c = document.createElement('canvas');
        c.width = w;
        c.height = h;
        const cctx = c.getContext('2d');
        if (outputFormat === 'image/jpeg') {
            cctx.fillStyle = '#ffffff';
            cctx.fillRect(0, 0, w, h);
        }
        cctx.drawImage(loaded, 0, 0, w, h);
        const blob = await canvasToBlob(c, outputFormat, quality);
        const ext = blob.type === 'image/webp' ? '.webp' : '.jpg';
        const baseName = file.name.replace(/\.[^.]+$/, '');
        return new File([blob], baseName + ext, { type: blob.type, lastModified: Date.now() });
    }

    function scheduleEstimate() {
        if (estimateTimer) clearTimeout(estimateTimer);
        estimateTimer = setTimeout(async () => {
            if (!img) return;
            const outCanvas = buildExportCanvas();
            const blob = await canvasToBlob(outCanvas, outputFormat, quality);
            if (!blob) return;

            document.getElementById('rmImgedOrigSize').textContent = formatBytes(imgOriginalSize);
            document.getElementById('rmImgedEstSize').textContent = formatBytes(blob.size);
            document.getElementById('rmImgedDimInfo').textContent = `Kích thước xuất: ${outCanvas.width} × ${outCanvas.height} px`;

            const savingsEl = document.getElementById('rmImgedSavings');
            if (imgOriginalSize > 0 && blob.size < imgOriginalSize) {
                const pct = Math.round((1 - blob.size / imgOriginalSize) * 100);
                savingsEl.textContent = `(-${pct}%)`;
            } else {
                savingsEl.textContent = '';
            }
        }, 120);
    }

    function loadImageFromFile(file) {
        return new Promise((resolve, reject) => {
            const url = URL.createObjectURL(file);
            const imageObj = new Image();
            imageObj.onload = () => {
                URL.revokeObjectURL(url);
                resolve(imageObj);
            };
            imageObj.onerror = (err) => {
                URL.revokeObjectURL(url);
                reject(err);
            };
            imageObj.src = url;
        });
    }

    async function loadCurrentQueueItem() {
        const file = queueFiles[currentIndex];
        imgOriginalSize = file.size;
        rotation = 0;
        flipH = false;
        flipV = false;
        zoom = 1;
        panX = 0;
        panY = 0;

        document.getElementById('rmImgedZoom').value = '1';
        document.getElementById('rmImgedZoomVal').textContent = '100%';
        document.getElementById('rmImgedQuality').value = String(quality);
        document.getElementById('rmImgedQualityVal').textContent = Math.round(quality * 100) + '%';

        const counterEl = document.getElementById('rmImgedCounter');
        const quickAllBtn = document.getElementById('rmImgedQuickAllBtn');
        const applyLabel = document.getElementById('rmImgedApplyLabel');

        if (queueFiles.length > 1) {
            counterEl.hidden = false;
            counterEl.textContent = `${currentIndex + 1} / ${queueFiles.length}`;
            quickAllBtn.hidden = currentIndex >= queueFiles.length - 1;
            applyLabel.textContent = currentIndex < queueFiles.length - 1 ? 'Áp dụng & Ảnh tiếp' : 'Áp dụng & Hoàn tất';
        } else {
            counterEl.hidden = true;
            quickAllBtn.hidden = true;
            applyLabel.textContent = 'Áp dụng ảnh';
        }

        img = await loadImageFromFile(file);
        updateAspectChips();
        renderStage();
        scheduleEstimate();
    }

    function advanceOrFinish() {
        if (currentIndex + 1 < queueFiles.length) {
            currentIndex++;
            loadCurrentQueueItem();
        } else {
            finishQueue();
        }
    }

    function finishQueue() {
        if (activeInput) {
            const dt = new DataTransfer();
            processedFiles.forEach(f => dt.items.add(f));
            activeInput.files = dt.files;
            activeInput._rmEditorBypass = true;
            activeInput.dispatchEvent(new Event('change', { bubbles: true }));
        }
        hideModal();
    }

    function closeWithoutApply() {
        if (activeInput) {
            activeInput.value = '';
        }
        hideModal();
    }

    function hideModal() {
        if (modalEl) modalEl.hidden = true;
        document.body.style.overflow = '';
        activeInput = null;
        queueFiles = [];
        processedFiles = [];
        img = null;
    }

    async function openEditorForInput(input, files) {
        ensureModal();
        activeInput = input;
        queueFiles = files;
        processedFiles = [];
        currentIndex = 0;

        const defaultAspect = input.getAttribute('data-editor-aspect') || 'free';
        aspectKey = ASPECT_MAP.hasOwnProperty(defaultAspect) ? defaultAspect : 'free';
        maxDimension = parseInt(input.getAttribute('data-editor-max-width') || '1600', 10) || 1600;
        quality = parseFloat(input.getAttribute('data-editor-quality') || '0.82') || 0.82;

        modalEl.hidden = false;
        document.body.style.overflow = 'hidden';
        await loadCurrentQueueItem();
    }

    // Capture-phase listener so we intercept BEFORE existing preview scripts run
    document.addEventListener('change', function (e) {
        const input = e.target;
        if (!input || input.tagName !== 'INPUT' || input.type !== 'file') return;
        if (!input.hasAttribute('data-rm-image-editor')) return;

        if (input._rmEditorBypass) {
            input._rmEditorBypass = false;
            return;
        }

        const rawFiles = Array.from(input.files || []);
        if (rawFiles.length === 0) return;

        // Only edit static images (skip GIF animations so we don't freeze them)
        const editable = rawFiles.filter(f =>
            f.type && f.type.startsWith('image/') && f.type !== 'image/gif');
        if (editable.length === 0) return;

        e.stopImmediatePropagation();
        openEditorForInput(input, editable);
    }, true);
})();

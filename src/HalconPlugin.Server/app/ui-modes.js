"use strict";
(() => {
    const PAIR_COLORS = ["#2563eb", "#16a34a", "#d97706", "#dc2626", "#9333ea", "#0891b2", "#db2777", "#65a30d"];
    const MODE_TEXT = {
        en: {
            badges: { filmstrip: "Filmstrip", split: "Split View", pairs: "Point Pairs", stack: "Layer Stack", review: "Detection Review" },
            filmProgress: (done, total) => `Annotated ${done} / ${total} images`,
            filmRoiCount: n => n > 0 ? `✓ ${n} ROI${n > 1 ? "s" : ""}` : "0 ROI",
            filmPrev: "← Prev",
            filmNext: "Next →",
            splitEditRef: "Edit Reference",
            splitEditTarget: "Edit Target",
            splitRefLabel: name => `Reference · ${name}`,
            splitTargetLabel: name => `Target · ${name}`,
            splitSummary: (refName, targetName) => `Comparing ${refName} ↔ ${targetName}`,
            syncView: "Sync zoom/pan",
            stackLightLabel: "Layer:",
            stackBlend: "Blend",
            stackShared: n => `Shared ROI · ${n} aligned layers`,
            pairsProgress: (count, min) => `Pairs: ${count} (min ${min})`,
            pairsLeftTitle: n => `Click P${n} on Left image`,
            pairsLeftHint: "Click a distinct feature on the Left view first.",
            pairsRightTitle: n => `Click P${n}' on Right image`,
            pairsRightHint: "Now click the matching feature on the Right view.",
            pairsReadyHint: "Minimum pairs met. Add more or click Confirm & submit.",
            pairsLeftPane: name => `Left · ${name}`,
            pairsRightPane: name => `Right · ${name}`,
            pairsDelete: "Delete",
            cancelPendingPair: "Cancel current point",
            pairsSummary: count => `${count} point pair${count === 1 ? "" : "s"}`,
            reviewKeep: n => `✓ Confirmed ${n}`,
            reviewFp: n => `✕ False pos ${n}`,
            reviewMissed: n => `＋ Missed ${n}`,
            reviewHint: "Click any box to toggle False Positive vs Confirmed. Draw new boxes for missed defects.",
            reviewAddMissed: "＋ Add missed box",
            reviewToggleKeep: "✓ True",
            reviewToggleFp: "✕ False pos",
            reviewFocus: "Zoom",
            reviewEmpty: "No detected boxes on this image. Draw any missed defects directly."
        },
        "zh-Hant": {
            badges: { filmstrip: "多圖縮圖列", split: "雙圖並排", pairs: "同名點配對", stack: "多光源疊圖", review: "偵測框審核" },
            filmProgress: (done, total) => `已標註 ${done}／${total} 張影像`,
            filmRoiCount: n => n > 0 ? `✓ ${n} 個 ROI` : "0 ROI",
            filmPrev: "← 上一張",
            filmNext: "下一張 →",
            splitEditRef: "切換編輯參考圖",
            splitEditTarget: "切換編輯測試圖",
            splitRefLabel: name => `參考圖 · ${name}`,
            splitTargetLabel: name => `測試圖 · ${name}`,
            splitSummary: (refName, targetName) => `對照 ${refName} ↔ ${targetName}`,
            syncView: "同步縮放平移",
            stackLightLabel: "光源圖層：",
            stackBlend: "疊圖",
            stackShared: n => `共用 ROI · 套用至全部 ${n} 張對齊圖層`,
            pairsProgress: (count, min) => `已配對 ${count} 組（至少 ${min} 組）`,
            pairsLeftTitle: n => `請在左圖點選 P${n}`,
            pairsLeftHint: "先在左側影像點選一個明確的特徵點。",
            pairsRightTitle: n => `請在右圖點選對應點 P${n}'`,
            pairsRightHint: "接著在右側影像點選同一個特徵點完成配對。",
            pairsReadyHint: "已達最少配對數，可繼續新增或按「確認並送出」。",
            pairsLeftPane: name => `左圖 · ${name}`,
            pairsRightPane: name => `右圖 · ${name}`,
            pairsDelete: "刪除",
            cancelPendingPair: "取消目前單邊點",
            pairsSummary: count => `${count} 組同名點對`,
            reviewKeep: n => `✓ 真瑕疵 ${n}`,
            reviewFp: n => `✕ 誤判 ${n}`,
            reviewMissed: n => `＋ 漏抓 ${n}`,
            reviewHint: "點一下框可切換「真瑕疵／誤判」；少抓處請直接按下方按鈕或用矩形工具補框。",
            reviewAddMissed: "＋ 補框漏抓",
            reviewToggleKeep: "✓ 真瑕疵",
            reviewToggleFp: "✕ 誤判",
            reviewFocus: "放大",
            reviewEmpty: "此圖尚無偵測框，可直接框選漏抓瑕疵。"
        }
    };

    const registry = new Map();
    const M = ctx => MODE_TEXT[ctx.state.lang] ?? MODE_TEXT.en;

    function resetCommonChrome(ctx) {
        const $ = ctx.$;
        document.body.classList.remove("ui-mode-single", "ui-mode-filmstrip", "ui-mode-split", "ui-mode-pairs", "ui-mode-stack", "ui-mode-review");
        document.body.classList.add("ui-mode-" + (ctx.modeId() || "single"));
        const badge = $("modeBadge");
        const label = M(ctx).badges[ctx.modeId()];
        badge.textContent = label || "";
        badge.hidden = !label;
        $("stackBar").hidden = true;
        $("splitBar").hidden = true;
        $("refPane").hidden = true;
        $("primaryPaneHead").hidden = true;
        $("filmstripBar").hidden = true;
        $("pairsPanel").hidden = true;
        $("reviewPanel").hidden = true;
        if ($("profilePanel")) $("profilePanel").hidden = true;
        $("stageWrap").classList.remove("dual", "edit-left");
        $("refPane").classList.remove("pane-active");
        $("primaryPane").classList.remove("pane-active");
        $("blendPixels").setAttribute("opacity", "0");
        $("blendPixels").removeAttribute("href");
        $("imageList").hidden = false;
    }

    function drawCompanionRois(ctx, imageId, pairsMode) {
        const $ = ctx.$;
        const layer = $("refRois");
        layer.replaceChildren();
        const scale = ctx.refView.scale || 1;
        if (pairsMode) {
            const drawDot = (pt, color, label) => {
                const g = ctx.create("g");
                g.append(ctx.create("circle", { cx: pt.column, cy: pt.row, r: 6 / scale, fill: color, stroke: "#fff", "stroke-width": 1.8 / scale }));
                const txt = ctx.create("text", { x: pt.column + 9 / scale, y: pt.row - 6 / scale, class: "selection-label", "font-size": 12 / scale, "stroke-width": 3 / scale });
                txt.textContent = label;
                g.append(txt);
                layer.append(g);
            };
            ctx.state.pairs.forEach((pair, idx) => {
                drawDot(pair.left.geometry, PAIR_COLORS[idx % PAIR_COLORS.length], pair.name);
            });
            if (ctx.state.pendingPairLeft) {
                const idx = ctx.state.pairs.length;
                drawDot(ctx.state.pendingPairLeft.geometry, PAIR_COLORS[idx % PAIR_COLORS.length], "P" + (idx + 1));
            }
            return;
        }
        const rois = (ctx.state.task?.rois ?? []).filter(r => !r.deleted && r.image_id === imageId);
        for (const roi of rois) {
            const g = ctx.shapeElement(roi.geometry, false, roi.name, scale);
            layer.append(g);
        }
    }

    async function loadCompanionImage(ctx, imageId, pairsMode = false) {
        const $ = ctx.$;
        const img = ctx.state.task?.images.find(i => i.id === imageId);
        if (!img) return;
        ctx.refView.imageId = imageId;
        const url = await ctx.loadImageUrl(imageId);
        if (!url || ctx.refView.imageId !== imageId) return;
        $("refPixels").setAttribute("href", url);
        $("refPixels").setAttribute("width", img.width);
        $("refPixels").setAttribute("height", img.height);
        $("refPixels").setAttribute("preserveAspectRatio", "none");
        $("refPaneMeta").textContent = `${img.width} × ${img.height}`;
        fitCompanion(ctx, img);
        drawCompanionRois(ctx, imageId, pairsMode);
    }

    function fitCompanion(ctx, img) {
        const $ = ctx.$;
        const scene = $("refScene");
        if (!img || !scene.clientWidth || !scene.clientHeight) return;
        const scale = Math.min((scene.clientWidth - 20) / img.width, (scene.clientHeight - 20) / img.height, 1);
        ctx.refView.scale = scale;
        ctx.refView.offset = {
            x: (scene.clientWidth - img.width * scale) / 2,
            y: (scene.clientHeight - img.height * scale) / 2
        };
        applyCompanionTransform(ctx);
    }

    function applyCompanionTransform(ctx) {
        const $ = ctx.$;
        $("refWorld").setAttribute("transform", `translate(${ctx.refView.offset.x} ${ctx.refView.offset.y}) scale(${ctx.refView.scale})`);
        drawCompanionRois(ctx, ctx.refView.imageId, ctx.modeId() === "pairs");
    }

    function syncCompanionFromPrimary(ctx) {
        const $ = ctx.$;
        if (!$("syncView").checked || $("refPane").hidden) return;
        const primaryImg = ctx.currentImage();
        const refImg = ctx.state.task?.images.find(i => i.id === ctx.refView.imageId);
        if (!primaryImg || !refImg) return;
        const ratioX = refImg.width / primaryImg.width;
        const ratioY = refImg.height / primaryImg.height;
        const scene = $("scene"), refScene = $("refScene");
        if (!scene.clientWidth || !refScene.clientWidth) return;
        const fitRatio = refScene.clientWidth / scene.clientWidth;
        ctx.refView.scale = ctx.state.scale * fitRatio / ((ratioX + ratioY) / 2);
        ctx.refView.offset = {
            x: ctx.state.offset.x * fitRatio,
            y: ctx.state.offset.y * (refScene.clientHeight / Math.max(1, scene.clientHeight))
        };
        applyCompanionTransform(ctx);
    }

    // 1. Single mode (default)
    registry.set("single", {
        onActivate(ctx) { resetCommonChrome(ctx); },
        onRender(ctx) { resetCommonChrome(ctx); }
    });

    // 2. Multi-image Filmstrip mode
    registry.set("filmstrip", {
        onActivate(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$;
            $("filmstripBar").hidden = false;
            $("filmPrev").onclick = () => stepFilm(ctx, -1);
            $("filmNext").onclick = () => stepFilm(ctx, 1);
        },
        onRender(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$, t = M(ctx);
            $("filmstripBar").hidden = false;
            $("filmPrev").textContent = t.filmPrev;
            $("filmNext").textContent = t.filmNext;
            const images = ctx.state.task?.images ?? [];
            const rois = (ctx.state.task?.rois ?? []).filter(r => !r.deleted);
            let annotated = 0;
            const list = $("filmstripList");
            list.replaceChildren();
            images.forEach((img, index) => {
                const count = rois.filter(r => r.image_id === img.id).length;
                if (count > 0) annotated++;
                const btn = document.createElement("button");
                btn.type = "button";
                btn.className = "film-thumb";
                btn.setAttribute("role", "option");
                btn.setAttribute("aria-selected", String(img.id === ctx.state.imageId));
                btn.dataset.imageId = img.id;
                const pic = document.createElement("img");
                pic.alt = img.name;
                const cached = ctx.getCachedUrl(img.id);
                if (cached) pic.src = cached;
                else ctx.loadImageUrl(img.id).then(url => { if (url) pic.src = url; }).catch(() => {});
                const name = document.createElement("span");
                name.className = "film-thumb-name";
                name.textContent = `${index + 1}. ${img.name}`;
                const badge = document.createElement("span");
                badge.className = "film-thumb-badge" + (count > 0 ? " done" : "");
                badge.textContent = t.filmRoiCount(count);
                btn.append(pic, name, badge);
                btn.onclick = () => ctx.switchImage(img.id);
                list.append(btn);
            });
            $("filmstripProgress").textContent = t.filmProgress(annotated, images.length);
            const idx = images.findIndex(i => i.id === ctx.state.imageId);
            $("filmPrev").disabled = idx <= 0 || ctx.state.editing;
            $("filmNext").disabled = idx < 0 || idx >= images.length - 1 || ctx.state.editing;
        }
    });

    function stepFilm(ctx, delta) {
        const images = ctx.state.task?.images ?? [];
        const idx = images.findIndex(i => i.id === ctx.state.imageId);
        const next = images[idx + delta];
        if (next) ctx.switchImage(next.id);
    }

    // 3. Side-by-side Split View mode
    registry.set("split", {
        onActivate(ctx) {
            resetCommonChrome(ctx);
            const images = ctx.state.task?.images ?? [];
            const refId = ctx.state.interaction?.ui_options?.reference_image_id || images[0]?.id || "";
            const target = images.find(i => i.id !== refId) ?? images[0];
            const firstPurposeImg = ctx.state.interaction?.ui_options?.roi_purpose_image_ids?.[0];
            const startOnRef = firstPurposeImg === refId;
            ctx.splitState = { refId, targetId: target?.id ?? refId, editingRef: startOnRef };
            ctx.state.imageId = startOnRef ? refId : (target?.id ?? refId);
            const $ = ctx.$;
            const activateSide = async editingRef => {
                if (ctx.splitState.editingRef === editingRef) return;
                ctx.splitState.editingRef = editingRef;
                const nextActive = editingRef ? ctx.splitState.refId : ctx.splitState.targetId;
                await ctx.switchImage(nextActive);
            };
            $("splitSwap").onclick = () => activateSide(!ctx.splitState.editingRef);
            $("refPane").onclick = () => {
                if (ctx.modeId() === "split" && !ctx.state.busy && !ctx.state.editing)
                    activateSide(!ctx.splitState.editingRef);
            };
            $("syncView").onchange = () => { if ($("syncView").checked) syncCompanionFromPrimary(ctx); };
        },
        onRender(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$, t = M(ctx);
            const images = ctx.state.task?.images ?? [];
            if (!ctx.splitState) this.onActivate(ctx);
            const s = ctx.splitState;
            if (!s.editingRef && ctx.state.imageId && ctx.state.imageId !== s.refId) s.targetId = ctx.state.imageId;
            if (ctx.state.imageId === s.refId) s.editingRef = true;
            const refImg = images.find(i => i.id === s.refId);
            const targetImg = images.find(i => i.id === s.targetId) ?? images[0];
            const companionImg = s.editingRef ? targetImg : refImg;
            const activeImg = s.editingRef ? refImg : targetImg;
            $("splitBar").hidden = false;
            $("refPane").hidden = false;
            $("primaryPaneHead").hidden = false;
            $("imageList").hidden = images.length <= 2;
            $("stageWrap").classList.add("dual");
            $("stageWrap").classList.toggle("edit-left", s.editingRef);
            $("primaryPane").classList.add("pane-active");
            $("splitSwap").textContent = s.editingRef ? t.splitEditTarget : t.splitEditRef;
            $("splitSummary").textContent = refImg && targetImg ? t.splitSummary(refImg.name, targetImg.name) : "";
            $("refPaneTitle").textContent = companionImg
                ? (s.editingRef ? t.splitTargetLabel(companionImg.name) : t.splitRefLabel(companionImg.name)) : "";
            $("primaryPaneTitle").textContent = activeImg
                ? (s.editingRef ? t.splitRefLabel(activeImg.name) : t.splitTargetLabel(activeImg.name)) : "";
            $("primaryPaneMeta").textContent = activeImg ? `${activeImg.width} × ${activeImg.height}` : "";
            if (companionImg && ctx.refView.imageId !== companionImg.id) {
                loadCompanionImage(ctx, companionImg.id, false).catch(ctx.report);
            } else if (companionImg) {
                drawCompanionRois(ctx, companionImg.id, false);
            }
        },
        onImageLoaded(ctx) {
            const images = ctx.state.task?.images ?? [];
            const s = ctx.splitState;
            if (!s) return;
            const companionId = s.editingRef ? s.targetId : s.refId;
            if (companionId && images.some(i => i.id === companionId)) {
                loadCompanionImage(ctx, companionId, false).then(() => syncCompanionFromPrimary(ctx)).catch(ctx.report);
            }
        },
        onTransform(ctx) { syncCompanionFromPrimary(ctx); }
    });

    // 4. Corresponding Point Pairs mode
    registry.set("pairs", {
        onActivate(ctx) {
            resetCommonChrome(ctx);
            const images = ctx.state.task?.images ?? [];
            const leftId = images[0]?.id ?? "";
            const rightId = images[1]?.id ?? leftId;
            ctx.pairIds = { leftId, rightId };
            ctx.state.imageId = rightId;
            ctx.state.pairs = [];
            ctx.state.pendingPairLeft = null;
            const existing = ctx.state.interaction?.pairs ?? [];
            for (const p of existing) {
                const l = ctx.state.task?.rois.find(r => r.id === p.left.id);
                const r = ctx.state.task?.rois.find(r => r.id === p.right.id);
                if (l && r) ctx.state.pairs.push({ name: p.name, left: l, right: r });
            }
            const $ = ctx.$;
            $("cancelPendingPair").onclick = async () => {
                if (!ctx.state.pendingPairLeft) return;
                const stale = ctx.state.pendingPairLeft;
                ctx.state.pendingPairLeft = null;
                await ctx.deleteRoi(stale);
                ctx.render();
            };
            $("refScene").onclick = async event => {
                if (ctx.modeId() !== "pairs" || ctx.state.busy || ctx.state.editing || ctx.state.pendingPairLeft) return;
                const img = ctx.state.task?.images.find(i => i.id === ctx.pairIds.leftId);
                if (!img) return;
                const bounds = $("refScene").getBoundingClientRect();
                const col = (event.clientX - bounds.left - ctx.refView.offset.x) / ctx.refView.scale;
                const row = (event.clientY - bounds.top - ctx.refView.offset.y) / ctx.refView.scale;
                if (row < 0 || row >= img.height || col < 0 || col >= img.width) return;
                try {
                    const num = ctx.state.pairs.length + 1;
                    const roi = await ctx.action("save_roi", {
                        image_id: ctx.pairIds.leftId, name: `P${num}_L`, role: null,
                        geometry: { shape: "point", row, column: col, half_width: 0.5, half_height: 0.5, angle: 0 }
                    });
                    ctx.state.task.rois.push(roi);
                    ctx.state.pendingPairLeft = roi;
                    ctx.render();
                } catch (err) { ctx.report(err); }
            };
        },
        onPrimaryClick(ctx, point) {
            if (ctx.modeId() !== "pairs" || !ctx.state.pendingPairLeft) return false;
            const left = ctx.state.pendingPairLeft;
            const num = ctx.state.pairs.length + 1;
            ctx.action("save_roi", {
                image_id: ctx.pairIds.rightId, name: `P${num}_R`, role: null,
                geometry: { shape: "point", row: point.row, column: point.column, half_width: 0.5, half_height: 0.5, angle: 0 }
            }).then(right => {
                ctx.state.task.rois.push(right);
                ctx.state.pairs.push({ name: `P${num}`, left, right });
                ctx.state.pendingPairLeft = null;
                ctx.render();
            }).catch(ctx.report);
            return true;
        },
        onRender(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$, t = M(ctx);
            const images = ctx.state.task?.images ?? [];
            const leftImg = images[0], rightImg = images[1] ?? images[0];
            $("refPane").hidden = false;
            $("primaryPaneHead").hidden = false;
            $("stageWrap").classList.add("dual");
            $("pairsPanel").hidden = false;
            $("imageList").hidden = true;
            $("guidedRois").hidden = true;
            $("freeHeading").hidden = true;
            $("roiList").hidden = true;
            $("roiForm").hidden = true;
            $("roiHelp").hidden = true;
            const waitingRight = !!ctx.state.pendingPairLeft;
            $("refPane").classList.toggle("pane-active", !waitingRight);
            $("primaryPane").classList.toggle("pane-active", waitingRight);
            $("refPaneTitle").textContent = leftImg ? t.pairsLeftPane(leftImg.name) : "";
            $("primaryPaneTitle").textContent = rightImg ? t.pairsRightPane(rightImg.name) : "";
            $("primaryPaneMeta").textContent = rightImg ? `${rightImg.width} × ${rightImg.height}` : "";
            const minPairs = ctx.state.interaction?.ui_options?.min_pairs ?? 3;
            const nextNum = ctx.state.pairs.length + 1;
            $("pairsProgress").textContent = t.pairsProgress(ctx.state.pairs.length, minPairs);
            $("pairsStepTitle").textContent = waitingRight ? t.pairsRightTitle(nextNum) : t.pairsLeftTitle(nextNum);
            $("pairsStepHint").textContent = waitingRight
                ? t.pairsRightHint
                : (ctx.state.pairs.length >= minPairs ? t.pairsReadyHint : t.pairsLeftHint);
            $("cancelPendingPair").hidden = !waitingRight;
            $("cancelPendingPair").textContent = t.cancelPendingPair;
            const list = $("pairsList");
            list.replaceChildren();
            ctx.state.pairs.forEach((pair, idx) => {
                const li = document.createElement("li");
                const dot = document.createElement("span");
                dot.className = "pair-dot";
                dot.style.background = PAIR_COLORS[idx % PAIR_COLORS.length];
                const meta = document.createElement("div");
                meta.className = "pair-meta";
                meta.innerHTML = `<strong>${pair.name}</strong>L(${pair.left.geometry.row.toFixed(0)}, ${pair.left.geometry.column.toFixed(0)}) ↔ R(${pair.right.geometry.row.toFixed(0)}, ${pair.right.geometry.column.toFixed(0)})`;
                const del = document.createElement("button");
                del.type = "button"; del.className = "remove-roi"; del.textContent = t.pairsDelete;
                del.onclick = async () => {
                    try {
                        await ctx.deleteRoi(pair.left);
                        await ctx.deleteRoi(pair.right);
                        ctx.state.pairs.splice(idx, 1);
                        ctx.render();
                    } catch (err) { ctx.report(err); }
                };
                li.append(dot, meta, del);
                list.append(li);
            });
            $("complete").disabled = ctx.state.busy || ctx.state.editing || waitingRight || ctx.state.pairs.length < minPairs;
            $("complete").textContent = ctx.L().confirmSubmit;
            if (leftImg && ctx.refView.imageId !== leftImg.id) {
                loadCompanionImage(ctx, leftImg.id, true).catch(ctx.report);
            } else if (leftImg) {
                drawCompanionRois(ctx, leftImg.id, true);
            }
        },
        onDrawPrimary(ctx) {
            const $ = ctx.$;
            const layer = $("rois");
            layer.replaceChildren();
            const scale = ctx.state.scale || 1;
            ctx.state.pairs.forEach((pair, idx) => {
                const color = PAIR_COLORS[idx % PAIR_COLORS.length];
                const pt = pair.right.geometry;
                const g = ctx.create("g");
                g.append(ctx.create("circle", { cx: pt.column, cy: pt.row, r: 6 / scale, fill: color, stroke: "#fff", "stroke-width": 1.8 / scale }));
                const txt = ctx.create("text", { x: pt.column + 9 / scale, y: pt.row - 6 / scale, class: "selection-label", "font-size": 12 / scale, "stroke-width": 3 / scale });
                txt.textContent = pair.name + "'";
                g.append(txt);
                layer.append(g);
            });
            return true;
        },
        onImageLoaded(ctx) {
            if (ctx.pairIds?.leftId) loadCompanionImage(ctx, ctx.pairIds.leftId, true).catch(ctx.report);
        },
        buildSubmit(ctx) {
            const pairs = ctx.state.pairs.map(p => ({
                name: p.name,
                left: { id: p.left.id, revision: p.left.revision },
                right: { id: p.right.id, revision: p.right.revision }
            }));
            const selections = pairs.flatMap(p => [p.left, p.right]);
            return { selections, pairs, imageIds: [ctx.pairIds.leftId, ctx.pairIds.rightId] };
        }
    });

    // 5. Aligned Multi-Light / Multi-Exposure Layer Stack mode
    registry.set("stack", {
        onActivate(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$;
            $("stackBar").hidden = false;
            $("imageList").hidden = true;
            $("stackBlend").value = "0";
            $("stackBlend").oninput = () => updateStackBlend(ctx);
        },
        onRender(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$, t = M(ctx);
            $("stackBar").hidden = false;
            $("imageList").hidden = true;
            const images = ctx.state.task?.images ?? [];
            const labels = ctx.state.interaction?.ui_options?.layer_labels ?? [];
            $("stackSharedBadge").textContent = t.stackShared(images.length);
            const container = $("stackLayers");
            container.replaceChildren();
            images.forEach((img, idx) => {
                const btn = document.createElement("button");
                btn.type = "button";
                btn.textContent = labels[idx] || img.name;
                btn.setAttribute("aria-pressed", String(img.id === ctx.state.imageId));
                btn.onclick = () => switchStackLayer(ctx, img.id);
                container.append(btn);
            });
            updateStackBlend(ctx);
        },
        onImageLoaded(ctx) { updateStackBlend(ctx); },
        sharedSelections: true,
        buildSubmit(ctx) {
            return { imageIds: (ctx.state.task?.images ?? []).map(i => i.id) };
        }
    });

    async function switchStackLayer(ctx, imageId) {
        if (ctx.state.imageId === imageId) return;
        const img = ctx.state.task?.images.find(i => i.id === imageId);
        if (!img) return;
        ctx.state.imageId = imageId;
        ctx.$("imageList").value = imageId;
        const url = await ctx.loadImageUrl(imageId);
        if (url && ctx.state.imageId === imageId) {
            ctx.$("pixels").setAttribute("href", url);
            ctx.$("imageMeta").textContent = `${img.name} · ${img.width} × ${img.height} · ${img.pixel_type}`;
        }
        ctx.render();
    }

    async function updateStackBlend(ctx) {
        const $ = ctx.$;
        const val = Number($("stackBlend").value) / 100;
        const blend = $("blendPixels");
        if (val <= 0) { blend.setAttribute("opacity", "0"); return; }
        const images = ctx.state.task?.images ?? [];
        const other = images.find(i => i.id !== ctx.state.imageId);
        if (!other) { blend.setAttribute("opacity", "0"); return; }
        const url = await ctx.loadImageUrl(other.id);
        if (!url) return;
        blend.setAttribute("href", url);
        blend.setAttribute("width", other.width);
        blend.setAttribute("height", other.height);
        blend.setAttribute("preserveAspectRatio", "none");
        blend.setAttribute("opacity", String(val));
    }

    // 6. Detection Bounding-Box Review & Triage mode
    function reviewBoxes(ctx) {
        return ctx.state.interaction?.ui_options?.review_boxes ?? [];
    }
    function reviewStatus(ctx, boxId) {
        return ctx.state.reviewDecisions.get(boxId) ?? "keep";
    }
    function toggleReviewBox(ctx, boxId) {
        const next = reviewStatus(ctx, boxId) === "false_positive" ? "keep" : "false_positive";
        ctx.state.reviewDecisions.set(boxId, next);
        ctx.render();
    }

    registry.set("review", {
        onActivate(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$;
            $("reviewPanel").hidden = false;
            for (const box of reviewBoxes(ctx))
                if (!ctx.state.reviewDecisions.has(box.id))
                    ctx.state.reviewDecisions.set(box.id, "keep");
            $("reviewAddMissed").onclick = () => ctx.arm("rectangle");
            const images = ctx.state.task?.images ?? [];
            if (images.length > 1) {
                $("filmstripBar").hidden = false;
                $("filmPrev").onclick = () => stepFilm(ctx, -1);
                $("filmNext").onclick = () => stepFilm(ctx, 1);
            }
            this.onRender(ctx);
        },
        onRender(ctx) {
            const $ = ctx.$;
            const t = M(ctx);
            const allBoxes = reviewBoxes(ctx);
            let keepCount = 0, fpCount = 0;
            for (const b of allBoxes) {
                if (reviewStatus(ctx, b.id) === "false_positive") fpCount++;
                else keepCount++;
            }
            const missedCount = (ctx.state.task?.rois ?? []).filter(r => !r.deleted && ctx.state.chosen.has(r.id)).length;
            const summary = $("reviewSummary");
            summary.replaceChildren();
            const pill = (cls, text) => {
                const span = document.createElement("span");
                span.className = "review-pill " + cls;
                span.textContent = text;
                return span;
            };
            summary.append(pill("keep", t.reviewKeep(keepCount)), pill("fp", t.reviewFp(fpCount)), pill("missed", t.reviewMissed(missedCount)));
            $("reviewHint").textContent = t.reviewHint;
            $("reviewAddMissed").textContent = t.reviewAddMissed;
            $("reviewAddMissed").disabled = ctx.state.editing || !ctx.state.imageReady;

            const list = $("reviewList");
            list.replaceChildren();
            const currentBoxes = allBoxes.filter(b => b.image_id === ctx.state.imageId);
            if (!currentBoxes.length) {
                const empty = document.createElement("li");
                empty.className = "review-empty muted";
                empty.textContent = t.reviewEmpty;
                list.append(empty);
            } else {
                for (const box of currentBoxes) {
                    const isFp = reviewStatus(ctx, box.id) === "false_positive";
                    const li = document.createElement("li");
                    li.className = "review-item " + (isFp ? "fp" : "keep");
                    li.dataset.boxId = box.id;
                    const label = document.createElement("span");
                    label.className = "review-label";
                    const title = [box.label || box.id, box.category].filter(Boolean).join(" · ");
                    label.textContent = box.score != null ? `${title} (${Number(box.score).toFixed(2)})` : title;
                    const focusBtn = document.createElement("button");
                    focusBtn.type = "button";
                    focusBtn.className = "review-focus";
                    focusBtn.textContent = t.reviewFocus;
                    focusBtn.onclick = () => ctx.focusBox(box);
                    const toggleBtn = document.createElement("button");
                    toggleBtn.type = "button";
                    toggleBtn.className = "review-toggle " + (isFp ? "fp" : "keep");
                    toggleBtn.textContent = isFp ? t.reviewToggleFp : t.reviewToggleKeep;
                    toggleBtn.setAttribute("aria-pressed", String(isFp));
                    toggleBtn.onclick = () => toggleReviewBox(ctx, box.id);
                    li.append(label, focusBtn, toggleBtn);
                    list.append(li);
                }
            }

            const images = ctx.state.task?.images ?? [];
            if (images.length > 1) {
                $("filmstripBar").hidden = false;
                renderReviewFilmstrip(ctx, allBoxes);
            }
        },
        onDrawPrimary(ctx) {
            const $ = ctx.$;
            const layer = $("rois");
            const scale = ctx.state.scale || 1;
            const currentBoxes = reviewBoxes(ctx).filter(b => b.image_id === ctx.state.imageId);
            for (const box of currentBoxes) {
                const isFp = reviewStatus(ctx, box.id) === "false_positive";
                const g = ctx.create("g", { class: "review-box " + (isFp ? "fp" : "keep"), "data-box-id": box.id });
                const rect = ctx.create("rect", {
                    x: box.left, y: box.top,
                    width: Math.max(1, box.right - box.left),
                    height: Math.max(1, box.bottom - box.top),
                    "stroke-width": (isFp ? 2.4 : 2.2) / scale,
                    "stroke-dasharray": isFp ? `${6 / scale} ${4 / scale}` : "none"
                });
                const txt = ctx.create("text", {
                    x: box.left, y: Math.max(12 / scale, box.top - 6 / scale),
                    class: "selection-label review-box-label" + (isFp ? " fp" : ""),
                    "font-size": 12 / scale,
                    "stroke-width": 3 / scale
                });
                txt.textContent = (isFp ? "✕ " : "✓ ") + (box.label || box.id) + (box.category ? " " + box.category : "");
                g.append(rect, txt);
                g.onpointerdown = event => {
                    if (ctx.state.mode !== "pan") return;
                    event.stopPropagation();
                    toggleReviewBox(ctx, box.id);
                };
                layer.append(g);
            }
            return false; // Let workbench.js also draw user-added Missed-defect ROIs & handles
        },
        buildSubmit(ctx) {
            const decisions = reviewBoxes(ctx).map(b => ({
                box_id: b.id,
                status: reviewStatus(ctx, b.id)
            }));
            return {
                reviewDecisions: decisions,
                imageIds: (ctx.state.task?.images ?? []).map(i => i.id)
            };
        }
    });

    function renderReviewFilmstrip(ctx, allBoxes) {
        const $ = ctx.$, t = M(ctx);
        $("filmPrev").textContent = t.filmPrev;
        $("filmNext").textContent = t.filmNext;
        const images = ctx.state.task?.images ?? [];
        const rois = (ctx.state.task?.rois ?? []).filter(r => !r.deleted && ctx.state.chosen.has(r.id));
        const list = $("filmstripList");
        list.replaceChildren();
        images.forEach((img, index) => {
            const imgBoxes = allBoxes.filter(b => b.image_id === img.id);
            let k = 0, f = 0;
            for (const b of imgBoxes) {
                if (reviewStatus(ctx, b.id) === "false_positive") f++;
                else k++;
            }
            const m = rois.filter(r => r.image_id === img.id).length;
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "film-thumb";
            btn.setAttribute("role", "option");
            btn.setAttribute("aria-selected", String(img.id === ctx.state.imageId));
            btn.dataset.imageId = img.id;
            const pic = document.createElement("img");
            pic.alt = img.name;
            const cached = ctx.getCachedUrl(img.id);
            if (cached) pic.src = cached;
            else ctx.loadImageUrl(img.id).then(url => { if (url) pic.src = url; }).catch(() => {});
            const name = document.createElement("span");
            name.className = "film-thumb-name";
            name.textContent = `${index + 1}. ${img.name}`;
            const badge = document.createElement("span");
            badge.className = "film-thumb-badge" + (f > 0 || m > 0 ? " done" : "");
            badge.textContent = `✓${k}` + (f > 0 ? ` ✕${f}` : "") + (m > 0 ? ` ＋${m}` : "");
            btn.append(pic, name, badge);
            btn.onclick = () => ctx.switchImage(img.id);
            list.append(btn);
        });
        const idx = images.findIndex(i => i.id === ctx.state.imageId);
        $("filmstripProgress").textContent = `${idx + 1} / ${images.length}`;
        $("filmPrev").disabled = idx <= 0 || ctx.state.editing;
        $("filmNext").disabled = idx < 0 || idx >= images.length - 1 || ctx.state.editing;
    }

    registry.set("profile", {
        badge: ctx => ctx.lang() === "zh-Hant" ? "灰階剖面線" : "Line Profile",
        onRender(ctx) {
            resetCommonChrome(ctx);
            const $ = ctx.$;
            $("profilePanel").hidden = false;
            const g = ctx.state.geometry;
            if (g && g.shape === "line" && g.points?.length === 2) {
                ctx.loadLineProfile?.(g.points[0], g.points[1]);
            }
        }
    });

    registry.set("mask", {
        badge: ctx => ctx.lang() === "zh-Hant" ? "遮罩 / 忽略區" : "Mask / Exclude",
        onRender(ctx) {
            resetCommonChrome(ctx);
        }
    });

    registry.set("metrology", {
        badge: ctx => ctx.lang() === "zh-Hant" ? "量測卡尺" : "Metrology",
        onRender(ctx) {
            resetCommonChrome(ctx);
        }
    });

    window.HalconUiModes = {
        register(id, controller) { registry.set(String(id).toLowerCase(), controller); },
        get(id) { return registry.get(String(id || "single").toLowerCase()) ?? registry.get("single"); },
        list() { return [...registry.keys()]; },
        text: MODE_TEXT
    };
})();

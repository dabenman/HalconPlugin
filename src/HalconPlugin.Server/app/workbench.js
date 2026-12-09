"use strict";
const $ = id => document.getElementById(id);
const embedded = parent !== window, geo = window.SelectionGeometry;
const state = { token: embedded ? "" : location.hash.slice(1), task: null, interaction: null, imageId: "",
    roiId: "", geometry: null, dirty: false, chosen: new Set(), chosenImages: new Set(),
    assigned: [], draftPurpose: -1, activeSlot: null, extras: [], editing: false,
    mode: "pan", scale: 1, offset: { x: 0, y: 0 }, host: {}, busy: false, sent: false, sending: false, imageReady: false };
const pending = new Map();
let sequence = 0, gesture = null, previewUrl, spaceDown = false, polygon = [];
let contextVersion = 0, imageVersion = 0, hostReady = Promise.resolve();
const scene = $("scene");
const shapeNames = { point: "點", line: "線", polygon: "多邊形", rectangle: "矩形", rotated_rectangle: "旋轉矩形" };
const currentImage = () => state.task?.images.find(i => i.id === state.imageId);
const selections = () => state.task?.rois.filter(r => r.image_id === state.imageId) ?? [];
const currentSelection = () => selections().find(r => r.id === state.roiId);
const purposes = () => state.interaction?.roi_purposes ?? [];
const guided = () => purposes().length > 0;
const activeRoiName = () => purposes()[state.activeSlot] ?? ($("roiName").value.trim() || "補充 ROI");
const allowedShapes = () => Object.keys(shapeNames).filter(shape => !state.interaction || state.interaction.operations.includes(shape));
const nextPurpose = () => purposes().findIndex((_, index) => !state.assigned[index]);
const canAdd = () => !purposes().length || nextPurpose() >= 0;
let lastShape = "";
function draftForPurpose(slot) {
    const name = purposes()[slot].toUpperCase();
    const matches = state.task.rois.filter(roi => roi.confirmed_revision == null && !roi.deleted &&
        roi.name.toUpperCase() === name && state.interaction.operations.includes(roi.geometry.shape) &&
        !state.assigned.includes(roi.id) && !state.extras.includes(roi.id));
    return matches.find(roi => roi.image_id === state.imageId) ?? (matches.length === 1 ? matches[0] : null);
}
function create(tag, attributes = {}) {
    const element = document.createElementNS("http://www.w3.org/2000/svg", tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    return element;
}
function status(message, error = false) {
    $("status").textContent = message;
    $("status").dataset.error = String(error);
}
function report(error) {
    status(error.message || String(error), true);
    if (!state.imageReady && state.token) {
        $("emptyText").textContent = "影像尚未載入。可以在這裡重試，已提供的資訊會保留。";
        $("empty").hidden = false; $("retryImage").hidden = false;
    }
}
function guard(action) { return event => Promise.resolve().then(() => action(event)).catch(report); }
function rpc(method, params) {
    const id = ++sequence;
    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { pending.delete(id); reject(new Error("未收到對話主程式的回覆，可重試。")); }, 20000);
        pending.set(id, { resolve, reject, timer });
        parent.postMessage({ jsonrpc: "2.0", id, method, params }, "*");
    });
}
const notify = (method, params) => parent.postMessage({ jsonrpc: "2.0", method, params }, "*");
if (embedded) {
    document.documentElement.classList.add("embedded");
    addEventListener("message", event => {
        if (event.source !== parent || event.data?.jsonrpc !== "2.0") return;
        const data = event.data;
        if (data.method === "ui/notifications/tool-input" && data.params?.arguments?.file) $("attachment").hidden = false;
        if (data.method === "ui/notifications/tool-result" && data.params?._meta?.view_token) {
            hostReady.then(() => {
                const token = data.params._meta.view_token;
                if (state.token !== token) {
                    ++imageVersion; state.imageReady = false; state.task = null; state.interaction = null;
                    state.imageId = "";
                    if (previewUrl?.startsWith("blob:")) URL.revokeObjectURL(previewUrl);
                    previewUrl = null; $("pixels").removeAttribute("href");
                    $("emptyText").textContent = "正在讀取這次問題與影像…";
                    $("empty").hidden = false; $("retryImage").hidden = true;
                }
                state.token = token;
                state.browserUrl = data.params.structuredContent?.browser_url;
                return load().catch(error => { if (state.token === token) report(error); });
            }).catch(report);
        }
        const waiting = pending.get(data.id);
        if (!waiting) return;
        pending.delete(data.id); clearTimeout(waiting.timer);
        if (data.error) waiting.reject(new Error(data.error.message));
        else waiting.resolve(data.result);
    });
    hostReady = rpc("ui/initialize", { appInfo: { name: "HALCON input", version: "0.3.7" },
        appCapabilities: {}, protocolVersion: "2026-01-26" }).then(reply => {
        state.host = reply.hostCapabilities ?? {};
        state.hostInfo = reply.hostInfo ?? {};
        notify("ui/notifications/initialized");
        let lastWidth = 0, lastHeight = 0;
        new ResizeObserver(() => {
            const width = window.innerWidth;
            const height = Math.ceil(document.body.getBoundingClientRect().height);
            if (width === lastWidth && height === lastHeight) return;
            lastWidth = width; lastHeight = height;
            notify("ui/notifications/size-changed", { width, height });
        }).observe(document.body);
    }).catch(report);
}
async function tool(name, args, token = state.token) {
    const result = await rpc("tools/call", { name, arguments: { viewToken: token, ...args } });
    if (result.isError) throw new Error(result.structuredContent?.message ?? result.content?.[0]?.text ?? "操作失敗。");
    return result;
}
async function action(name, payload = {}, token = state.token) {
    if (Array.isArray(payload)) payload = { items: payload };
    if (embedded) return (await tool("halcon_ui_action", { action: name, payload }, token)).structuredContent;
    const response = await fetch("/api/action/" + name, { method: "POST",
        headers: { "Content-Type": "application/json", "X-Halcon-View": token }, body: JSON.stringify(payload) });
    const result = await response.json();
    if (!response.ok) throw new Error(result.message);
    return result;
}
async function load() {
    if (!state.token) { status("請使用這次對話提供的互動連結。", true); return; }
    const version = ++contextVersion, token = state.token;
    const context = await action("context", {}, token);
    if (version !== contextVersion || token !== state.token) return;
    const first = !state.task || state.task.session.id !== context.task.session.id ||
        state.interaction?.id !== context.interaction?.id;
    if (first && embedded) await action("host_status", { host_info: state.hostInfo, embedded: true,
        can_message: !!state.host.message, can_update_context: !!state.host.updateModelContext, continuation: "not_tested" }, token);
    if (version !== contextVersion || token !== state.token) return;
    if (first) {
        reset(); state.imageId = ""; state.chosen.clear(); state.chosenImages.clear();
        state.assigned = []; state.extras = []; state.activeSlot = null; lastShape = ""; setMode("pan");
        state.sent = false; state.submissionId = null; state.imageReady = false; ++imageVersion;
    }
    state.task = context.task;
    state.interaction = context.interaction;
    $("question").textContent = state.interaction?.question ?? "請指出這次需要的影像資訊";
    $("sessionName").textContent = state.task.session.name;
    if (first) {
        for (const selection of state.interaction?.selections ?? []) state.chosen.add(selection.id);
        const available = new Set(state.task.rois.map(roi => roi.id));
        state.assigned = purposes().map((_, index) => {
            const id = state.interaction.selections?.[index]?.id;
            return available.has(id) ? id : null;
        });
        state.extras = (state.interaction?.supplemental_selections ?? []).map(ref => ref.id).filter(id => available.has(id));
    }
    $("answer").value = state.interaction?.answer ?? (first ? "" : $("answer").value);
    const oldId = state.imageId;
    if (!state.task.images.some(i => i.id === oldId)) state.imageId = state.task.images[0]?.id ?? "";
    $("imageList").replaceChildren();
    for (const image of state.task.images) $("imageList").add(new Option(image.name, image.id));
    $("imageList").value = state.imageId;
    $("imageList").disabled = !state.task.images.length;
    const operations = state.interaction?.operations ?? Object.keys(shapeNames).concat(["image", "answer"]);
    document.querySelectorAll("button[data-mode]").forEach(button => {
        button.hidden = button.dataset.mode !== "pan" && !operations.includes(button.dataset.mode);
    });
    $("imageChoice").hidden = !operations.includes("image");
    $("uploadLabel").hidden = guided() && !operations.includes("image");
    $("answerLabel").hidden = !operations.includes("answer");
    const canDraw = Object.keys(shapeNames).some(shape => operations.includes(shape));
    $("roiForm").hidden = !canDraw;
    $("clear").hidden = !canDraw;
    render();
    if (first || oldId !== state.imageId || !previewUrl) await showImage();
    if (version !== contextVersion) return;
    if (first && (state.imageReady || !state.task.images.length)) status("提供這次需要的資訊，完成後繼續對話。");
}
async function showImage() {
    const image = currentImage(), version = ++imageVersion, token = state.token;
    state.imageReady = false;
    scene.setAttribute("aria-busy", "true");
    document.querySelectorAll("button[data-mode]").forEach(b => b.disabled = b.dataset.mode !== "pan");
    $("pixels").removeAttribute("href");
    $("emptyText").textContent = image ? "正在載入「" + image.name + "」…" : "請載入這次需要的影像。";
    $("retryImage").hidden = true;
    $("empty").hidden = false;
    if (previewUrl?.startsWith("blob:")) URL.revokeObjectURL(previewUrl);
    previewUrl = null;
    if (!image) { $("imageMeta").textContent = ""; scene.setAttribute("aria-busy", "false"); return; }
    $("imageMeta").textContent = image.name + " · " + image.width + " × " + image.height + " · " + image.pixel_type;
    status("正在載入影像…");
    let url;
    try {
        if (embedded) {
            if (state.task.session.preview_policy === "local_only") {
                $("emptyText").textContent = "這次任務限制影像預覽。請在 Chat 確認是否允許必要的內嵌預覽，或直接提供座標。";
                scene.setAttribute("aria-busy", "false"); status("這次任務限制內嵌影像預覽。", true);
                return;
            }
            const data = (await tool("halcon_ui_preview", { imageId: image.id }, token))._meta;
            if (!data?.image || !data.mime_type) throw new Error("未收到影像預覽資料，請重新載入。");
            url = "data:" + data.mime_type + ";base64," + data.image;
        } else {
            const response = await fetch("/api/preview/" + image.id, { headers: { "X-Halcon-View": token } });
            if (!response.ok) throw new Error("無法讀取影像預覽。");
            url = URL.createObjectURL(await response.blob());
        }
        const decoded = new Image(); decoded.src = url; await decoded.decode();
        if (version !== imageVersion || token !== state.token || image.id !== state.imageId) {
            if (url.startsWith("blob:")) URL.revokeObjectURL(url);
            return;
        }
        previewUrl = url;
        $("pixels").setAttribute("href", previewUrl);
        $("pixels").setAttribute("width", image.width);
        $("pixels").setAttribute("height", image.height);
        $("pixels").setAttribute("preserveAspectRatio", "none");
        $("empty").hidden = true;
        state.imageReady = true;
        $("useImage").checked = state.chosenImages.has(state.imageId);
        fit();
        render();
        status("影像已載入，可編輯選取後送出。");
    } catch (error) {
        if (url?.startsWith("blob:")) URL.revokeObjectURL(url);
        if (version === imageVersion && token === state.token) report(error);
    } finally {
        if (version === imageVersion) scene.setAttribute("aria-busy", "false");
    }
}
$("retryImage").onclick = guard(() => state.task ? showImage() : load());
function form(g) {
    $("row").value = g?.row ?? "";
    $("column").value = g?.column ?? "";
    $("halfWidth").value = g?.half_width ?? "";
    $("halfHeight").value = g?.half_height ?? "";
    $("angle").value = g ? g.angle * 180 / Math.PI : 0;
    const rectangle = !g || g.shape === "rectangle" || g.shape === "rotated_rectangle";
    for (const id of ["halfWidth", "halfHeight", "angle"]) $(id).parentElement.hidden = !rectangle;
}
function reset() {
    state.roiId = ""; state.geometry = null; state.dirty = false; state.draftPurpose = -1; polygon = [];
    $("roiName").value = ""; form(null);
}
async function saveCurrent() {
    if (!state.dirty || !state.geometry) return currentSelection();
    const current = currentSelection();
    if (guided() && state.activeSlot === -1 && !$("roiName").value.trim())
        throw new Error("請為補充 ROI 命名。");
    const roi = await action("save_roi", { id: current?.id, revision: current?.revision, image_id: state.imageId,
        name: guided() ? activeRoiName() : ($("roiName").value || null), role: null, geometry: state.geometry });
    const index = state.task.rois.findIndex(r => r.id === roi.id);
    if (index >= 0) state.task.rois[index] = roi;
    else state.task.rois.push(roi);
    state.roiId = roi.id; state.geometry = structuredClone(roi.geometry); state.dirty = false;
    if (guided() && !current && state.activeSlot === -1) state.extras.push(roi.id);
    state.draftPurpose = -1;
    if (!current) state.chosen.add(roi.id);
    $("roiName").value = roi.name;
    render();
    return roi;
}
async function select(roi) {
    if (state.roiId === roi.id) return;
    await saveCurrent();
    polygon = []; setMode("pan");
    state.roiId = roi.id; state.geometry = structuredClone(roi.geometry); state.dirty = false;
    $("roiName").value = roi.name; form(roi.geometry); render();
}
function edited(g) {
    if (!state.geometry && !state.roiId) state.draftPurpose = guided() ? state.activeSlot : nextPurpose();
    state.geometry = g; state.dirty = true;
    if (!guided()) $("roiActions").hidden = false;
    form(g); draw();
}
function transform() {
    $("world").setAttribute("transform", "translate(" + state.offset.x + " " + state.offset.y + ") scale(" + state.scale + ")");
    draw();
}
function syncZoom() {
    $("zoom").querySelector("[data-dynamic]")?.remove();
    $("zoom").value = String(state.scale);
    if (!$("zoom").value) {
        const option = new Option(Math.round(state.scale * 100) + "%", String(state.scale));
        option.dataset.dynamic = "true"; $("zoom").add(option); option.selected = true;
    }
}
function fit() {
    const image = currentImage();
    if (!image) return;
    state.scale = Math.min((scene.clientWidth - 24) / image.width, (scene.clientHeight - 24) / image.height, 1);
    state.offset = { x: (scene.clientWidth - image.width * state.scale) / 2,
        y: (scene.clientHeight - image.height * state.scale) / 2 };
    syncZoom(); transform();
}
function zoom(scale, x = scene.clientWidth / 2, y = scene.clientHeight / 2) {
    const ratio = scale / state.scale;
    state.offset.x = x - (x - state.offset.x) * ratio;
    state.offset.y = y - (y - state.offset.y) * ratio;
    state.scale = scale; syncZoom(); transform();
}
function screenPoint(event) {
    const bounds = scene.getBoundingClientRect();
    return { x: event.clientX - bounds.left, y: event.clientY - bounds.top };
}
function project(event) {
    const p = screenPoint(event);
    return { column: (p.x - state.offset.x) / state.scale, row: (p.y - state.offset.y) / state.scale };
}
function clamp(p) {
    const image = currentImage();
    return { column: Math.max(0, Math.min(image.width - 1, p.column)),
        row: Math.max(0, Math.min(image.height - 1, p.row)) };
}
function fresh(shape, a, b = a) {
    const base = { shape, row: (a.row + b.row) / 2, column: (a.column + b.column) / 2,
        half_width: Math.max(.5, Math.abs(a.column - b.column) / 2),
        half_height: Math.max(.5, Math.abs(a.row - b.row) / 2), angle: 0 };
    if (shape === "line") base.points = [a, b];
    return base;
}
function shapeElement(g, selected, label) {
    const group = create("g");
    const style = { class: "selection-shape", stroke: selected ? "#ffbf59" : "#39c9ba", fill: selected ? "#ffbf59" : "#39c9ba" };
    let shape;
    if (g.shape === "point") shape = create("circle", { ...style, cx: g.column, cy: g.row, r: 5 / state.scale });
    else if (g.shape === "line" || g.shape === "polygon") {
        shape = create(g.shape === "line" ? "polyline" : "polygon", { ...style,
            points: (g.points ?? []).map(p => p.column + "," + p.row).join(" ") });
        if (g.shape === "line") shape.setAttribute("fill", "none");
    } else {
        shape = create("rect", { ...style, x: -g.half_width, y: -g.half_height,
            width: g.half_width * 2, height: g.half_height * 2,
            transform: "translate(" + g.column + " " + g.row + ") rotate(" + (-g.angle * 180 / Math.PI) + ")" });
    }
    group.append(shape);
    if (label) {
        const p = g.points?.[0] ?? { row: g.row - (g.half_height || 0), column: g.column };
        const text = create("text", { x: p.column, y: p.row - 9 / state.scale, class: "selection-label",
            "font-size": 12 / state.scale, "stroke-width": 3 / state.scale });
        text.textContent = label; group.append(text);
    }
    return group;
}
function beginEdit(event, kind, extra) {
    if (event.button !== 0 || state.busy || state.editing || !state.imageReady) return;
    event.stopPropagation();
    gesture = { kind, start: project(event), original: structuredClone(state.geometry), ...extra };
    scene.setPointerCapture(event.pointerId);
}
function drawHandles(g) {
    const layer = $("handles");
    const handle = (point, kind, data = {}, attributes = {}) => {
        const circle = create("circle", { class: "handle", cx: point.column, cy: point.row, r: 5 / state.scale,
            "data-handle": kind, ...attributes });
        circle.onpointerdown = event => beginEdit(event, kind, data);
        layer.append(circle);
    };
    if (g.shape === "rectangle" || g.shape === "rotated_rectangle") {
        for (const x of [-1, 0, 1]) for (const y of [-1, 0, 1]) {
            if (!x && !y) continue;
            handle(geo.world(g, x * g.half_width, y * g.half_height), "resize", { handle: [x, y] },
                { "data-x": x, "data-y": y });
        }
        if (allowedShapes().includes("rotated_rectangle")) {
            const top = geo.world(g, 0, -g.half_height);
            const rotate = geo.world(g, 0, -g.half_height - 26 / state.scale);
            layer.append(create("line", { x1: top.column, y1: top.row, x2: rotate.column, y2: rotate.row,
                stroke: "#fff", "stroke-width": 1 / state.scale }));
            handle(rotate, "rotate", {}, { class: "handle rotate-handle", r: 6 / state.scale });
        }
    } else if (g.points) g.points.forEach((p, index) => handle(p, "vertex", { index }, { "data-index": index }));
    else handle({ row: g.row, column: g.column }, "move");
}
function draw() {
    $("rois").replaceChildren(); $("draft").replaceChildren(); $("handles").replaceChildren();
    for (const roi of selections()) {
        if (roi.id === state.roiId) continue;
        if (guided() && !state.assigned.includes(roi.id) && !state.extras.includes(roi.id)) continue;
        const group = shapeElement(roi.geometry, !guided() && state.chosen.has(roi.id),
            purposes()[state.assigned.indexOf(roi.id)] ?? roi.name);
        group.onpointerdown = event => {
            if (guided() || state.mode !== "pan" || spaceDown) return;
            event.stopPropagation(); edit(() => select(roi))();
        };
        $("rois").append(group);
    }
    if (state.geometry) {
        const purpose = state.roiId ? state.assigned.indexOf(state.roiId) : state.draftPurpose;
        const g = shapeElement(state.geometry, true, purposes()[purpose] ?? ($("roiName").value || "新選取"));
        g.onpointerdown = event => { if (state.mode === "pan" && !spaceDown) beginEdit(event, "move"); };
        $("draft").append(g); drawHandles(state.geometry);
    }
    if (polygon.length) $("draft").append(shapeElement({ shape: "polygon", points: polygon }, true, ""));
    $("finishPolygon").hidden = state.mode !== "polygon";
    $("finishPolygon").disabled = polygon.length < 3;
}
function render() {
    const hasGeometry = !!state.geometry || !!currentSelection();
    $("roiActions").hidden = !hasGeometry;
    const completed = state.interaction && state.interaction.state !== "pending";
    $("inputView").hidden = !!completed; $("completed").hidden = !completed;
    $("complete").hidden = !!completed; $("cancel").hidden = !!completed;
    const hasDraft = state.geometry && !state.roiId && gesture?.kind !== "draw";
    const filled = state.assigned.filter(Boolean).length;
    document.body.classList.toggle("guided-rois", guided());
    $("guidedRois").hidden = !guided();
    $("freeHeading").hidden = guided();
    $("roiHelp").hidden = guided();
    $("roiList").hidden = guided();
    $("roiActions").hidden = !hasGeometry || guided();
    $("roiNameLabel").hidden = guided() && state.activeSlot !== -1;
    $("roiNameCaption").textContent = guided() ? "補充 ROI 名稱" : "名稱（可不填）";
    $("roiForm").hidden = !allowedShapes().length || (guided() && state.activeSlot === null);
    $("imageList").disabled = !state.task?.images.length || (guided() && state.activeSlot !== null);
    $("clear").disabled = state.editing || !canAdd() || !state.imageReady;
    document.querySelectorAll("button[data-mode]").forEach(b => {
        const mode = b.dataset.mode;
        const compatible = !state.geometry || (mode.includes("rectangle") && state.geometry.shape.includes("rectangle"));
        b.disabled = state.editing || (mode !== "pan" && (!state.imageReady ||
            (guided() && (state.activeSlot === null || !compatible))));
    });
    $("complete").disabled = state.busy || state.editing || (guided() &&
        (purposes().length > filled || state.activeSlot !== null));
    $("complete").textContent = guided() ? "確認並送出" : "送出並繼續";
    if (completed) {
        const cancelled = state.interaction.state === "cancelled";
        $("completedIcon").textContent = cancelled ? "—" : "✓";
        $("completedTitle").textContent = state.sent ? (cancelled ? "已取消，並送回對話" : "已送回對話")
            : (cancelled ? "已取消這次選取" : "資訊已保存");
        const names = selectionNames();
        $("completedSummary").textContent = names.join("、") +
            (state.interaction.answer ? "\n" + state.interaction.answer : "") +
            (cancelled ? "可以回到對話繼續討論。" : "\n將這份資訊帶回原本的對話。");
    }
    if (guided()) { renderGuided(filled); draw(); return; }
    $("roiList").replaceChildren();
    const rows = [...selections()];
    if (hasDraft) rows.push({ id: "", name: $("roiName").value || "新區域", geometry: state.geometry });
    for (const roi of rows) {
        const li = document.createElement("li"), choose = document.createElement("button"), remove = document.createElement("button");
        li.dataset.current = String(roi.id === state.roiId);
        if (roi.id) {
            const check = document.createElement("input");
            check.type = "checkbox"; check.checked = state.chosen.has(roi.id);
            check.setAttribute("aria-label", "提供 " + roi.name);
            check.onchange = () => check.checked ? state.chosen.add(roi.id) : state.chosen.delete(roi.id);
            li.append(check);
        }
        choose.type = "button"; choose.textContent = roi.name + " · " + shapeNames[roi.geometry.shape];
        choose.onclick = edit(() => roi.id ? select(roi) : setMode("pan"));
        remove.type = "button"; remove.textContent = "刪除"; remove.className = "remove-roi";
        remove.setAttribute("aria-label", "刪除 " + roi.name);
        remove.onclick = edit(() => deleteRoi(roi));
        li.append(choose, remove);
        $("roiList").append(li);
    }
    draw();
}
function renderGuided(filled) {
    const active = state.activeSlot !== null, locked = active || state.editing || state.busy;
    $("guidedProgress").textContent = "已完成 " + filled + "／" + purposes().length;
    $("activeRoi").textContent = active ? (state.geometry ? "正在編輯 " : "正在新增 ") + activeRoiName() : "設定 ROI";
    $("activeRoiHint").textContent = active
        ? (state.geometry ? "拖曳方框或控制點調整，完成後回到清單。" : "在影像上畫出這個 ROI。")
        : (filled === purposes().length ? "可回頭編輯任一 ROI，或確認送出。" : "從下方確認草稿或新增 ROI。");
    $("finishRoi").hidden = !active;
    $("finishRoi").disabled = !state.geometry || state.editing || state.busy || !state.imageReady;
    $("cancelRoi").hidden = !active;
    $("cancelRoi").disabled = state.editing || state.busy;
    $("addExtraRoi").disabled = locked || !state.imageReady || nextPurpose() >= 0;
    function row(name, slot, roi, proposed = false) {
        const li = document.createElement("li");
        const selected = active && state.activeSlot === slot && (!roi || roi.id === state.roiId);
        li.dataset.current = String(selected);
        const label = document.createElement("strong");
        label.textContent = name;
        li.append(label);
        if (selected) {
            const note = document.createElement("span");
            note.textContent = state.geometry ? "編輯中" : "新增中";
            li.append(note);
        } else {
            const button = document.createElement("button");
            button.textContent = proposed ? "確認 ROI" : roi ? "編輯" : "新增 ROI";
            button.setAttribute("aria-label", button.textContent + " " + name);
            button.disabled = locked || !state.imageReady || ((!roi || proposed) && slot !== nextPurpose());
            button.onclick = edit(() => openSlot(slot, roi));
            li.append(button);
            if (roi) {
                const remove = document.createElement("button");
                remove.textContent = "刪除"; remove.className = "remove-roi";
                remove.setAttribute("aria-label", "刪除 " + name);
                remove.disabled = locked;
                remove.onclick = edit(() => deleteRoi(roi));
                li.append(remove);
            }
        }
        return li;
    }
    const find = id => state.task?.rois.find(roi => roi.id === id);
    $("guidedList").replaceChildren(...purposes().map((name, index) => {
        const assigned = find(state.assigned[index]);
        const draft = assigned ? null : draftForPurpose(index);
        return row(name, index, assigned ?? draft, !!draft);
    }));
    $("extraRois").replaceChildren(...state.extras.map(find).filter(Boolean).map(roi => row(roi.name, -1, roi)));
}
async function openSlot(slot, roi) {
    if (state.activeSlot !== null || !state.imageReady) return;
    const assigned = slot >= 0 ? state.assigned[slot] : roi;
    if (!assigned && (slot < 0 ? nextPurpose() >= 0 : slot !== nextPurpose())) return;
    reset();
    state.activeSlot = slot;
    if (roi) {
        if (roi.image_id !== state.imageId) {
            state.imageId = roi.image_id; $("imageList").value = state.imageId;
            await showImage();
        }
        await select(roi);
    } else {
        setMode(lastShape || allowedShapes().find(shape => shape.includes("rectangle")) || allowedShapes()[0]);
        if (slot === -1) { render(); $("roiName").focus(); }
        else scene.focus({ preventScroll: true });
    }
}
function closeSlot() {
    state.activeSlot = null;
    reset(); setMode("pan");
}
$("finishRoi").onclick = edit(async () => {
    if (!state.geometry) return;
    const roi = await saveCurrent();
    if (roi && state.activeSlot !== null && state.activeSlot >= 0) state.assigned[state.activeSlot] = roi.id;
    closeSlot();
    status(nextPurpose() >= 0 ? "此 ROI 已保存。請繼續下一個。"
        : "ROI 已收齊，請按「確認並送出」讓對話接續。");
    requestAnimationFrame(() => {
        const next = nextPurpose();
        const control = next >= 0 ? $("guidedList").children[next]?.querySelector("button") : $("complete");
        control?.focus({ preventScroll: true });
    });
});
$("cancelRoi").onclick = edit(closeSlot);
$("addExtraRoi").onclick = edit(() => openSlot(-1));
function setMode(mode) {
    state.mode = mode; scene.dataset.mode = mode;
    document.querySelectorAll("button[data-mode]").forEach(button => button.setAttribute("aria-pressed", String(button.dataset.mode === mode)));
    const hints = { pan: "點選區域即可編輯。拖曳邊角縮放，拖曳外側圓點旋轉。拖曳空白處可平移影像。",
        polygon: "依序點選頂點，再按完成多邊形。Esc 可取消繪製。", point: "點選位置，再拖曳調整。",
        line: "拖曳指定線的兩端，再用控制點調整。", rectangle: "拖曳畫出矩形，使用邊角調整。",
        rotated_rectangle: "先畫出方框，再拖曳外側圓點旋轉。" };
    $("gestureHint").textContent = hints[mode];
}
function edit(action) {
    return guard(async () => {
        if (state.busy || state.editing) return;
        state.editing = true; $("complete").disabled = true; $("saveRoi").disabled = true;
        $("clear").disabled = true;
        document.querySelectorAll("button[data-mode]").forEach(button => button.disabled = true);
        try { await action(); }
        finally { state.editing = false; $("saveRoi").disabled = false; render(); }
    });
}
async function arm(shape) {
    await saveCurrent();
    if (!canAdd() || !shape) return;
    reset(); lastShape = shape; setMode(shape);
}
document.querySelectorAll("button[data-mode]").forEach(button => button.onclick = edit(() => {
    if (button.dataset.mode === "pan") { polygon = []; setMode("pan"); return; }
    if (guided()) {
        if (state.activeSlot === null) return;
        const shape = button.dataset.mode;
        lastShape = shape;
        if (!state.geometry) { polygon = []; setMode(shape); }
        else if (shape.includes("rectangle") && state.geometry.shape.includes("rectangle"))
            edited({ ...state.geometry, shape, angle: shape === "rectangle" ? 0 : state.geometry.angle });
        return;
    }
    return arm(button.dataset.mode);
}));
$("fit").onclick = fit;
$("zoomOut").onclick = () => { if (state.imageReady) zoom(Math.max(.05, state.scale / 1.2)); };
$("zoomIn").onclick = () => { if (state.imageReady) zoom(Math.min(12, state.scale * 1.2)); };
$("zoom").onchange = () => zoom(Number($("zoom").value));
$("imageList").onchange = edit(async () => { await saveCurrent(); reset(); setMode("pan"); state.imageId = $("imageList").value; await showImage(); });
$("useImage").onchange = () => $("useImage").checked ? state.chosenImages.add(state.imageId) : state.chosenImages.delete(state.imageId);
$("roiName").oninput = () => {
    if (state.geometry) state.dirty = true;
    if (guided() && state.activeSlot === -1)
        $("activeRoi").textContent = (state.geometry ? "正在編輯 " : "正在新增 ") + activeRoiName();
};
$("clear").onclick = edit(() => arm(lastShape || allowedShapes().find(shape => shape.includes("rectangle")) || allowedShapes()[0]));
$("saveRoi").onclick = edit(async () => { await saveCurrent(); status("選取已保留。"); });
async function deleteRoi(roi) {
    if (roi.id) {
        await action("delete_roi", { id: roi.id, revision: roi.revision });
        state.chosen.delete(roi.id);
        state.extras = state.extras.filter(id => id !== roi.id);
        const assignment = state.assigned.indexOf(roi.id);
        if (assignment >= 0) state.assigned[assignment] = null;
        state.task.rois = state.task.rois.filter(item => item.id !== roi.id);
    }
    if (roi.id === state.roiId) reset();
    setMode("pan");
    status("已刪除「" + roi.name + "」。");
}
for (const id of ["row", "column", "halfWidth", "halfHeight", "angle"]) $(id).oninput = () => {
    if ($("row").value === "" || $("column").value === "") return;
    if (state.busy || state.editing || !state.imageReady || (guided() && state.activeSlot === null)) return;
    if (state.geometry?.points) {
        edited(geo.move(state.geometry, { row: Number($("row").value) - state.geometry.row,
            column: Number($("column").value) - state.geometry.column }));
        return;
    }
    const shapes = allowedShapes(), mode = shapes.includes(state.mode) ? state.mode : null;
    const shape = shapes.includes("rotated_rectangle") && Number($("angle").value) !== 0 &&
        (!state.geometry || state.geometry.shape === "rectangle") ? "rotated_rectangle" :
        state.geometry?.shape ?? mode ?? (shapes.includes("rotated_rectangle") ? "rotated_rectangle" : shapes[0]);
    if (!["point", "rectangle", "rotated_rectangle"].includes(shape)) return;
    edited({ ...(state.geometry ?? fresh(shape, { row: 0, column: 0 })), shape,
        row: Number($("row").value), column: Number($("column").value),
        half_width: Number($("halfWidth").value), half_height: Number($("halfHeight").value),
        angle: shape === "rotated_rectangle" ? Number($("angle").value) * Math.PI / 180 : 0 });
    render();
};
scene.onwheel = event => {
    if (!currentImage()) return;
    event.preventDefault();
    const p = screenPoint(event);
    zoom(Math.max(.05, Math.min(12, state.scale * (event.deltaY < 0 ? 1.15 : 1 / 1.15))), p.x, p.y);
};
scene.onpointerdown = event => {
    if (!currentImage() || !state.imageReady || event.button !== 0 || state.busy || state.editing) return;
    const point = project(event);
    if (state.mode === "pan" || spaceDown) {
        gesture = { kind: "pan", startScreen: screenPoint(event), offset: structuredClone(state.offset) };
        scene.setPointerCapture(event.pointerId); return;
    }
    const bounded = clamp(point);
    if ((guided() && (state.activeSlot === null || state.geometry)) ||
        point.row !== bounded.row || point.column !== bounded.column) return;
    if (state.mode === "polygon") {
        if (event.detail <= 1) { polygon.push(point); draw(); }
        return;
    }
    if (state.mode === "point") {
        edited(fresh("point", point)); setMode("pan"); render(); return;
    }
    gesture = { kind: "draw", start: point, startScreen: screenPoint(event) };
    scene.setPointerCapture(event.pointerId);
};
scene.onpointermove = event => {
    const point = project(event);
    $("pointer").textContent = "row " + point.row.toFixed(1) + " · col " + point.column.toFixed(1);
    if (!gesture) return;
    if (gesture.kind === "pan") {
        const p = screenPoint(event);
        state.offset.x = gesture.offset.x + p.x - gesture.startScreen.x;
        state.offset.y = gesture.offset.y + p.y - gesture.startScreen.y; transform();
    } else if (gesture.kind === "draw") {
        const p = screenPoint(event);
        if (state.geometry || Math.hypot(p.x - gesture.startScreen.x, p.y - gesture.startScreen.y) >= 4)
            edited(fresh(state.mode, gesture.start, clamp(point)));
    }
    else if (gesture.kind === "move") edited(geo.move(gesture.original, { row: point.row - gesture.start.row, column: point.column - gesture.start.column }));
    else if (gesture.kind === "resize") edited(geo.resize(gesture.original, gesture.handle, point));
    else if (gesture.kind === "rotate") edited(geo.rotate(gesture.original, gesture.start, point));
    else if (gesture.kind === "vertex") {
        const g = structuredClone(gesture.original); g.points[gesture.index] = clamp(point); edited(g);
    }
};
scene.onpointerup = () => {
    if (gesture?.kind === "draw" && state.geometry) setMode("pan");
    gesture = null; render();
};
scene.onpointercancel = () => {
    if (gesture?.kind === "draw") reset();
    gesture = null; render();
};
function finishPolygon() {
    if (polygon.length < 3) return;
    const points = polygon; polygon = [];
    edited({ ...fresh("polygon", points[0]), points }); setMode("pan"); render();
}
scene.ondblclick = () => { if (state.mode === "polygon") finishPolygon(); };
$("finishPolygon").onclick = finishPolygon;
addEventListener("keydown", event => {
    if (event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement) return;
    if (event.code === "Space" && event.target === scene) { event.preventDefault(); spaceDown = true; }
    if (event.key === "Escape" && !state.busy && !state.editing) {
        if (guided() && state.activeSlot !== null) { closeSlot(); render(); return; }
        gesture = null; polygon = []; setMode("pan");
        const roi = currentSelection();
        if (roi) { state.geometry = structuredClone(roi.geometry); state.dirty = false; $("roiName").value = roi.name; form(roi.geometry); }
        else reset();
        render();
    }
});
scene.addEventListener("keydown", event => {
    const moves = { ArrowLeft: [32,0], ArrowRight: [-32,0], ArrowUp: [0,32], ArrowDown: [0,-32] };
    if (moves[event.key]) {
        event.preventDefault(); const [x,y] = moves[event.key]; state.offset.x += x; state.offset.y += y; transform();
    } else if (event.key === "+" || event.key === "=") { event.preventDefault(); zoom(state.scale * 1.2); }
    else if (event.key === "-") { event.preventDefault(); zoom(state.scale / 1.2); }
});
addEventListener("keyup", event => { if (event.code === "Space") spaceDown = false; });
function selectionNames() {
    const names = (state.interaction.selections ?? []).map((ref, index) => {
        const name = state.task.rois.find(roi => roi.id === ref.id)?.name ?? ref.id;
        const purpose = purposes()[index];
        return purpose ? purpose + "：" + name : name;
    });
    for (const ref of state.interaction.supplemental_selections ?? [])
        names.push("補充 ROI：" + (state.task.rois.find(roi => roi.id === ref.id)?.name ?? ref.id));
    return names;
}
function continuation() {
    const r = state.interaction, names = selectionNames();
    return "我已" + (r.state === "cancelled" ? "取消" : "完成") + "「" + r.question + "」。" +
        (names.length ? "提供了 " + names.join("、") + "。" : "") +
        "請根據這份資訊繼續。";
}
async function resume() {
    if (!state.interaction || state.sending || state.sent) return;
    const text = continuation();
    if (embedded && state.host.message) {
        state.sending = true;
        $("resume").disabled = true;
        $("reopen").disabled = true;
        status("ROI 已保存，正在送回這段對話…");
        try {
            const context = { session_id: state.interaction.session_id, interaction_id: state.interaction.id,
                revision: state.interaction.revision, submission_id: state.interaction.submission_id,
                state: state.interaction.state, selections: state.interaction.selections,
                roi_assignments: state.interaction.roi_assignments,
                supplemental_selections: state.interaction.supplemental_selections, answer: state.interaction.answer };
            if (state.host.updateModelContext)
                await rpc("ui/update-model-context", { content: [{ type: "text", text: JSON.stringify(context) }] });
            const params = { role: "user", content: [{ type: "text", text }] };
            if (state.host.experimental?.["openai/message"]) params._meta = { "openai/message": { target: "active", send: true } };
            await rpc("ui/message", params);
            state.sent = true; $("resume").hidden = true;
            $("completedTitle").textContent = state.interaction.state === "cancelled" ? "已取消，並送回對話" : "已送回對話";
            await action("host_status", { host_info: state.hostInfo, embedded: true, can_message: true,
                can_update_context: !!state.host.updateModelContext, continuation: "message_acknowledged",
                interaction_id: state.interaction.id, revision: state.interaction.revision });
        } catch (error) {
            if (!state.sent) status("ROI 已保存。若 Chat 尚未接續，可以重試送回對話。 " + (error.message || error), true);
        } finally {
            if (state.sent) status("已送回原本的對話，會自動接續，不用再輸入「完成」。");
            state.sending = false;
            $("resume").disabled = false;
            $("reopen").disabled = false;
        }
        return;
    }
    if (embedded) {
        status("選取已保存；目前 host 沒有提供對話送出能力。可直接在這段 Chat 繼續，資訊不會遺失。", true);
        return;
    }
    status("這是開發預覽。正式互動請由 Chat 的 MCP App 開啟；選取資料已保存。");
}
async function submit(cancelled) {
    if (state.busy || state.editing || !state.task || (!cancelled && guided() && state.activeSlot !== null)) return;
    state.busy = true; $("complete").disabled = true; $("cancel").disabled = true;
    try {
        if (!cancelled) await saveCurrent();
        if (!state.interaction) {
            const refs = [...state.chosen].map(id => state.task.rois.find(r => r.id === id)).filter(Boolean);
            await action("confirm", refs.map(r => ({ id: r.id, revision: r.revision })));
            status("選取已確認，可以回到對話使用。"); return;
        }
        state.submissionId ??= Array.from(crypto.getRandomValues(new Uint8Array(16)),
            byte => byte.toString(16).padStart(2, "0")).join("");
        const ids = purposes().length ? state.assigned : [...state.chosen];
        const refs = ids.map(id => state.task.rois.find(r => r.id === id)).filter(Boolean)
            .map(r => ({ id: r.id, revision: r.revision }));
        const supplemental = state.extras.map(id => state.task.rois.find(r => r.id === id)).filter(Boolean)
            .map(r => ({ id: r.id, revision: r.revision }));
        state.interaction = await action("complete", { id: state.interaction.id, revision: state.interaction.revision,
            submission_id: state.submissionId, state: cancelled ? "cancelled" : "completed",
            selections: refs, supplemental_selections: supplemental, image_ids: [...state.chosenImages], answer: $("answer").value || null });
        render(); await resume();
    } finally { state.busy = false; $("cancel").disabled = false; render(); }
}
$("complete").onclick = guard(() => submit(false));
$("cancel").onclick = guard(() => submit(true));
$("resume").onclick = guard(resume);
$("reopen").onclick = guard(async () => {
    state.interaction = await action("reopen"); state.sent = false; state.submissionId = null;
    $("resume").hidden = false; $("returnText").hidden = true; render();
    status("可以調整選取，再完成並繼續。");
});
$("file").onchange = edit(async () => {
    const file = $("file").files[0];
    if (!file) return;
    await saveCurrent(); status("正在匯入影像…");
    if (embedded) {
        const base64 = await new Promise((resolve, reject) => {
            const reader = new FileReader();
            reader.onload = () => resolve(String(reader.result).split(",")[1]);
            reader.onerror = () => reject(reader.error); reader.readAsDataURL(file);
        });
        await tool("halcon_ui_upload", { name: file.name, base64 });
    } else {
        const response = await fetch("/api/upload?name=" + encodeURIComponent(file.name),
            { method: "POST", headers: { "X-Halcon-View": state.token }, body: file });
        if (!response.ok) throw new Error((await response.json()).message);
    }
    reset(); state.imageId = ""; $("file").value = ""; await load();
    state.imageId = state.task.images.at(-1).id; $("imageList").value = state.imageId; await showImage(); render();
});
$("attachment").onclick = edit(async () => {
    await tool("halcon_ui_import_attachment", {}); $("attachment").hidden = true; await load();
});
const toolPaths = { pan:"M8 4v16M4 8h16M5 5l3-3 3 3M5 19l3 3 3-3M3 5l-3 3 3 3M19 5l3 3-3 3",
    rectangle:"M4 5h16v14H4z", rotated_rectangle:"M12 2l10 10-10 10L2 12z",
    point:"M12 3v4m0 10v4M3 12h4m10 0h4M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0",
    line:"M5 19L19 5M3 17h4v4H3zM17 3h4v4h-4z", polygon:"M4 7l8-4 8 6-3 11-12-3z" };
for (const button of document.querySelectorAll("button[data-mode]")) {
    const svg = create("svg", {viewBox:"0 0 24 24", "aria-hidden":"true"});
    svg.append(create("path", {d:toolPaths[button.dataset.mode]})); button.prepend(svg);
}
setMode("pan");
if (!embedded) load().catch(report);

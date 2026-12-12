"use strict";
const $ = id => document.getElementById(id);
const embedded = parent !== window, geo = window.SelectionGeometry;
const I18N = {
    en: {
        title: "Visual Input · HALCON",
        eyebrow: "HALCON / Visual Input",
        loadingQuestion: "Loading question…",
        defaultQuestion: "Please indicate the required visual information",
        langGroup: "Language",
        togglePanel: "Panel",
        fullscreen: "Fullscreen",
        exitFullscreen: "Exit fullscreen",
        openBrowser: "Pop out",
        saveOnly: "Save",
        cancel: "Cancel",
        editorSection: "Image selection",
        imageList: "Select image",
        loadImage: "Load image",
        useAttachment: "Use attachment",
        fit: "Fit",
        zoomOut: "Zoom out",
        zoomIn: "Zoom in",
        zoomSelect: "Zoom level",
        drawingTools: "Selection tools",
        toolPan: "Select / Pan",
        toolRectangle: "Rectangle",
        toolRotatedRectangle: "Rotated rect",
        toolPoint: "Point",
        toolLine: "Line",
        toolPolygon: "Polygon",
        finishPolygon: "Finish polygon",
        sceneAria: "Image and editable selections, arrow keys to pan, +/- to zoom",
        preparingImage: "Preparing image…",
        retryImage: "Reload image",
        defaultHint: "Drag the box to move. Use handles to resize or rotate. Hold Space to pan.",
        guidedSection: "Required ROIs",
        setRois: "Set ROIs",
        finishRoi: "Finish ROI",
        cancelRoi: "Cancel edit",
        guidedList: "Assigned ROIs",
        extraRois: "Additional ROIs",
        addExtraRoi: "＋ Add extra ROI",
        yourSelections: "Your selections",
        addNew: "Add",
        useCurrentImage: "Use current image",
        roiList: "Selected regions",
        nameOptional: "Name (optional)",
        extraRoiName: "Extra ROI name",
        extraRoiFallback: "Extra ROI",
        namePlaceholder: "Region A, Region B…",
        exactCoords: "Exact coordinates",
        coordRow: "Row",
        coordColumn: "Column",
        coordHalfWidth: "Half width",
        coordHalfHeight: "Half height",
        coordAngle: "CCW angle °",
        saveSelection: "Save selection",
        notesLabel: "Notes",
        notesPlaceholder: "Add notes if needed",
        roiHelp: "Check the regions to include. Any current edit is saved automatically on submit.",
        completedSaved: "Selection saved",
        retryResume: "Retry send to chat",
        reopenEdit: "Edit selection",
        returnTextAria: "Text returned to chat",
        connecting: "Connecting…",
        submitContinue: "Submit & continue",
        confirmSubmit: "Confirm & submit",
        shapes: { point: "Point", line: "Line", polygon: "Polygon", rectangle: "Rectangle", rotated_rectangle: "Rotated rect" },
        hints: {
            pan: "Click a region to edit. Drag corners to resize, outer handle to rotate. Drag empty area to pan.",
            polygon: "Click vertices in order, then click Finish polygon. Press Esc to cancel.",
            point: "Click to place a point, then drag to adjust.",
            line: "Drag to define both endpoints, then use handles to adjust.",
            rectangle: "Drag to draw a rectangle, then use corners to adjust.",
            rotated_rectangle: "Draw a rectangle first, then drag the outer handle to rotate."
        },
        timeoutHost: "No response from the chat host. You can retry.",
        loadingQuestionImage: "Loading question and image…",
        imageNotLoaded: "Image failed to load. You can retry here; your edits are preserved.",
        openEditorInBrowser: "Open editor in browser",
        widgetBlocked: "This host restricts embedded widget callbacks. Open the local browser editor below to draw & submit, then return to chat to continue.",
        operationFailed: "Operation failed.",
        useChatLink: "Please open this view from the active chat interaction.",
        readyPrompt: "Provide the requested information, then submit to continue.",
        loadingImageNamed: name => `Loading "${name}"…`,
        noImagePrompt: "Please load an image for this task.",
        loadingImage: "Loading image…",
        localOnlyEmpty: "Image previews are restricted for this task. Confirm preview permission in chat or enter coordinates directly.",
        localOnlyStatus: "Inline image preview is restricted for this task.",
        noPreviewData: "No image preview data received. Please reload.",
        cannotReadPreview: "Unable to load image preview.",
        imageLoaded: "Image loaded. Edit selections and submit when ready.",
        nameExtraRequired: "Please enter a name for the extra ROI.",
        newSelection: "New selection",
        newRegion: "New region",
        includeAria: name => `Include ${name}`,
        deleteLabel: "Delete",
        deleteAria: name => `Delete ${name}`,
        progress: (filled, total) => `Completed ${filled}/${total}`,
        editingPrefix: "Editing ",
        addingPrefix: "Adding ",
        hintAdjust: "Drag the box or handles to adjust, then finish to return to the list.",
        hintDraw: "Draw this ROI on the image.",
        hintAllDone: "Edit any ROI below, or confirm and submit.",
        hintNext: "Confirm a draft or add an ROI below.",
        statusEditing: "Editing",
        statusAdding: "Adding",
        confirmRoi: "Confirm ROI",
        editRoi: "Edit",
        addRoi: "Add ROI",
        roiSavedNext: "ROI saved. Continue to the next one.",
        roiAllReady: "All ROIs are ready. Click \"Confirm & submit\" to continue the chat.",
        selectionSaved: "Selection saved.",
        deletedNamed: name => `Deleted "${name}".`,
        completedSentCancelled: "Cancelled and sent to chat",
        completedSent: "Sent back to chat",
        completedCancelled: "Selection cancelled",
        completedInfoSaved: "Information saved",
        cancelledSummary: "You can return to chat to continue.",
        submittedSummary: "\nThis information will be sent back to the conversation.",
        listSep: ", ",
        purposeSep: ": ",
        extraPrefix: "Extra ROI: ",
        continuation: (cancelled, question, names) =>
            `I ${cancelled ? "cancelled" : "completed"} "${question}".` +
            (names.length ? ` Provided ${names.join(", ")}.` : "") +
            " Please continue with this information.",
        sendingBack: "ROI saved. Sending back to this chat…",
        sendFailedPrefix: "ROI saved. If chat did not continue, retry sending back. ",
        sentAutoContinue: "Sent back to the conversation; it will continue automatically.",
        noHostMessage: "Selection saved, but this host does not support sending messages automatically. Return to chat to continue.",
        devPreviewSaved: "This is a development preview. Open via MCP App in chat for full flow; selections are saved.",
        confirmStandalone: "Selection confirmed. You can return to chat to use it.",
        reopenedStatus: "You can adjust selections and submit again.",
        importingImage: "Importing image…",
        filmPrev: "← Prev",
        filmNext: "Next →",
        splitSwap: "Edit Reference",
        syncView: "Sync zoom/pan",
        stackLightLabel: "Layer:",
        stackBlend: "Blend",
        cancelPendingPair: "Cancel current point",
        serverErrors: {
            invalid_roi: "Keep the ROI completely inside the original image.",
            duplicate_name: "This image already has an ROI with that name.",
            roi_count_mismatch: "Complete all required ROI slots before submitting.",
            pairs_required: "Please complete the minimum number of Left/Right point pairs.",
            answer_required: "Select an image or ROI, or enter a note before submitting.",
            invalid_selection: "This selection is not valid for the current interaction.",
            forbidden: "This view link has expired. Please reopen the interaction from chat.",
            stale_revision: "This interaction was updated. Reloading the latest state.",
            interaction_completed: "This interaction is already completed. Click Edit selection to revise.",
            preview_forbidden: "Image preview is restricted for this session.",
            source_unavailable: "Original image file could not be read.",
            invalid_payload: "Invalid input data. Please retry.",
            not_found: "Requested item was not found in this task."
        }
    },
    "zh-Hant": {
        title: "提供影像資訊 · HALCON",
        eyebrow: "HALCON / 提供視覺資訊",
        loadingQuestion: "正在讀取問題…",
        defaultQuestion: "請指出這次需要的影像資訊",
        langGroup: "語言",
        cancel: "取消",
        editorSection: "影像選取",
        imageList: "選擇影像",
        loadImage: "載入影像",
        useAttachment: "使用聊天附件",
        fit: "適應",
        zoomOut: "縮小",
        zoomIn: "放大",
        zoomSelect: "縮放比例",
        drawingTools: "選取工具",
        toolPan: "選取／平移",
        toolRectangle: "矩形",
        toolRotatedRectangle: "旋轉矩形",
        toolPoint: "點",
        toolLine: "線",
        toolPolygon: "多邊形",
        finishPolygon: "完成多邊形",
        sceneAria: "影像與可編輯選取，方向鍵平移，加減鍵縮放",
        preparingImage: "正在準備影像…",
        retryImage: "重新載入影像",
        defaultHint: "拖曳框線移動選取。使用控制點縮放或旋轉。按住空白鍵可平移影像。",
        guidedSection: "這次需要的 ROI",
        setRois: "設定 ROI",
        finishRoi: "完成 ROI",
        cancelRoi: "取消本次編輯",
        guidedList: "指定 ROI",
        extraRois: "補充 ROI",
        addExtraRoi: "＋ 補充 ROI",
        yourSelections: "你的選取",
        addNew: "新增",
        useCurrentImage: "選用目前這張影像",
        roiList: "選取區域",
        nameOptional: "名稱（可不填）",
        extraRoiName: "補充 ROI 名稱",
        extraRoiFallback: "補充 ROI",
        namePlaceholder: "區域 A、區域 B…",
        exactCoords: "精確座標",
        coordRow: "列 row",
        coordColumn: "欄 column",
        coordHalfWidth: "半寬",
        coordHalfHeight: "半高",
        coordAngle: "逆時針角度 °",
        saveSelection: "儲存選取",
        notesLabel: "補充說明",
        notesPlaceholder: "需要補充時再填寫",
        roiHelp: "勾選這次要提供的區域。送出時會自動儲存目前的編輯。",
        completedSaved: "選取已保存",
        retryResume: "重試送回對話",
        reopenEdit: "修改選取",
        returnTextAria: "返回對話的內容",
        connecting: "正在連線…",
        submitContinue: "送出並繼續",
        confirmSubmit: "確認並送出",
        togglePanel: "面板",
        fullscreen: "全螢幕",
        exitFullscreen: "離開全螢幕",
        openBrowser: "獨立視窗",
        saveOnly: "儲存",
        shapes: { point: "點", line: "線", polygon: "多邊形", rectangle: "矩形", rotated_rectangle: "旋轉矩形" },
        hints: {
            pan: "點選區域即可編輯。拖曳邊角縮放，拖曳外側圓點旋轉。拖曳空白處可平移影像。",
            polygon: "依序點選頂點，再按完成多邊形。Esc 可取消繪製。",
            point: "點選位置，再拖曳調整。",
            line: "拖曳指定線的兩端，再用控制點調整。",
            rectangle: "拖曳畫出矩形，使用邊角調整。",
            rotated_rectangle: "先畫出方框，再拖曳外側圓點旋轉。"
        },
        timeoutHost: "未收到對話主程式的回覆，可重試。",
        loadingQuestionImage: "正在讀取這次問題與影像…",
        imageNotLoaded: "影像尚未載入。可以在這裡重試，已提供的資訊會保留。",
        openEditorInBrowser: "在本機瀏覽器開啟編輯器",
        widgetBlocked: "目前主機限制內嵌視窗回呼本機工具。請點下方按鈕在本機瀏覽器開啟編輯器完成框選與送出，再回到對話請 AI 繼續。",
        operationFailed: "操作失敗。",
        useChatLink: "請使用這次對話提供的互動連結。",
        readyPrompt: "提供這次需要的資訊，完成後繼續對話。",
        loadingImageNamed: name => `正在載入「${name}」…`,
        noImagePrompt: "請載入這次需要的影像。",
        loadingImage: "正在載入影像…",
        localOnlyEmpty: "這次任務限制影像預覽。請在 Chat 確認是否允許必要的內嵌預覽，或直接提供座標。",
        localOnlyStatus: "這次任務限制內嵌影像預覽。",
        noPreviewData: "未收到影像預覽資料，請重新載入。",
        cannotReadPreview: "無法讀取影像預覽。",
        imageLoaded: "影像已載入，可編輯選取後送出。",
        nameExtraRequired: "請為補充 ROI 命名。",
        newSelection: "新選取",
        newRegion: "新區域",
        includeAria: name => `提供 ${name}`,
        deleteLabel: "刪除",
        deleteAria: name => `刪除 ${name}`,
        progress: (filled, total) => `已完成 ${filled}／${total}`,
        editingPrefix: "正在編輯 ",
        addingPrefix: "正在新增 ",
        hintAdjust: "拖曳方框或控制點調整，完成後回到清單。",
        hintDraw: "在影像上畫出這個 ROI。",
        hintAllDone: "可回頭編輯任一 ROI，或確認送出。",
        hintNext: "從下方確認草稿或新增 ROI。",
        statusEditing: "編輯中",
        statusAdding: "新增中",
        confirmRoi: "確認 ROI",
        editRoi: "編輯",
        addRoi: "新增 ROI",
        roiSavedNext: "此 ROI 已保存。請繼續下一個。",
        roiAllReady: "ROI 已收齊，請按「確認並送出」讓對話接續。",
        selectionSaved: "選取已保留。",
        deletedNamed: name => `已刪除「${name}」。`,
        completedSentCancelled: "已取消，並送回對話",
        completedSent: "已送回對話",
        completedCancelled: "已取消這次選取",
        completedInfoSaved: "資訊已保存",
        cancelledSummary: "可以回到對話繼續討論。",
        submittedSummary: "\n將這份資訊帶回原本的對話。",
        listSep: "、",
        purposeSep: "：",
        extraPrefix: "補充 ROI：",
        continuation: (cancelled, question, names) =>
            "我已" + (cancelled ? "取消" : "完成") + "「" + question + "」。" +
            (names.length ? "提供了 " + names.join("、") + "。" : "") +
            "請根據這份資訊繼續。",
        sendingBack: "ROI 已保存，正在送回這段對話…",
        sendFailedPrefix: "ROI 已保存。若 Chat 尚未接續，可以重試送回對話。 ",
        sentAutoContinue: "已送回原本的對話，會自動接續，不用再輸入「完成」。",
        noHostMessage: "選取已保存；目前 host 沒有提供對話送出能力。可直接在這段 Chat 繼續，資訊不會遺失。",
        devPreviewSaved: "這是開發預覽。正式互動請由 Chat 的 MCP App 開啟；選取資料已保存。",
        confirmStandalone: "選取已確認，可以回到對話使用。",
        reopenedStatus: "可以調整選取，再完成並繼續。",
        importingImage: "正在匯入影像…",
        filmPrev: "← 上一張",
        filmNext: "下一張 →",
        splitSwap: "切換編輯參考圖",
        syncView: "同步縮放平移",
        stackLightLabel: "光源圖層：",
        stackBlend: "疊圖",
        cancelPendingPair: "取消目前單邊點",
        serverErrors: {
            invalid_roi: "ROI 四個角必須完全落在原圖範圍內，請稍微往內調整後再試。",
            duplicate_name: "這張影像已經有相同名稱的 ROI，請更換名稱。",
            roi_count_mismatch: "請先完成所有指定欄位的 ROI 再送出。",
            pairs_required: "請先完成至少所需組數的左右同名點配對再送出。",
            answer_required: "請至少選擇影像、畫出 ROI 或填寫說明後再送出。",
            invalid_selection: "目前的選取不符合這次互動的允許範圍或形狀。",
            forbidden: "這個互動連結已失效，請回到對話重新開啟。",
            stale_revision: "互動狀態已更新，請重新載入最新狀態。",
            interaction_completed: "這次互動已完成；如需修改請按「修改選取」。",
            preview_forbidden: "此任務設定為本機模式，限制內嵌影像預覽。",
            source_unavailable: "無法讀取原始影像檔案。",
            invalid_payload: "送出的資料格式不正確，請重試。",
            not_found: "此任務中找不到對應的項目。"
        }
    }
};
const state = { token: embedded ? "" : location.hash.slice(1), task: null, interaction: null, imageId: "",
    roiId: "", geometry: null, dirty: false, chosen: new Set(), chosenImages: new Set(),
    assigned: [], draftPurpose: -1, activeSlot: null, extras: [], editing: false,
    mode: "pan", scale: 1, offset: { x: 0, y: 0 }, host: {}, busy: false, sent: false, sending: false, imageReady: false,
    lang: "en", manualLang: null, lastStatus: null, pairs: [], pendingPairLeft: null, reviewDecisions: new Map() };
const pending = new Map();
const previewCache = new Map();
let sequence = 0, gesture = null, previewUrl, spaceDown = false, polygon = [];
let contextVersion = 0, imageVersion = 0, hostReady = Promise.resolve();
const scene = $("scene");
const L = () => I18N[state.lang] ?? I18N.en;
const uiMode = () => state.interaction?.ui_mode || "single";
const modeController = () => window.HalconUiModes?.get(uiMode()) ?? {};
const refView = { imageId: "", scale: 1, offset: { x: 0, y: 0 } };
const modeCtx = {
    $, state, L, refView,
    modeId: uiMode,
    currentImage: () => currentImage(),
    create: (...a) => create(...a),
    shapeElement: (...a) => shapeElement(...a),
    getCachedUrl: id => previewCache.get(state.token + ":" + id),
    loadImageUrl: id => loadImageUrl(id),
    switchImage: id => switchImage(id),
    saveCurrent: () => saveCurrent(),
    arm: shape => edit(() => arm(shape))(),
    focusBox: box => focusBox(box),
    loadLineProfile: (a, b) => loadLineProfile(a, b),
    lang: () => state.lang,
    action: (...a) => action(...a),
    deleteRoi: roi => deleteRoi(roi),
    render: () => render(),
    draw: () => draw(),
    fit: () => fit(),
    status: (...a) => status(...a),
    report: err => report(err)
};
const shapeNames = () => L().shapes;
const isChineseText = text => !!text && /[\u3400-\u9FFF\uF900-\uFAFF]/.test(text) && !/[\u3040-\u30FF]/.test(text);
function detectLanguage() {
    if (state.manualLang) return state.manualLang;
    const sample = state.interaction
        ? [state.interaction.question, ...(state.interaction.roi_purposes ?? [])].filter(Boolean).join(" ")
        : (state.task?.session?.name ?? "");
    return isChineseText(sample) ? "zh-Hant" : "en";
}
function applyLanguage(lang) {
    state.lang = I18N[lang] ? lang : "en";
    const t = L();
    document.documentElement.lang = state.lang;
    document.title = t.title;
    document.querySelectorAll("[data-i18n]").forEach(el => {
        const value = t[el.dataset.i18n];
        if (typeof value === "string") el.textContent = value;
    });
    document.querySelectorAll("[data-i18n-aria]").forEach(el => {
        const value = t[el.dataset.i18nAria];
        if (typeof value === "string") el.setAttribute("aria-label", value);
    });
    document.querySelectorAll("[data-i18n-placeholder]").forEach(el => {
        const value = t[el.dataset.i18nPlaceholder];
        if (typeof value === "string") el.placeholder = value;
    });
    document.querySelectorAll(".lang-switch button[data-lang]").forEach(btn => {
        btn.setAttribute("aria-pressed", String(btn.dataset.lang === state.lang));
    });
    if (state.task) {
        const q = state.interaction?.question ?? t.defaultQuestion;
        $("question").textContent = q;
        $("question").title = q;
        if (!state.imageReady && !$("empty").hidden) {
            const img = currentImage();
            if (state.task.session.preview_policy === "local_only" && embedded) $("emptyText").textContent = t.localOnlyEmpty;
            else if (!$("retryImage").hidden) $("emptyText").textContent = t.imageNotLoaded;
            else $("emptyText").textContent = img ? t.loadingImageNamed(img.name) : t.noImagePrompt;
        }
    }
    setMode(state.mode);
    if (state.lastStatus) {
        const { key, args, error } = state.lastStatus;
        const entry = t[key];
        const msg = typeof entry === "function" ? entry(...args) : entry;
        if (msg) status(msg, error, state.lastStatus);
    }
    updateHostActionButtons();
    if ($("fullscreenBtn") && state.hostContext?.displayMode === "fullscreen") {
        $("fullscreenBtn").textContent = t.exitFullscreen;
    }
    render();
}
const currentImage = () => state.task?.images.find(i => i.id === state.imageId);
const selections = () => {
    const rois = state.task?.rois ?? [];
    return modeController().sharedSelections ? rois : rois.filter(r => r.image_id === state.imageId);
};
const currentSelection = () => selections().find(r => r.id === state.roiId);
const purposes = () => state.interaction?.roi_purposes ?? [];
const guided = () => purposes().length > 0;
const activeRoiName = () => purposes()[state.activeSlot] ?? ($("roiName").value.trim() || L().extraRoiFallback);
const allowedShapes = () => Object.keys(shapeNames()).filter(shape => !state.interaction || state.interaction.operations.includes(shape));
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
function status(message, error = false, keyRef = null) {
    state.lastStatus = keyRef;
    $("status").textContent = message;
    $("status").dataset.error = String(error);
}
function statusKey(key, error = false, ...args) {
    const entry = L()[key];
    const message = typeof entry === "function" ? entry(...args) : entry;
    status(message, error, { key, args, error });
}
function report(error) {
    const msg = error?.message || String(error);
    status(msg, true);
    if (!state.imageReady && state.token) {
        const isWidgetRestricted = embedded && /widget|couldn.?t run|not allowed|forbidden|denied/i.test(msg);
        $("emptyText").textContent = isWidgetRestricted ? L().widgetBlocked : L().imageNotLoaded;
        $("empty").hidden = false;
        $("retryImage").hidden = false;
        const openBtn = $("emptyOpenBrowser");
        const link = $("emptyBrowserLink");
        if (openBtn && embedded && state.browserUrl) {
            openBtn.textContent = L().openEditorInBrowser;
            openBtn.hidden = false;
        }
        if (link && embedded && state.browserUrl) {
            link.href = state.browserUrl;
            link.textContent = state.browserUrl;
            link.hidden = false;
        }
    }
}
function guard(action) { return event => Promise.resolve().then(() => action(event)).catch(report); }
function rpc(method, params) {
    const id = ++sequence;
    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { pending.delete(id); reject(new Error(L().timeoutHost)); }, 20000);
        pending.set(id, { resolve, reject, timer });
        parent.postMessage({ jsonrpc: "2.0", id, method, params }, "*");
    });
}
const notify = (method, params) => parent.postMessage({ jsonrpc: "2.0", method, params }, "*");
function applyHostContext(ctx) {
    if (!ctx) return;
    state.hostContext = { ...(state.hostContext ?? {}), ...ctx };
    const hc = state.hostContext;
    const displayMode = hc.displayMode ?? "inline";
    const maxH = hc.containerDimensions?.maxHeight;
    const isInline = embedded && displayMode !== "fullscreen" && maxH != null && maxH > 0;
    document.documentElement.classList.toggle("layout-inline", isInline);
    // Without an explicit height from the host, keep the editor stable while the chat reflows.
    const unbounded = embedded && displayMode === "inline" && !isInline && !(hc.containerDimensions?.height > 0);
    document.documentElement.classList.toggle("layout-unbounded", unbounded);
    if (isInline) {
        const targetH = Math.min(720, Math.max(460, Math.floor(maxH - 8)));
        document.documentElement.style.setProperty("--inline-height", targetH + "px");
        notify("ui/notifications/size-changed", { width: window.innerWidth, height: targetH });
    } else {
        document.documentElement.style.removeProperty("--inline-height");
    }
    const modes = Array.isArray(hc.availableDisplayModes) ? hc.availableDisplayModes : [];
    const fsBtn = $("fullscreenBtn");
    if (fsBtn) {
        const canFs = embedded && modes.includes("fullscreen");
        fsBtn.hidden = !canFs;
        fsBtn.textContent = displayMode === "fullscreen" ? L().exitFullscreen : L().fullscreen;
        fsBtn.setAttribute("aria-pressed", String(displayMode === "fullscreen"));
    }
    updateHostActionButtons();
    if (state.imageReady) requestAnimationFrame(() => fit());
}
function updateHostActionButtons() {
    const popBtn = $("openBrowserBtn");
    if (popBtn) popBtn.hidden = !(embedded && state.browserUrl && state.host?.openLinks);
    if (embedded && !state.host?.message && !state.host?.updateModelContext) {
        $("complete").textContent = L().saveOnly;
    }
}
$("togglePanelBtn")?.addEventListener("click", () => {
    const main = $("inputView");
    const collapsed = main.classList.toggle("panel-collapsed");
    $("togglePanelBtn").setAttribute("aria-pressed", String(!collapsed));
    if (state.imageReady) requestAnimationFrame(() => fit());
});
$("fullscreenBtn")?.addEventListener("click", guard(async () => {
    const nextMode = state.hostContext?.displayMode === "fullscreen" ? "inline" : "fullscreen";
    const res = await rpc("ui/request-display-mode", { mode: nextMode });
    applyHostContext({ displayMode: res?.mode ?? nextMode });
}));
async function openInLocalBrowser() {
    if (!state.browserUrl) return;
    if (embedded && state.host?.openLinks) {
        try { await rpc("ui/open-link", { url: state.browserUrl }); return; } catch { }
    }
    window.open(state.browserUrl, "_blank", "noopener");
}
$("openBrowserBtn")?.addEventListener("click", guard(openInLocalBrowser));
$("emptyOpenBrowser")?.addEventListener("click", guard(openInLocalBrowser));
if (typeof ResizeObserver !== "undefined" && $("viewport")) {
    let lastVpW = 0, lastVpH = 0;
    new ResizeObserver(() => {
        const r = $("viewport").getBoundingClientRect();
        const w = Math.round(r.width), h = Math.round(r.height);
        if (w <= 0 || h <= 0 || (w === lastVpW && h === lastVpH)) return;
        lastVpW = w; lastVpH = h;
        if (state.imageReady) fit();
    }).observe($("viewport"));
}
if (embedded) {
    document.documentElement.classList.add("embedded");
    addEventListener("message", event => {
        if (event.source !== parent || event.data?.jsonrpc !== "2.0") return;
        const data = event.data;
        if (data.method === "ui/notifications/host-context-changed" && data.params) {
            applyHostContext(data.params);
            return;
        }
        if (data.method === "ui/notifications/tool-input" && data.params?.arguments?.file) $("attachment").hidden = false;
        if (data.method === "ui/notifications/tool-result" && data.params?._meta?.view_token) {
            hostReady.then(() => {
                const token = data.params._meta.view_token;
                if (state.token !== token) {
                    ++imageVersion; state.imageReady = false; state.task = null; state.interaction = null;
                    state.imageId = ""; state.manualLang = null; state.pairs = []; state.pendingPairLeft = null; state.reviewDecisions = new Map();
                    for (const url of previewCache.values()) if (url?.startsWith("blob:")) URL.revokeObjectURL(url);
                    previewCache.clear(); refView.imageId = "";
                    previewUrl = null; $("pixels").removeAttribute("href");
                    $("emptyText").textContent = L().loadingQuestionImage;
                    $("empty").hidden = false; $("retryImage").hidden = true;
                }
                state.token = token;
                state.browserUrl = data.params.structuredContent?.browser_url;
                updateHostActionButtons();
                return load().catch(error => { if (state.token === token) report(error); });
            }).catch(report);
        }
        const waiting = pending.get(data.id);
        if (!waiting) return;
        pending.delete(data.id); clearTimeout(waiting.timer);
        if (data.error) waiting.reject(new Error(data.error.message));
        else waiting.resolve(data.result);
    });
    hostReady = rpc("ui/initialize", { appInfo: { name: "HALCON input", version: document.documentElement.dataset.appVersion || "0.4.0" },
        appCapabilities: {}, protocolVersion: "2026-01-26" }).then(reply => {
        state.host = reply.hostCapabilities ?? {};
        state.hostInfo = reply.hostInfo ?? {};
        notify("ui/notifications/initialized");
        applyHostContext(reply.hostContext ?? {});
        let lastWidth = 0, lastHeight = 0;
        new ResizeObserver(() => {
            if (!document.documentElement.classList.contains("layout-inline")) return;
            const width = window.innerWidth;
            const height = Math.ceil(document.body.getBoundingClientRect().height);
            if (width === lastWidth && height === lastHeight) return;
            lastWidth = width; lastHeight = height;
            notify("ui/notifications/size-changed", { width, height });
        }).observe(document.body);
    }).catch(report);
}
function formatServerError(code, fallback) {
    const localized = code && L().serverErrors?.[code];
    return localized || fallback || L().operationFailed;
}
async function tool(name, args, token = state.token) {
    const result = await rpc("tools/call", { name, arguments: { viewToken: token, ...args } });
    if (result.isError) {
        const sc = result.structuredContent;
        throw new Error(formatServerError(sc?.error, sc?.message ?? result.content?.[0]?.text));
    }
    return result;
}
async function action(name, payload = {}, token = state.token) {
    if (Array.isArray(payload)) payload = { items: payload };
    if (embedded) return (await tool("halcon_ui_action", { action: name, payload }, token)).structuredContent;
    const response = await fetch("/api/action/" + name, { method: "POST",
        headers: { "Content-Type": "application/json", "X-Halcon-View": token }, body: JSON.stringify(payload) });
    const result = await response.json();
    if (!response.ok) throw new Error(formatServerError(result.error, result.message));
    return result;
}
async function load() {
    if (!state.token) { statusKey("useChatLink", true); return; }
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
    if (first) {
        refView.imageId = ""; modeCtx.splitState = null; modeCtx.pairIds = null;
        modeController().onActivate?.(modeCtx);
    }
    applyLanguage(detectLanguage());
    $("question").textContent = state.interaction?.question ?? L().defaultQuestion;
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
    const operations = state.interaction?.operations ?? Object.keys(shapeNames()).concat(["image", "answer"]);
    document.querySelectorAll("button[data-mode]").forEach(button => {
        button.hidden = button.dataset.mode !== "pan" && !operations.includes(button.dataset.mode);
    });
    $("imageChoice").hidden = !operations.includes("image");
    $("uploadLabel").hidden = guided() && !operations.includes("image");
    $("answerLabel").hidden = !operations.includes("answer");
    const canDraw = Object.keys(shapeNames()).some(shape => operations.includes(shape));
    $("roiForm").hidden = !canDraw;
    $("clear").hidden = !canDraw;
    render();
    if (first || oldId !== state.imageId || !previewUrl) await showImage();
    if (version !== contextVersion) return;
    if (first && (state.imageReady || !state.task.images.length)) statusKey("readyPrompt");
}
async function loadImageUrl(imageId, token = state.token) {
    const key = token + ":" + imageId;
    if (previewCache.has(key)) return previewCache.get(key);
    let url;
    if (embedded) {
        if (state.task?.session?.preview_policy === "local_only") return null;
        const data = (await tool("halcon_ui_preview", { imageId }, token))._meta;
        if (!data?.image || !data.mime_type) throw new Error(L().noPreviewData);
        url = "data:" + data.mime_type + ";base64," + data.image;
    } else {
        const response = await fetch("/api/preview/" + imageId, { headers: { "X-Halcon-View": token } });
        if (!response.ok) throw new Error(L().cannotReadPreview);
        url = URL.createObjectURL(await response.blob());
    }
    const decoded = new Image(); decoded.src = url; await decoded.decode();
    previewCache.set(key, url);
    return url;
}
async function switchImage(imageId) {
    if (!imageId || state.imageId === imageId || state.busy || state.editing) return;
    await saveCurrent(); reset(); setMode("pan");
    state.imageId = imageId; $("imageList").value = imageId;
    await showImage();
    render();
}
async function showImage() {
    const image = currentImage(), version = ++imageVersion, token = state.token;
    clearHdTile();
    clearPixelData();
    state.imageReady = false;
    scene.setAttribute("aria-busy", "true");
    // Block coordinate edits until the preview and its image geometry are ready.
    document.querySelectorAll("#roiForm input").forEach(input => input.disabled = true);
    document.querySelectorAll("button[data-mode]").forEach(b => b.disabled = b.dataset.mode !== "pan");
    $("pixels").removeAttribute("href");
    $("emptyText").textContent = image ? L().loadingImageNamed(image.name) : L().noImagePrompt;
    $("retryImage").hidden = true;
    $("empty").hidden = false;
    previewUrl = null;
    if (!image) { $("imageMeta").textContent = ""; scene.setAttribute("aria-busy", "false"); return; }
    $("imageMeta").textContent = image.name + " · " + image.width + " × " + image.height + " · " + image.pixel_type;
    statusKey("loadingImage");
    try {
        if (embedded && state.task.session.preview_policy === "local_only") {
            $("emptyText").textContent = L().localOnlyEmpty;
            scene.setAttribute("aria-busy", "false"); statusKey("localOnlyStatus", true);
            return;
        }
        const url = await loadImageUrl(image.id, token);
        if (version !== imageVersion || token !== state.token || image.id !== state.imageId) return;
        previewUrl = url;
        $("pixels").setAttribute("href", previewUrl);
        $("pixels").setAttribute("width", image.width);
        $("pixels").setAttribute("height", image.height);
        $("pixels").setAttribute("preserveAspectRatio", "none");
        if (image.pixel_type === "byte" && image.channels <= 3 &&
            image.width === (image.preview_width || image.width) && image.height === (image.preview_height || image.height)) {
            captureCanvasBuffer(previewUrl, 0, 0, image.width, image.height, image.id, version);
        }
        const isHeightMap = ["uint2", "int2", "int4", "real"].includes(image.pixel_type);
        if ($("colormapBar")) $("colormapBar").hidden = !isHeightMap;
        $("empty").hidden = true;
        state.imageReady = true;
        document.querySelectorAll("#roiForm input").forEach(input => input.disabled = false);
        $("useImage").checked = state.chosenImages.has(state.imageId);
        fit();
        render();
        modeController().onImageLoaded?.(modeCtx);
        statusKey("imageLoaded");
    } catch (error) {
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
        throw new Error(L().nameExtraRequired);
    const img = currentImage();
    const cleanGeometry = img ? geo.clampToImage(state.geometry, img.width, img.height) : state.geometry;
    const roi = await action("save_roi", { id: current?.id, revision: current?.revision, image_id: state.imageId,
        name: guided() ? activeRoiName() : ($("roiName").value || null), role: null, geometry: cleanGeometry });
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
    const img = currentImage();
    const bounded = img ? geo.clampToImage(g, img.width, img.height) : g;
    if (!state.geometry && !state.roiId) state.draftPurpose = guided() ? state.activeSlot : nextPurpose();
    state.geometry = bounded; state.dirty = true;
    if (!guided()) $("roiActions").hidden = false;
    form(bounded); draw();
}
let hdTileTimer = null, hdTileSeq = 0, hdTileUrl = null;
let pixelBuffer = null, nativePatch = null, pixelPatchTimer = null, pixelPatchSeq = 0;
let lastPointerPoint = null;
function clearPixelData() {
    if (pixelPatchTimer) { clearTimeout(pixelPatchTimer); pixelPatchTimer = null; }
    ++pixelPatchSeq;
    pixelBuffer = null;
    nativePatch = null;
    lastPointerPoint = null;
}
function captureCanvasBuffer(url, x, y, expectedW, expectedH, imageId, version) {
    if (!url || expectedW <= 0 || expectedH <= 0 || expectedW * expectedH > 16_000_000) return;
    const loader = new Image();
    loader.onload = () => {
        if (version !== imageVersion || imageId !== state.imageId) return;
        const w = loader.naturalWidth, h = loader.naturalHeight;
        if (w !== expectedW || h !== expectedH) return;
        const canvas = document.createElement("canvas");
        canvas.width = w; canvas.height = h;
        const ctx = canvas.getContext("2d", { willReadFrequently: true });
        if (!ctx) return;
        ctx.drawImage(loader, 0, 0);
        pixelBuffer = { imageId, x, y, width: w, height: h, data: ctx.getImageData(0, 0, w, h).data };
        if (lastPointerPoint) updatePointerReadout(lastPointerPoint);
    };
    loader.src = url;
}
function clearHdTile() {
    if (hdTileTimer) { clearTimeout(hdTileTimer); hdTileTimer = null; }
    ++hdTileSeq;
    const tile = $("hdTile"), badge = $("hdBadge");
    if (tile) { tile.removeAttribute("href"); tile.style.display = "none"; }
    if (badge) { badge.hidden = true; badge.dataset.loading = "false"; }
    if (hdTileUrl?.startsWith("blob:")) { URL.revokeObjectURL(hdTileUrl); hdTileUrl = null; }
}
function scheduleHdTile() {
    const image = currentImage();
    const tile = $("hdTile"), badge = $("hdBadge");
    if (!image || !tile || !state.imageReady || !state.token) { clearHdTile(); return; }
    const pw = image.preview_width || image.width, ph = image.preview_height || image.height;
    const isDownscaled = image.width > pw + 1 || image.height > ph + 1;
    const previewRatio = Math.min(pw / image.width, ph / image.height);
    if (!isDownscaled || state.scale <= previewRatio * 1.15) { clearHdTile(); return; }
    if (embedded && state.task?.session?.preview_policy === "local_only") { clearHdTile(); return; }
    if (hdTileTimer) clearTimeout(hdTileTimer);
    const vw = scene.clientWidth, vh = scene.clientHeight;
    if (vw <= 0 || vh <= 0) return;
    if (badge) { badge.hidden = false; badge.dataset.loading = "true"; badge.textContent = "HD…"; }
    const capturedVersion = imageVersion, capturedImageId = image.id, capturedToken = state.token;
    hdTileTimer = setTimeout(async () => {
        const seq = ++hdTileSeq;
        const margin = 0.08;
        const c1 = Math.max(0, Math.floor((0 - state.offset.x) / state.scale - (vw / state.scale) * margin));
        const r1 = Math.max(0, Math.floor((0 - state.offset.y) / state.scale - (vh / state.scale) * margin));
        const c2 = Math.min(image.width - 1, Math.ceil((vw - state.offset.x) / state.scale + (vw / state.scale) * margin));
        const r2 = Math.min(image.height - 1, Math.ceil((vh - state.offset.y) / state.scale + (vh / state.scale) * margin));
        if (c2 <= c1 || r2 <= r1) return;
        const cropW = c2 - c1 + 1, cropH = r2 - r1 + 1;
        const dprMax = Math.ceil(Math.max(vw, vh) * (window.devicePixelRatio || 1));
        const maxSide = Math.max(cropW, cropH) <= 2048
            ? Math.max(2048, Math.min(4096, dprMax))
            : Math.min(2048, Math.max(800, dprMax));
        try {
            let nextUrl = null, tr1 = r1, tc1 = c1, tr2 = r2, tc2 = c2, scaleInfo = 1;
            if (embedded) {
                const res = await tool("halcon_ui_crop", { imageId: capturedImageId, row1: r1, column1: c1, row2: r2, column2: c2, maxSide }, capturedToken);
                const meta = res._meta;
                if (!meta?.image) return;
                nextUrl = `data:${meta.mime_type || "image/png"};base64,${meta.image}`;
                if (meta.info) { tr1 = meta.info.row1; tc1 = meta.info.column1; tr2 = meta.info.row2; tc2 = meta.info.column2; scaleInfo = meta.info.scale ?? 1; }
            } else {
                const resp = await fetch(`/api/crop/${encodeURIComponent(capturedImageId)}?row1=${r1}&col1=${c1}&row2=${r2}&col2=${c2}&maxSide=${maxSide}`,
                    { headers: { "X-Halcon-View": capturedToken } });
                if (!resp.ok) return;
                const rect = (resp.headers.get("X-Halcon-Crop-Rect") || "").split(",").map(Number);
                if (rect.length === 4 && rect.every(Number.isFinite)) [tr1, tc1, tr2, tc2] = rect;
                nextUrl = URL.createObjectURL(await resp.blob());
            }
            if (seq !== hdTileSeq || capturedVersion !== imageVersion || capturedImageId !== state.imageId) {
                if (nextUrl?.startsWith("blob:")) URL.revokeObjectURL(nextUrl);
                return;
            }
            if (hdTileUrl?.startsWith("blob:")) URL.revokeObjectURL(hdTileUrl);
            hdTileUrl = nextUrl;
            const tileW = Math.max(1, tc2 - tc1 + 1), tileH = Math.max(1, tr2 - tr1 + 1);
            if (!embedded) scaleInfo = Math.min(1, maxSide / Math.max(tileW, tileH));
            else scaleInfo = Math.max(cropW, cropH) <= maxSide ? 1 : scaleInfo;
            tile.setAttribute("href", nextUrl);
            tile.setAttribute("x", tc1);
            tile.setAttribute("y", tr1);
            tile.setAttribute("width", tileW);
            tile.setAttribute("height", tileH);
            tile.setAttribute("preserveAspectRatio", "none");
            tile.style.display = "";
            if (scaleInfo >= 0.999 && image.pixel_type === "byte" && image.channels <= 3) {
                captureCanvasBuffer(nextUrl, tc1, tr1, tileW, tileH, capturedImageId, capturedVersion);
            }
            if (badge) { badge.hidden = false; badge.dataset.loading = "false"; badge.textContent = scaleInfo >= 0.999 ? "HD 1:1" : "HD"; }
        } catch {
            if (seq === hdTileSeq && badge) { badge.hidden = true; badge.dataset.loading = "false"; }
        }
    }, 120);
}
function drawPixelGrid() {
    const grid = $("pixelGrid");
    if (!grid) return;
    const image = currentImage();
    if (!image || !state.imageReady || state.scale < 8 || !scene.clientWidth || !scene.clientHeight) {
        if (grid.childNodes.length) grid.replaceChildren();
        return;
    }
    const xStart = Math.max(0, Math.floor((0 - state.offset.x) / state.scale));
    const xEnd = Math.min(image.width, Math.ceil((scene.clientWidth - state.offset.x) / state.scale));
    const yStart = Math.max(0, Math.floor((0 - state.offset.y) / state.scale));
    const yEnd = Math.min(image.height, Math.ceil((scene.clientHeight - state.offset.y) / state.scale));
    if ((xEnd - xStart) > 300 || (yEnd - yStart) > 300) {
        if (grid.childNodes.length) grid.replaceChildren();
        return;
    }
    const frag = document.createDocumentFragment();
    for (let x = xStart; x <= xEnd; x++)
        frag.append(create("line", { x1: x, y1: yStart, x2: x, y2: yEnd }));
    for (let y = yStart; y <= yEnd; y++)
        frag.append(create("line", { x1: xStart, y1: y, x2: xEnd, y2: y }));
    grid.replaceChildren(frag);
}
function formatPixelReadout(row, col, image, chVals) {
    if (!chVals || !chVals.length) return `row ${row} · col ${col}`;
    if (image.channels === 1 && image.pixel_type === "byte") return `row ${row} · col ${col} · G ${chVals[0]}`;
    if (image.channels === 1) return `row ${row} · col ${col} · ch1 ${chVals[0]}`;
    if (image.channels === 3 && image.pixel_type === "byte" && chVals.length >= 3)
        return `row ${row} · col ${col} · R ${chVals[0]} G ${chVals[1]} B ${chVals[2]}`;
    return `row ${row} · col ${col} · ` + chVals.map((v, i) => `ch${i + 1} ${v}`).join(" ");
}
function scheduleNativePixelPatch(image, r, c) {
    if (pixelPatchTimer) clearTimeout(pixelPatchTimer);
    if (embedded && state.task?.session?.preview_policy === "local_only") return;
    const capturedVersion = imageVersion, capturedImageId = image.id, capturedToken = state.token;
    pixelPatchTimer = setTimeout(async () => {
        const seq = ++pixelPatchSeq;
        try {
            let patch;
            if (embedded) {
                patch = (await tool("halcon_ui_pixel", { imageId: capturedImageId, row: r, column: c, radius: 16 }, capturedToken)).structuredContent;
            } else {
                const resp = await fetch(`/api/pixel/${encodeURIComponent(capturedImageId)}?row=${r}&col=${c}&radius=16`,
                    { headers: { "X-Halcon-View": capturedToken } });
                if (!resp.ok) return;
                patch = await resp.json();
            }
            if (seq !== pixelPatchSeq || capturedVersion !== imageVersion || capturedImageId !== state.imageId) return;
            nativePatch = { imageId: capturedImageId, ...patch };
            if (lastPointerPoint) updatePointerReadout(lastPointerPoint, true);
        } catch { }
    }, 90);
}
function updatePointerReadout(point, fromPatchCallback = false) {
    const image = currentImage();
    if (!image || !state.imageReady) {
        $("pointer").textContent = "row " + point.row.toFixed(1) + " · col " + point.column.toFixed(1);
        return;
    }
    const r = Math.floor(point.row), c = Math.floor(point.column);
    if (r < 0 || r >= image.height || c < 0 || c >= image.width) {
        $("pointer").textContent = "row " + point.row.toFixed(1) + " · col " + point.column.toFixed(1);
        return;
    }
    if (pixelBuffer && pixelBuffer.imageId === image.id &&
        c >= pixelBuffer.x && c < pixelBuffer.x + pixelBuffer.width &&
        r >= pixelBuffer.y && r < pixelBuffer.y + pixelBuffer.height) {
        const idx = ((r - pixelBuffer.y) * pixelBuffer.width + (c - pixelBuffer.x)) * 4;
        const d = pixelBuffer.data;
        const vals = image.channels === 1 ? [d[idx]] : [d[idx], d[idx + 1], d[idx + 2]];
        $("pointer").textContent = formatPixelReadout(r, c, image, vals);
        return;
    }
    if (nativePatch && nativePatch.imageId === image.id &&
        r >= nativePatch.row1 && r <= nativePatch.row2 &&
        c >= nativePatch.col1 && c <= nativePatch.col2) {
        const offset = (r - nativePatch.row1) * nativePatch.width + (c - nativePatch.col1);
        const vals = (nativePatch.values ?? []).map(arr => arr[offset]);
        $("pointer").textContent = formatPixelReadout(r, c, image, vals);
        return;
    }
    $("pointer").textContent = `row ${r} · col ${c}`;
    if (!fromPatchCallback) scheduleNativePixelPatch(image, r, c);
}
function transform() {
    $("world").setAttribute("transform", "translate(" + state.offset.x + " " + state.offset.y + ") scale(" + state.scale + ")");
    draw();
    drawPixelGrid();
    modeController().onTransform?.(modeCtx);
    scheduleHdTile();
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
function focusBox(box) {
    const image = currentImage();
    if (!image || !scene.clientWidth || !scene.clientHeight) return;
    const bw = Math.max(16, box.right - box.left);
    const bh = Math.max(16, box.bottom - box.top);
    const pad = 4;
    const targetScale = Math.min(scene.clientWidth / (bw * pad), scene.clientHeight / (bh * pad), 4);
    const fitScale = Math.min((scene.clientWidth - 24) / image.width, (scene.clientHeight - 24) / image.height, 1);
    const nextScale = Math.max(fitScale, targetScale);
    const cx = (box.left + box.right) / 2;
    const cy = (box.top + box.bottom) / 2;
    state.scale = nextScale;
    state.offset = { x: scene.clientWidth / 2 - cx * nextScale, y: scene.clientHeight / 2 - cy * nextScale };
    syncZoom(); transform();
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
function shapeElement(g, selected, label, customScale = state.scale) {
    const group = create("g");
    const style = { class: "selection-shape", stroke: selected ? "#ffbf59" : "#39c9ba", fill: selected ? "#ffbf59" : "#39c9ba" };
    let shape;
    if (g.shape === "point") shape = create("circle", { ...style, cx: g.column, cy: g.row, r: 5 / customScale });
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
        const text = create("text", { x: p.column, y: p.row - 9 / customScale, class: "selection-label",
            "font-size": 12 / customScale, "stroke-width": 3 / customScale });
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
    if (modeController().onDrawPrimary?.(modeCtx)) return;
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
        const g = shapeElement(state.geometry, true, purposes()[purpose] ?? ($("roiName").value || L().newSelection));
        g.onpointerdown = event => { if (state.mode === "pan" && !spaceDown) beginEdit(event, "move"); };
        $("draft").append(g); drawHandles(state.geometry);
    }
    if (polygon.length) $("draft").append(shapeElement({ shape: "polygon", points: polygon }, true, ""));
    $("finishPolygon").hidden = state.mode !== "polygon";
    $("finishPolygon").disabled = polygon.length < 3;
}
function render() {
    const t = L();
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
    $("roiNameCaption").textContent = guided() ? t.extraRoiName : t.nameOptional;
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
    $("complete").textContent = guided() ? t.confirmSubmit : t.submitContinue;
    if (completed) {
        const cancelled = state.interaction.state === "cancelled";
        $("completedIcon").textContent = cancelled ? "—" : "✓";
        $("completedTitle").textContent = state.sent ? (cancelled ? t.completedSentCancelled : t.completedSent)
            : (cancelled ? t.completedCancelled : t.completedInfoSaved);
        const names = selectionNames();
        $("completedSummary").textContent = names.join(t.listSep) +
            (state.interaction.answer ? "\n" + state.interaction.answer : "") +
            (cancelled ? t.cancelledSummary : t.submittedSummary);
    }
    if (guided()) { renderGuided(filled); modeController().onRender?.(modeCtx); draw(); return; }
    $("roiList").replaceChildren();
    const rows = [...selections()];
    if (hasDraft) rows.push({ id: "", name: $("roiName").value || t.newRegion, geometry: state.geometry });
    for (const roi of rows) {
        const li = document.createElement("li"), choose = document.createElement("button"), remove = document.createElement("button");
        li.dataset.current = String(roi.id === state.roiId);
        if (roi.id) {
            const check = document.createElement("input");
            check.type = "checkbox"; check.checked = state.chosen.has(roi.id);
            check.setAttribute("aria-label", t.includeAria(roi.name));
            check.onchange = () => check.checked ? state.chosen.add(roi.id) : state.chosen.delete(roi.id);
            li.append(check);
        }
        choose.type = "button"; choose.textContent = roi.name + " · " + shapeNames()[roi.geometry.shape];
        choose.onclick = edit(() => roi.id ? select(roi) : setMode("pan"));
        remove.type = "button"; remove.textContent = t.deleteLabel; remove.className = "remove-roi";
        remove.setAttribute("aria-label", t.deleteAria(roi.name));
        remove.onclick = edit(() => deleteRoi(roi));
        li.append(choose, remove);
        $("roiList").append(li);
    }
    modeController().onRender?.(modeCtx);
    draw();
}
function renderGuided(filled) {
    const t = L();
    const active = state.activeSlot !== null, locked = active || state.editing || state.busy;
    $("guidedProgress").textContent = t.progress(filled, purposes().length);
    $("activeRoi").textContent = active ? (state.geometry ? t.editingPrefix : t.addingPrefix) + activeRoiName() : t.setRois;
    $("activeRoiHint").textContent = active
        ? (state.geometry ? t.hintAdjust : t.hintDraw)
        : (filled === purposes().length ? t.hintAllDone : t.hintNext);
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
            note.textContent = state.geometry ? t.statusEditing : t.statusAdding;
            li.append(note);
        } else {
            const button = document.createElement("button");
            button.textContent = proposed ? t.confirmRoi : roi ? t.editRoi : t.addRoi;
            button.setAttribute("aria-label", button.textContent + " " + name);
            button.disabled = locked || !state.imageReady || ((!roi || proposed) && slot !== nextPurpose());
            button.onclick = edit(() => openSlot(slot, roi));
            li.append(button);
            if (roi) {
                const remove = document.createElement("button");
                remove.textContent = t.deleteLabel; remove.className = "remove-roi";
                remove.setAttribute("aria-label", t.deleteAria(name));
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
    const targetImg = roi?.image_id ?? (slot >= 0 ? state.interaction?.ui_options?.roi_purpose_image_ids?.[slot] : null);
    if (targetImg && targetImg !== state.imageId) {
        state.imageId = targetImg; $("imageList").value = state.imageId;
        if (modeCtx.splitState) {
            modeCtx.splitState.editingRef = (targetImg === modeCtx.splitState.refId);
            if (!modeCtx.splitState.editingRef) modeCtx.splitState.targetId = targetImg;
        }
        await showImage();
    }
    if (roi) {
        await select(roi);
    } else {
        setMode(lastShape || allowedShapes().find(shape => shape.includes("rectangle")) || allowedShapes()[0]);
        if (slot === -1) { render(); $("roiName").focus(); }
        else { render(); scene.focus({ preventScroll: true }); }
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
    statusKey(nextPurpose() >= 0 ? "roiSavedNext" : "roiAllReady");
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
    $("gestureHint").textContent = L().hints[mode];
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
document.querySelectorAll(".lang-switch button[data-lang]").forEach(button => {
    button.onclick = () => {
        state.manualLang = button.dataset.lang;
        applyLanguage(state.manualLang);
    };
});
$("fit").onclick = fit;
$("zoomOut").onclick = () => { if (state.imageReady) zoom(Math.max(.05, state.scale / 1.2)); };
$("zoomIn").onclick = () => { if (state.imageReady) zoom(Math.min(64, state.scale * 1.2)); };
$("zoom").onchange = () => zoom(Number($("zoom").value));
$("imageList").onchange = edit(async () => { await saveCurrent(); reset(); setMode("pan"); state.imageId = $("imageList").value; await showImage(); });
$("useImage").onchange = () => $("useImage").checked ? state.chosenImages.add(state.imageId) : state.chosenImages.delete(state.imageId);
$("roiName").oninput = () => {
    if (state.geometry) state.dirty = true;
    if (guided() && state.activeSlot === -1)
        $("activeRoi").textContent = (state.geometry ? L().editingPrefix : L().addingPrefix) + activeRoiName();
};
$("clear").onclick = edit(() => arm(lastShape || allowedShapes().find(shape => shape.includes("rectangle")) || allowedShapes()[0]));
$("saveRoi").onclick = edit(async () => { await saveCurrent(); statusKey("selectionSaved"); });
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
    statusKey("deletedNamed", false, roi.name);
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
    zoom(Math.max(.05, Math.min(64, state.scale * (event.deltaY < 0 ? 1.15 : 1 / 1.15))), p.x, p.y);
};
scene.onpointerdown = event => {
    if (!currentImage() || !state.imageReady || event.button !== 0 || state.busy || state.editing) return;
    const point = project(event);
    const bounded = clamp(point);
    if (point.row === bounded.row && point.column === bounded.column && modeController().onPrimaryClick?.(modeCtx, point)) return;
    if (state.mode === "pan" || spaceDown) {
        gesture = { kind: "pan", startScreen: screenPoint(event), offset: structuredClone(state.offset) };
        scene.setPointerCapture(event.pointerId); return;
    }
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
    lastPointerPoint = point;
    updatePointerReadout(point);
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
    } else if (event.key === "+" || event.key === "=") { event.preventDefault(); zoom(Math.min(64, state.scale * 1.2)); }
    else if (event.key === "-") { event.preventDefault(); zoom(Math.max(.05, state.scale / 1.2)); }
});
addEventListener("keyup", event => { if (event.code === "Space") spaceDown = false; });
function selectionNames() {
    const t = L();
    if (state.interaction.review_feedback) {
        const fb = state.interaction.review_feedback;
        const confirmed = fb.confirmed?.length ?? 0;
        const fps = fb.false_positives?.length ?? 0;
        const missed = fb.missed?.length ?? 0;
        return state.lang === "zh-Hant"
            ? [`確認瑕疵 ${confirmed} 處`, `誤判 ${fps} 處`, `補框漏抓 ${missed} 處`]
            : [`Confirmed: ${confirmed}`, `False positives: ${fps}`, `Missed: ${missed}`];
    }
    if (state.interaction.pairs?.length) return state.interaction.pairs.map(p => p.name);
    const names = (state.interaction.selections ?? []).map((ref, index) => {
        const name = state.task.rois.find(roi => roi.id === ref.id)?.name ?? ref.id;
        const purpose = purposes()[index];
        return purpose ? purpose + t.purposeSep + name : name;
    });
    for (const ref of state.interaction.supplemental_selections ?? [])
        names.push(t.extraPrefix + (state.task.rois.find(roi => roi.id === ref.id)?.name ?? ref.id));
    return names;
}
function continuation() {
    const r = state.interaction, names = selectionNames();
    return L().continuation(r.state === "cancelled", r.question, names);
}
async function resume() {
    if (!state.interaction || state.sending || state.sent) return;
    const text = continuation();
    if (embedded && state.host.message) {
        state.sending = true;
        $("resume").disabled = true;
        $("reopen").disabled = true;
        statusKey("sendingBack");
        try {
            const context = { session_id: state.interaction.session_id, interaction_id: state.interaction.id,
                revision: state.interaction.revision, submission_id: state.interaction.submission_id,
                state: state.interaction.state, selections: state.interaction.selections,
                roi_assignments: state.interaction.roi_assignments,
                pairs: state.interaction.pairs,
                review_feedback: state.interaction.review_feedback,
                supplemental_selections: state.interaction.supplemental_selections, answer: state.interaction.answer };
            if (state.host.updateModelContext)
                await rpc("ui/update-model-context", { content: [{ type: "text", text: JSON.stringify(context) }] });
            const params = { role: "user", content: [{ type: "text", text }] };
            if (state.host.experimental?.["openai/message"]) params._meta = { "openai/message": { target: "active", send: true } };
            await rpc("ui/message", params);
            state.sent = true; $("resume").hidden = true;
            $("completedTitle").textContent = state.interaction.state === "cancelled" ? L().completedSentCancelled : L().completedSent;
            await action("host_status", { host_info: state.hostInfo, embedded: true, can_message: true,
                can_update_context: !!state.host.updateModelContext, continuation: "message_acknowledged",
                interaction_id: state.interaction.id, revision: state.interaction.revision });
        } catch (error) {
            if (!state.sent) status(L().sendFailedPrefix + (error.message || error), true);
        } finally {
            if (state.sent) statusKey("sentAutoContinue");
            state.sending = false;
            $("resume").disabled = false;
            $("reopen").disabled = false;
        }
        return;
    }
    if (embedded) {
        statusKey("noHostMessage", true);
        return;
    }
    statusKey("devPreviewSaved");
}
async function submit(cancelled) {
    if (state.busy || state.editing || !state.task || (!cancelled && guided() && state.activeSlot !== null)) return;
    state.busy = true; $("complete").disabled = true; $("cancel").disabled = true;
    try {
        if (!cancelled) await saveCurrent();
        if (!state.interaction) {
            const refs = [...state.chosen].map(id => state.task.rois.find(r => r.id === id)).filter(Boolean);
            await action("confirm", refs.map(r => ({ id: r.id, revision: r.revision })));
            statusKey("confirmStandalone"); return;
        }
        state.submissionId ??= Array.from(crypto.getRandomValues(new Uint8Array(16)),
            byte => byte.toString(16).padStart(2, "0")).join("");
        const modeSubmit = (!cancelled && modeController().buildSubmit?.(modeCtx)) || {};
        const ids = purposes().length ? state.assigned : [...state.chosen];
        const refs = modeSubmit.selections ?? ids.map(id => state.task.rois.find(r => r.id === id)).filter(Boolean)
            .map(r => ({ id: r.id, revision: r.revision }));
        const supplemental = state.extras.map(id => state.task.rois.find(r => r.id === id)).filter(Boolean)
            .map(r => ({ id: r.id, revision: r.revision }));
        const finalImageIds = modeSubmit.imageIds ?? [...state.chosenImages];
        state.interaction = await action("complete", { id: state.interaction.id, revision: state.interaction.revision,
            submission_id: state.submissionId, state: cancelled ? "cancelled" : "completed",
            selections: refs, supplemental_selections: supplemental, pairs: modeSubmit.pairs ?? null,
            review_decisions: modeSubmit.reviewDecisions ?? null,
            image_ids: finalImageIds, answer: $("answer").value || null });
        render(); await resume();
    } finally { state.busy = false; $("cancel").disabled = false; render(); }
}
$("complete").onclick = guard(() => submit(false));
$("cancel").onclick = guard(() => submit(true));
$("resume").onclick = guard(resume);
$("reopen").onclick = guard(async () => {
    state.interaction = await action("reopen"); state.sent = false; state.submissionId = null;
    $("resume").hidden = false; $("returnText").hidden = true; render();
    statusKey("reopenedStatus");
});
$("file").onchange = edit(async () => {
    const file = $("file").files[0];
    if (!file) return;
    await saveCurrent(); statusKey("importingImage");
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
        if (!response.ok) { const err = await response.json(); throw new Error(formatServerError(err.error, err.message)); }
    }
    reset(); state.imageId = ""; $("file").value = ""; await load();
    state.imageId = state.task.images.at(-1).id; $("imageList").value = state.imageId; await showImage(); render();
});
$("attachment").onclick = edit(async () => {
    await tool("halcon_ui_import_attachment", {}); $("attachment").hidden = true; await load();
});
let lastProfileKey = "";
async function loadLineProfile(a, b) {
    const img = currentImage();
    if (!img || !state.token) return;
    const key = `${img.id}:${a.row.toFixed(1)},${a.column.toFixed(1)}-${b.row.toFixed(1)},${b.column.toFixed(1)}`;
    if (key === lastProfileKey) return;
    lastProfileKey = key;
    try {
        let data;
        if (embedded) {
            data = (await tool("halcon_ui_line_profile", { imageId: img.id, row1: a.row, column1: a.column, row2: b.row, column2: b.column })).structuredContent;
        } else {
            const resp = await fetch(`/api/line-profile/${encodeURIComponent(img.id)}?row1=${a.row}&col1=${a.column}&row2=${b.row}&col2=${b.column}`,
                { headers: { "X-Halcon-View": state.token } });
            if (!resp.ok) return;
            data = await resp.json();
        }
        const stats = $("profileStats"), chart = $("profileChart");
        if (!data?.samples?.length || !stats || !chart) return;
        stats.textContent = `Len ${data.length_px}px · Min ${data.min} · Max ${data.max} · Mean ${data.mean} · Std ${data.std} · SNR ${data.snr}`;
        chart.replaceChildren();
        const vals = data.samples.map(s => s.gray);
        const lo = Math.min(...vals), hi = Math.max(...vals), span = Math.max(1e-6, hi - lo);
        const pts = vals.map((v, i) => `${(i / Math.max(1, vals.length - 1)) * 300},${112 - ((v - lo) / span) * 104}`).join(" ");
        chart.append(create("polyline", { points: pts, fill: "none", stroke: "#38bdf8", "stroke-width": 1.8 }));
    } catch { }
}
$("cmapApply")?.addEventListener("click", guard(async () => {
    const img = currentImage();
    if (!img || !state.token) return;
    const map = $("colormapSelect").value || "turbo";
    const zMinRaw = $("cmapZMin").value.trim(), zMaxRaw = $("cmapZMax").value.trim();
    const zMin = zMinRaw === "" ? null : Number(zMinRaw);
    const zMax = zMaxRaw === "" ? null : Number(zMaxRaw);
    let url;
    if (embedded) {
        const res = await tool("halcon_ui_colormap", { imageId: img.id, map, zMin, zMax });
        url = `data:${res._meta?.mime_type || "image/png"};base64,${res._meta?.image}`;
    } else {
        const qs = new URLSearchParams({ map });
        if (zMin != null && Number.isFinite(zMin)) qs.set("zmin", String(zMin));
        if (zMax != null && Number.isFinite(zMax)) qs.set("zmax", String(zMax));
        const resp = await fetch(`/api/colormap/${encodeURIComponent(img.id)}?${qs}`, { headers: { "X-Halcon-View": state.token } });
        if (!resp.ok) throw new Error(L().operationFailed);
        url = URL.createObjectURL(await resp.blob());
    }
    $("pixels").setAttribute("href", url);
}));
const toolPaths = { pan:"M8 4v16M4 8h16M5 5l3-3 3 3M5 19l3 3 3-3M3 5l-3 3 3 3M19 5l3 3-3 3",
    rectangle:"M4 5h16v14H4z", rotated_rectangle:"M12 2l10 10-10 10L2 12z",
    point:"M12 3v4m0 10v4M3 12h4m10 0h4M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0",
    line:"M5 19L19 5M3 17h4v4H3zM17 3h4v4h-4z", polygon:"M4 7l8-4 8 6-3 11-12-3z" };
for (const button of document.querySelectorAll("button[data-mode]")) {
    const svg = create("svg", {viewBox:"0 0 24 24", "aria-hidden":"true"});
    svg.append(create("path", {d:toolPaths[button.dataset.mode]})); button.prepend(svg);
}
applyLanguage("en");
if (!embedded) load().catch(report);

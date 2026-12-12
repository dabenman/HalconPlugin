# HALCON Plugin v0.1.0 驗收紀錄

驗收環境為 Windows x64、Codex 0.170.0、.NET 10 與 HALCON Standard 26.11.1。原生引擎取自本機 HALCON 安裝和授權。發行包包含 Skill、C# MCP Server、MCP App 工作台、獨立 worker、版本清單與資料契約。

## 指定影像

使用 MVTec 26.11 的 `clip.png`（830 × 822、byte 灰階）。使用者確認全圖 13 個迴紋針及左上角 Golden。正式比對前，依原圖以獨立程式固定目標中心、Golden 幾何與 2 px 容差。標註方法及預期座標在 [clip-acceptance.json](../tests/fixtures/clip-acceptance.json)。

原始檔 SHA-256 為 `ee94e65c6e83163d79bbf3b4e8d32c11013e32674d4bf5874a7a13da024755a6`。Codex 聊天附件與本機路徑的 SHA-256 相同。驗收腳本先用 shape matching 找出位置、角度及輪廓，再以可選的暗部連通區質心量測位置。對四條流程分別執行一對一配對，並在 Codex 測試工作階段與 MCP Server 結束後重跑匯出工程。

| 原始來源 | 原生引擎 | 匹配 | 漏檢／誤檢／重複 | 獨立重跑 |
| --- | --- | ---: | --- | --- |
| 本機路徑 | HScript Engine .NET | 13 | 0／0／0 | 通過 |
| 本機路徑 | HDevEngine .NET | 13 | 0／0／0 | 通過 |
| Codex 聊天附件 | HScript Engine .NET | 13 | 0／0／0 | 通過 |
| Codex 聊天附件 | HDevEngine .NET | 13 | 0／0／0 | 通過 |

最大位置誤差小於 0.01 px（浮點精度內），容差為 2 px。這組結果對應上面的指定原圖及質心定義。[獨立重跑資料](../TestResults/standalone-verification.json)

## 驗收項目

| ID | 結果與證據 |
| --- | --- |
| A01 | Codex 本機安裝成功。讀回 Skill、20 項工具與工作台資源。 |
| A02 | HScript 及 HDevelop 原生 smoke test 皆成功。能回報實際 DLL 版本與 XL native 存在狀態。 |
| A03 | 本機路徑匯入成功，保存原檔位元組及 SHA-256。 |
| A04 | Codex CLI 的實際聊天附件以 `source=attachment` 匯入，SHA-256 相同。桌面 GUI 的附件右鍵選單另有協定橋接測試。 |
| A05 | HALCON 成功載入非 PNG 的 5,001 × 16 TIFF。 |
| A06 | 16-bit 測試檔在匯入及 HScript 讀取階段均為 `uint2`，原檔 hash 保持一致。 |
| A07 | Edge 真實滑鼠在平移後，以 25%、100%、400% 畫出兩種矩形，量測往返誤差為 0 px。 |
| A08 | 多 ROI 可依用途命名、編輯及刪除。原有代號保留，刪除後新 ROI 由 `I1/R5` 繼續。 |
| A09 | 模糊引用、未確認 Golden 及跨 session 存取被拒絕。實測搜尋聯集、排除及空結果。 |
| A10 | 搜尋調整沿用原模型。Golden 修訂使既有模型標示 stale。既有 run 保留舊 revision。 |
| A11 | 固定查詢 20／20 在前五命中；讀回版本、hash、來源與內容。 |
| A12 | Codex 可透過 MCP 讀取安裝的 Skill 全文，也實測讀取原生文件、使用已確認 ROI、生成並執行兩種腳本。 |
| A13 | 使用指定原圖與 Golden，依固定標註通過四條流程。 |
| A14 | 工作台顯示輪廓、位置、角度與分數，可記錄誤檢及漏檢。Codex 讀取測試漏檢回饋並調整分數門檻，從 0 筆重跑到 13 筆，命中回饋位置。 |
| A15 | Codex 讀取 `find_shape_modell` 的原生診斷，修正一次成功，留下初次失敗及後續成功兩筆 run。 |
| A16 | 真實資料的 completed、no_match、failed、timed_out、cancelled 均通過 JSON Schema，並驗證數值與字串混合 tuple。 |
| A17 | 缺檔、腳本錯誤、取消及逾時後 MCP 仍可使用。逾時／取消會結束獨立 worker。 |
| A18 | 最小權限 iframe 測試 host 通過 MCP Apps 初始化、預覽、ROI 送出、確認及結果顯示。Edge 外部工作台亦通過全流程。 |
| A19 | 四份工程用各自的 runner 重跑，符合固定標註。 |
| A20 | 兩個原生引擎各完成 100 次固定測試，另驗證錯誤恢復、跨 session、跨來源及本機影像政策。 |

安裝與操作見 [README](../plugin/README.zh-TW.md)。桌面 GUI 的附件選單與實際內嵌呈現依該 host 暴露的功能而定。實際 Codex 附件採 CLI 驗證，內嵌 UI 採 MCP Apps 測試 host 驗證。


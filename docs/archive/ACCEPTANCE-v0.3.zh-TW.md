# HALCON Plugin 0.3.0 驗收紀錄

本版程式與套件屬候選交付。後端、原生引擎及協定測試，不代表已完成
目前 Codex 對話的原生 MCP／內嵌 App／同一 Chat 續答驗收。

## 已實作

- 正式 Server 修正 Codex 拒收的 `halcon_ui_action.payload` schema：SDK 的
  無約束布林 `true` 改為明確 object。參數 JSON 也使用明確型別。
- 新增 `halcon_get_connection` 記錄實際 MCP client、App host 握手與訊息 ACK；
  ACK 只證明 host 接收訊息，沒有把它當成 agent 已續答。
- 執行／準備請求可帶 `requestId`，重試回傳相同 run；改變參數時須使用新 ID。
  去重紀錄與 run 在同一交易中保存，再啟動 worker。使用者收到簡短摘要，
  session／interaction 識別放入模型上下文，不放在一般回覆文字。
- `halcon_save_script(sourceFormat=body)` 由 C# 序列化原生 HDevelop 檔案，保留註解。
- `halcon_prepare_script` 準備輸入、參數與 ROI，保持 `not_executed`。
- `halcon_evaluate_run` 提供數值及一對一位置驗證；報告、參考 hash 與狀態留在同一 run。
- 原圖串流複製；`preview=false` 延後預覽，必要時才產生最長邊 1600 的縮圖。
  同一次 run 的首張影像與具名輸入共用同一複本。HALCON 解碼仍受本機記憶體影響。
- XLD 以線條繪製，獨立 RGB 通道，座標隨預覽縮放；可用具名 tuple 加上物件編號，
  `_items` 保留結果身分。原生位置與後處理量測維持不同欄位。
- 交付包含原圖、相對輸入指標、ROI、參數、procedures、模型及結果。已知缺少的
  輸入及原生程式內的絕對路徑會被拒絕；輸出說明不覆蓋使用者同名依賴。
- Skill 正式使用路徑限定已註冊 MCP 工具與內嵌 MCP App；連線缺失須明示。
  一般任務不自建 Python／Node／HTTP client、繪圖或驗收程式。

## 測試與證據

- `TestResults/v0.3/final.trx`：26 項測試通過的中間整合版本。
- `TestResults/v0.3/installed-package.trx`：直接使用實際安裝快取的 Server／Worker，
  7 項工具格式、內嵌協定、重試去重、雙引擎 clip 及搬移交付測試全數通過。
  其 client 仍是測試框架，沒有列為目前 Chat 原生入口驗收。
- `TestResults/v0.3/release-validation.trx`：每引擎 100 次穩定性通過，同輪有一項
  瀏覽器相容回歸（先命名時欄位隱藏）。修復及增加執行重試檢查後，
  `final-validation.trx` 全部 27 項通過。
  `stability-hdev-100.json` 與 `stability-hscript-100.json` 保存各 100 次成功及錯誤恢復證據。
- `v3-tool-schemas.json`：正式工具列表，包含明確的 UI payload 型別。
- `v3-portable-hdev.json`、`v3-portable-hscript.json`：未執行來源準備、關閉 Server、
  解壓到新目錄後直接原生執行。沒有呼叫快照重建。
- `clip-v3-hdev.json`、`clip-v3-hscript.json`：正式工具的 clip 回歸、繪圖、驗證、
  交付及移動後原生重跑證據。測試沿用使用者先前確認的左上 Golden fixture。
  自動提交測試資料不算人類在 Codex 內嵌 UI 中確認。
- 兩個引擎皆找到 13 個。具名輸出的前景質心與預先保存參考資料一對一比對，
  無漏檢、誤檢或重複；這不代表原生 matching pose 有相同的質心定位誤差。
- `v3-input-375.png`、`v3-input-768.png`、`v3-input-1440.png`、`v3-input-dark.png`：
  不同寬度、深色與減少動態效果的實際 Edge 畫面。測試包括鍵盤平移／縮放。
- `v2-app-bridge.json`：隔離測試 host 的送出、取消、重試與重複提交；不是實際 Codex。
- `hdevelop-entry.json`：真正 HDevelop 應用程式的額外啟動測試。若 `passed=false`，
  代表未取得預期輸出，不能宣稱 HDevelop GUI 入口通過。沒有以引擎成功覆蓋此結果。

本版自動驗收使用專案既有的 C#／xUnit／Playwright 測試。測試 harness 不封裝進插件，
不充當目前 Chat 的連線，不以它的成功宣稱原生 host 驗收完成。
UI/UX Pro Max 的目錄查詢程式只在開發時查設計資料，沒有進入演算法使用流程。

候選包及狀態：`dist/halcon-plugin-0.3.0-win-x64.zip`、`dist/release-report-v0.3.json`。
可搬移的實際原生腳本及完整 ZIP：`dist/examples-v0.3/`。請保留相鄰依賴，
在該目錄作為工作目錄時執行；GUI 入口的未完成狀態仍如實保留。

## 待完成的實際入口

本回合安裝 0.3.0 並核對檔案後，使用者回覆已選取 HALCON Plugin；
目前模型可呼叫清單仍未提供 `halcon_*`。因此尚未在同一 Chat 實測
內嵌選取、送出、agent 續答、圖片及原生檔案交付。沒有另外建立 client 或
瀏覽器工作流程代替這項驗收。工具重新載入後應從此項接續，不必重做演算法。

使用者提供的 GPT-6 智慧介面文章描述 ChatGPT「對話」體驗，沒有宣告 Codex
提供相同元件 API。本插件實作 MCP Apps 互動介面及 host 能力協商。

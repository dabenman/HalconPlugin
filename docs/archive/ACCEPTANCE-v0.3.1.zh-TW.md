# HALCON Plugin 0.3.1 互動可靠性

本次修正針對跨 Chat 的作業路徑、ROI 載圖及結果顯示；保留 agent 依資料選擇演算法與提問的彈性。

## 重現與修復

- `interaction-reliability-red.trx`：修復前 3/3 失敗，分別為空影像清單、缺少影像仍開啟純繪圖、預覽失敗無重試入口。
- `image-resolution-red.trx`：修復前沒有正式的範例檔名解析工具。
- `attachment-preview-red.trx`：附件入口仍建立 `local_only`，違反新版任務預覽預設；修復後與一般新任務一致，另保留明確本機限定的隔離驗收。
- `interaction-reliability-green.trx`：上述 3 項及原有提交／同一 Chat 續答協定測試通過。
- `interaction-fixes.trx`：官方範例解析、來源 artifact 預覽、空清單、缺圖與重試通過。
- `interaction-ordering.trx`：暫時錯誤、無法解碼的圖片、提前送達的 tool-result，以及延遲舊 context 均通過。
- `final-validation.trx`：修復附件預設後全部 36 項通過（0 失敗、0 略過），含原有雙引擎 clip、幾何編輯、資料隔離、取消／逾時與可攜交付回歸。
- `installed-package.trx`：使用實際 0.3.1 安裝快取的 Server／Worker，13 項通過，包含本次可靠性案例、協定續答及雙引擎 clip 交付。

測試使用既有 C# MCP 整合框架和 Playwright，驅動正式 Server 與 App；不是使用者演算法流程中的替代 client。
畫面證據位於 `TestResults/interaction-preview-*.png`、`TestResults/interaction-current-context.png`。
沿用 `design-system/halcon-chat-input/MASTER.md`；採用 ui-ux-pro-max 的 Loading States、Loading Buttons 原則，未引入其他設計系統或外部資源。

## 入口狀態

0.3.0 已在目前實際 Codex Chat 完成 clip 的內嵌選取與續答，見 HP-002。
0.3.1 的回應順序與載圖重試測試不等同於新的實際 Chat 驗收；更新插件連線後仍須確認。
0.3.1 已由正式安裝腳本安裝，所有封裝檔案的 hash 相符。安裝停止舊 MCP Server 後，
目前 Chat 的原生工具回報 `Transport closed`，因此需重新載入插件連線才能做本次正式 host 驗收。
本次沒有把 HDevelop GUI 開檔視為已通過；HP-001 保留。

沒有必要輸入的自動檢測可以不開 ROI；明確要求畫／改 ROI 時應開啟正式 MCP App。
Skill 能指定工作規則，無法單靠文字保證所有模型在所有 Chat 使用完全相同的呼叫序列。

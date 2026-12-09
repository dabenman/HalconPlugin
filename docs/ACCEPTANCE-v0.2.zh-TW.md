# HALCON Plugin 0.2.0 驗收

驗收日期：2026-11-19。Windows x64、Codex Desktop 0.170.0、.NET 10、HALCON Standard 26.11.1。所有運算使用本機授權及原生雙引擎。

## 已驗證

| 範圍 | 實測結果 |
| --- | --- |
| 知識問答 | 真實 Codex 依本機 threshold / dyn_threshold 文件回答，未建立演算法工作區或執行腳本。 |
| 動態理解需求 | 真實 Codex 先匯入並檢視影像，詢問尺寸定義、允收條件與比例校正，再進入腳本開發。 |
| 原生選擇題 | 真實 Codex app-server 收到 MCP form elicitation；沒有該能力的測試 host 會回傳 ask_in_chat。 |
| 格式選擇保存 | 真實 agent 在未指定格式時呼叫選擇題；選擇保存為 native_form。使用者指定改用 HDevelop 後保存原句為 chat 來源，直接交付而不重問。 |
| 通用幾何 | 點、線、多邊形、矩形與旋轉矩形均通過；名稱預設區域 A/B/C，用途在各次執行綁定。 |
| 直接操作 | 真實 Edge 滑鼠驗證 25%、100%、400% 下拖移、旋轉和沿自身方向縮放；最大誤差約 5.7×10⁻¹⁴ 原圖像素。 |
| 一次性互動 | Sandbox iframe 驗證 MCP Apps 初始化、送出、摘要、重新開啟、取消、續答失敗重試及重複 submission ID。 |
| 瀏覽器備援 | 實際 in-app browser 畫框、旋轉及送出成功；完成後收合為摘要並提供返回 Chat 的續作內容。 |
| 多階段雙引擎 | 兩張具獨立身分的影像輸入、差分、分割、面積篩選、外接框量測、逐件條件判定、數值／曲線／Region 預覽均通過。 |
| 固定量測結果 | 原圖灰階嚴格小於 95，保留面積 5000–10000，取得 13 個物件；面積至少 6000 者為 9 個。獨立 Pillow 參考資料 total_area=82532，逐件座標／面積／寬高一致。 |
| 腳本交付 | 尚未執行及成功執行的原生腳本均可交付；回傳 resource_link 與穩定本機檔案。依賴 procedures 隨附。 |
| 相依與重跑 | HScript 與 HDevelop 外部 procedure 執行並隨檔交付；關閉服務後獨立 runner 重跑成功。HScript 在同一原生引擎預載相依文件。 |
| 保存與清理 | 輸入 hash、腳本版本、選取 revision 與各次 run 固定；清理任務後穩定交付區仍可開啟。 |
| Chat 圖片 | 使用 MCP SDK FromBytes 正確轉成 base64，測試解碼並核對 PNG signature，避免圖片內容不可讀。 |
| 相容與回歸 | 指定 clip.png 的原有雙引擎 matching／附件／路徑／錯誤恢復／取消／逾時／隔離測試通過。兩個引擎各 100 次穩定性測試通過。 |
| 安裝更新 | 修正 Windows 執行中的服務占用快取而導致備份失敗。5 項安裝回歸通過，真實快取更新成功，全部 61 個檔案一致，Codex 從安裝快取讀回 36 個工具及雙引擎。 |

正式原圖 SHA-256：`ee94e65c6e83163d79bbf3b4e8d32c11013e32674d4bf5874a7a13da024755a6`。固定量測參考資料在 `tests/fixtures/clip-measurement.json`，原 matching 參考資料維持不變。

## 證據位置

- `TestResults/v0.2/v0.2-final.trx`：最終 17 項測試全部通過，包含跨影像參考物件與未確認語言時停止。
- `TestResults/v0.2/v0.2.trx`：先前完整 16 項測試，含每引擎 100 次穩定性；原生計算在後續格式確認修改中維持相同。
- `TestResults/v0.2/v2-direct-edit.json`、`v2-app-bridge.json`、`v2-measurement.json`。
- `TestResults/v0.2/v2-generic-selections.png`：點、線、多邊形清單與圖像。
- `TestResults/v0.2/codex-final-package/codex-installation.json`：實際 Codex 讀回最終封裝的 Skill、36 個工具、App 資源與雙引擎。
- `TestResults/v0.2/codex-final-chat/`：真實多輪交談、從灰階含 95 修正為不含 95、重跑後由 10 個合格變為 9 個的事件與摘要。這輪在語言確認強化前完成。
- `TestResults/v0.2/codex-format/format-acceptance.json`：最後格式確認修改的真實 Codex 原生提問與雙格式實際檔案交付驗收。
- `TestResults/v0.2/codex-installed-final/codex-installation.json`：安裝修正後，從真實安裝快取讀回的工具與能力。
- `TestResults/v0.2/installer-regression.json`、`installation.log`：安裝占用、Worker 保護、其他服務保留與相同內容重裝驗證。
- `.scratch/live-input/answer.json`：實際瀏覽器提交的旋轉矩形答案。
- `dist/examples/`：雙引擎原生腳本及各自可重跑的完整工程。

## 環境限制與發行狀態

桌面原生視窗自動化曾逾時，開啟 Codex 面板的請求回報 queued，因此沒有把「桌面原生內嵌選取自動接續同一 Chat」列為已通過。內嵌續答依協定測試 host 驗證；實際互動以單次瀏覽器備援驗證。瀏覽器備援在完成後需把提供的簡短內容貼回 Chat。

更新快取曾遇到 Access is denied，已確認是執行中的 HALCON MCP Server 占用快取檔案。安裝器現在先比對所有檔案，需要更新時辨識並停止對應的服務，Worker 使用快取時暫停更新。安裝後核對所有套件檔案。診斷與回歸見 [安裝修正紀錄](INSTALLATION-FIX.zh-TW.md)，實際快取與發行包比對見 `dist/release-report.json`。

演算法通過範圍限於上述固定影像及判定定義；一般腳本成功執行時仍保留 `not_evaluated`，除非另有對應的獨立驗收。

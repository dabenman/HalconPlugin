# HALCON Plugin v0.3.7

0.3.0 已在實際 Codex Chat 完成原生 MCP、內嵌 ROI、同一 Chat 續答、clip 13 個物件及腳本交付。
0.3.1 修復空影像清單、載圖失敗重試、舊回應覆蓋影像及預覽名稱解析，並補上官方範例找圖工具。
0.3.2 畫完一個 ROI 就回到編輯，每個區域可分別刪除。若當次任務指定 ROI 數量與用途，選取清單會顯示進度與用途，收齊才能送出。
0.3.3 由指定欄位啟動繪圖，一次編輯一個 ROI。完成後可回編或另加具名補充 ROI。正式結果呈現同時回傳原生腳本與可攜 ZIP。
0.3.4 將開啟 ROI 編輯器與提交續答分成兩個回合。編輯器會提示何時儲存、何時送出，以及何時需要手動接續。
0.3.5 在 Codex 優先透過對話的選擇題詢問 HDevelop 或 HScript，並在開啟 ROI 前保存使用者選擇。
0.3.6 縮小 ROI 編輯器的字級、工具列及間距，更新淺色與深色配色，並穩定內嵌畫布與編輯按鈕的位置。
0.3.7 將指定欄位的同名草稿標成「確認 ROI」，開啟時自動切到草稿的影像，避免另存成重複名稱。
本次載圖修正須於更新連線後完成實際 Chat 驗收；HDevelop GUI 的入口驗收仍未完成。

在 Chat 描述需求、提供影像並討論。Agent 先看資料、取得影響方法的必要資訊，再查文件、產生原生 HScript 或 HDevelop、執行並回到 Chat 檢查結果。最後附上實際腳本與相依檔案。

## 安裝

需要 Windows x64、ASP.NET Core Runtime 10 x64、HALCON Standard 26.11.1 及有效授權。非預設安裝可設定 `HALCON_PLUGIN_ROOT`；範例目錄可設定 `HALCON_PLUGIN_EXAMPLES`。

解壓套件到可保留的目錄。解壓後根目錄應包含 `halcon-plugin` 資料夾，在相同位置註冊 marketplace：

```powershell
New-Item -ItemType Directory -Force .agents/plugins | Out-Null
'{"name":"halcon-local","plugins":[{"name":"halcon-plugin","source":{"source":"local","path":"./halcon-plugin"}}]}' |
    Set-Content .agents/plugins/marketplace.json -Encoding utf8
codex plugin marketplace add (Get-Location).Path
codex plugin add halcon-plugin@halcon-local
```

從 0.1 升級時，重新執行安裝命令並重新載入 Codex 的插件連線。工具以當段 Chat 啟動時的版本為準。資料預設保存在使用者的本機應用程式資料目錄 `HalconPlugin`；可用 `HALCON_PLUGIN_DATA` 另行指定。

也可直接執行解壓後的 `halcon-plugin/install.ps1`。它會註冊 marketplace、比對所有套件檔案，內容相同時直接完成並保留執行中的服務。需要更新時，先用 Windows Restart Manager 找出占用這個快取的程序，再停止其中確認為 HALCON MCP Server 的程序。若有 HALCON Worker 正在使用快取，會提示完成或取消演算法後再更新。安裝後會核對所有套件檔案的 hash，接著重新載入 Codex 的 HALCON 插件連線。

## 在 Chat 使用

直接說明要解決的問題，例如：

> 這張圖要檢查各物件的尺寸與合格條件。先看圖，有不清楚的地方再問我，最後用 HDevelop 實作並驗證，附上檔案。

可提供附件原檔或本機絕對路徑。Agent 會自行取得圖像尺寸等可確認資訊，只詢問仍影響方法的條件。一般 HALCON 知識問題直接查證後回答。沒有指定腳本格式時，準備產生程式前才詢問 HScript 或 HDevelop。只要腳本而不執行也可以，交付會標示尚未執行。

需要畫圖時，Agent 顯示一個帶有當次問題的選取介面。支援點、線、多邊形、矩形和旋轉矩形。矩形可直接拖移、沿自身方向縮放及旋轉；也能展開座標欄位。選取自動命名「區域 A、區域 B」，可自行改名。建立選取時不用指定 Golden 或搜尋等用途，Agent 在各次演算法輸入中綁定。

按「送出並繼續」會保存答案並透過 MCP App 通知目前 Chat。可取消或重新開啟修改。正式流程在同一 Chat 內完成；Host 未提供必要能力時明確回報連線問題，保留已保存資料。開發用瀏覽器介面不作為正式流程的自動備援。資料提交與續答分開，續答失敗可重試。

結果、必要預覽、數值與實際 `.hscript`／`.hdev` 連結回到 Chat。可用結果檔名、物件編號或區域名稱指出問題，Agent 保存回饋並修改後重跑。

## 工作檔與交付

每個任務保存原始輸入、腳本版本、互動答案與執行快照。可使用多張影像、資料檔、模型與前次輸出。原圖串流複製到任務目錄並保存 hash，不必把大影像上傳到 Chat。`halcon_import_image` 的 `preview=false` 可暫緩產生預覽；需要檢視或選取時再生成縮圖。HALCON 解碼與計算仍需要足夠的本機記憶體。預設允許 Chat 顯示必要的預覽；明確要求 `local_only` 時不把像素送進 Chat，改討論可用的座標或預覽授權。

交付包含真正的原生腳本與完整 ZIP。影像複本、相對路徑的輸入指標、ROI、參數、procedures、模型及執行結果放在同一輸出目錄。請完整解壓並以該目錄為工作目錄執行；整包搬到其他位置仍可使用，無須 MCP 服務。執行環境仍需要相符 HALCON 與授權。只下載原生檔案不會自動包含旁邊的影像或 procedures。

未執行的腳本若需要輸入，先由 `halcon_prepare_script` 整理依賴，保持 `not_executed` 狀態再交付。包含絕對路徑或缺少已知輸入的交付會被拒絕並提供修正方式。動態組成的檔案路徑仍須用實際執行驗證。

`halcon_evaluate_run` 保存明確數值條件、參考資料 hash 與逐件比對報告，驗證結果回到相同 run。原生定位和後處理量測使用不同輸出欄位。圖像上的編號對應 `_items` 的穩定物件身分。

執行狀態與驗證結果分別呈現：執行成功不等於算法已通過獨立驗收。舊 session、ROI 角色與執行快照維持可讀。

## 限制與錯誤

- `runtime_version_mismatch`：確認 native DLL 為 26.11.1。授權問題回報 `license_error`。XL 回報實際偵測能力，不自動降級。
- `source_unavailable`：Host 未提供可讀取的附件原檔；可改提供本機路徑或在互動介面選擇原檔。
- MCP Apps 收合、原生選擇題及 Chat 自動續答依 Host 實際能力協商。`halcon_get_connection` 可查看正式 MCP client 與 App 握手資訊；廣告能力與訊息 ACK 不等於整段對話已驗收通過。
- 工作在獨立 worker 執行，使用目前本機帳號權限。請執行自己信任的腳本。


# HALCON Plugin 使用手冊（情境實戰指南）

[English](USER_MANUAL.md) | **繁體中文** | [回到 README](../README.zh-TW.md)

本手冊針對 **HALCON Plugin (`halcon-plugin`)** 的各種實際產線與開發情境，整理了完整操作流程、可複製測試的 Prompt、互動工作台功能說明，以及進階部署方式，適合作為專案正式文件使用。

---

## 目錄

- [1. 情境速查總表](#1-情境速查總表)
- [2. 互動工作台（Workbench）操作指南](#2-互動工作台workbench操作指南)
- [3. 12 大實戰情境操作手冊](#3-12-大實戰情境操作手冊)
  - [情境 1：單圖 ROI 與參數化形狀匹配](#情境-1單圖-roi-與參數化形狀匹配)
  - [情境 2：超大影像 / XL（>4K / 16K / 32K+）與 1:1 像素級檢視](#情境-2超大影像--xl4k--16k--32k與-11-像素級檢視)
  - [情境 3：多圖獨立標註（Filmstrip 膠卷列）](#情境-3多圖獨立標註filmstrip-膠卷列)
  - [情境 4：左右並排對照 — Golden 參考圖 vs. 測試圖（Split 模式）](#情境-4左右並排對照--golden-參考圖-vs-測試圖split-模式)
  - [情境 5：跨視角同名特徵點配對與拼接（Pairs 模式）](#情境-5跨視角同名特徵點配對與拼接pairs-模式)
  - [情境 6：多光源／多曝光疊圖共用 ROI（Stack 模式）](#情境-6多光源多曝光疊圖共用-roistack-模式)
  - [情境 7：偵測框審核（Review 模式）與固定腳本調參](#情境-7偵測框審核review-模式與固定腳本調參)
  - [情境 8：OK / NG 批次資料集驗證與參數網格掃描](#情境-8ok--ng-批次資料集驗證與參數網格掃描)
  - [情境 9：產線節拍與逐句耗時剖析（Profiler）](#情境-9產線節拍與逐句耗時剖析profiler)
  - [情境 10：既有用戶 `.hdev`/`.hscript` 匯入除錯與中間步驟透視](#情境-10既有用戶-hdevhscript-匯入除錯與中間步驟透視)
  - [情境 11：灰階剖面線、遮罩/忽略區、量測卡尺與 3D 高度圖偽彩](#情境-11灰階剖面線遮罩忽略區量測卡尺與-3d-高度圖偽彩)
  - [情境 12：顧問交付包 — 驗收報告、`.hdvp`/C# 整合專案、DL `.hdict` 資料集](#情境-12顧問交付包--驗收報告hdvpc-整合專案dl-hdict-資料集)
- [4. 進階部署架構](#4-進階部署架構)
- [5. 完整 MCP 工具總覽表](#5-完整-mcp-工具總覽表)

---

## 1. 情境速查總表

| 你想解決什麼問題？ | AI 自動選用的 UI 模式 | 核心 MCP 工具 | 對應章節 |
| :--- | :--- | :--- | :---: |
| 框選單圖 ROI 並生成獨立可攜腳本 | `single` | `halcon_request_interaction`, `halcon_save_script`, `halcon_present_result` | [情境 1](#情境-1單圖-roi-與參數化形狀匹配) |
| 16K/32K+ 大圖小瑕疵、確認每顆 pixel | `single` / `review` + `HD 1:1` | `halcon_crop_patch`, `halcon_ui_pixel`, `WorkerXL` | [情境 2](#情境-2超大影像--xl4k--16k--32k與-11-像素級檢視) |
| 多張樣本各自標記瑕疵或區域 | `filmstrip` | `halcon_request_interaction` | [情境 3](#情境-3多圖獨立標註filmstrip-膠卷列) |
| 左邊看 Golden 範本、右邊畫測試圖搜尋區 | `split` | `halcon_request_interaction` (`roiPurposeImageIds`) | [情境 4](#情境-4左右並排對照--golden-參考圖-vs-測試圖split-模式) |
| 多相機拼接／立體校正同名點配對 | `pairs` | `halcon_request_interaction` (`minPairs`) | [情境 5](#情境-5跨視角同名特徵點配對與拼接pairs-模式) |
| 多方向光源／多曝光共用同一組 ROI | `stack` | `halcon_request_interaction` (`sharedRoi=true`) | [情境 6](#情境-6多光源多曝光疊圖共用-roistack-模式) |
| 結果「多抓 / 少抓」、不動程式只調參數 | `review` | `halcon_tune_parameters` | [情境 7](#情境-7偵測框審核review-模式與固定腳本調參) |
| 一口氣測整批 OK/NG 圖算過殺與漏檢 | `review`（針對最差樣本） | `halcon_run_batch`, `halcon_sweep_parameters` | [情境 8](#情境-8ok--ng-批次資料集驗證與參數網格掃描) |
| 計算速度太慢，想揪出瓶頸算子 | — | `halcon_profile_script` | [情境 9](#情境-9產線節拍與逐句耗時剖析profiler) |
| 客戶丟來寫到一半的 `.hdev` 要除錯 | — | `halcon_import_script`, `halcon_inspect_steps` | [情境 10](#情境-10既有用戶-hdevhscript-匯入除錯與中間步驟透視) |
| 量灰階對比、塗忽略區、量尺寸、看 3D 高度 | `profile` / `mask` / `metrology` + `3D / Z-Map` | `halcon_line_profile`, `halcon_render_colormap` | [情境 11](#情境-11灰階剖面線遮罩忽略區量測卡尺與-3d-高度圖偽彩) |
| 交給客戶驗收報告 / C# 串接 / HALCON DL | — | `halcon_generate_report`, `halcon_export_integration`, `halcon_export_dl_dataset` | [情境 12](#情境-12顧問交付包--驗收報告hdvpc-整合專案dl-hdict-資料集) |

---

## 2. 互動工作台（Workbench）操作指南

### 2.1 像素級檢視與多通道即時讀值

為了讓視覺工程師能精準檢查 1～3 像素等級的微小瑕疵與邊緣過渡，工作台畫布具備以下原生設計：

1. **無內插像素繪製（`image-rendering: pixelated`）**：放大時嚴格使用 Nearest-Neighbor 呈現每一顆真實 pixel 方塊，不會被瀏覽器雙線性平滑模糊。
2. **動態局部 1:1 高清重繪（`HD 1:1` Deep-Zoom）**：載入 4K / 16K / 32K 大圖時先顯示快速預覽；一旦滾輪或選單放大超過預覽比例，後端僅對**當前可視區域**即時裁切 1:1 原圖（`#hdTile`）覆蓋顯示，縮放列右側會亮起 **`HD 1:1`** 綠標，不需把整張巨圖塞進瀏覽器記憶體。
3. **最高 `6400%` 放大與像素格線（Pixel Grid）**：支援滾輪與下拉選單（含 `800%`、`1600%`、`3200%`、最高 `6400%`），縮放倍率 **`>= 800%`** 時自動在畫面疊加 1×1 像素格線。
4. **右下角即時座標與通道數值**：滑鼠移動時即時顯示整數 `(row, col)` 與各通道原始 pixel 值：
   - 8-bit 單通道灰階：`row 1012 · col 1008 · G 255`
   - 8-bit 3 通道 RGB：`row 20 · col 30 · R 12 G 134 B 245`
   - 16-bit / float 高度圖或多通道影像：透過原生 HALCON `pixel_patch` 讀取真實數值並顯示 `ch1`、`ch2`…

### 2.2 九種可累加互動 UI 模式

| 模式 ID | 名稱 | 適用場景 |
| :--- | :--- | :--- |
| `single` | 單圖 ROI 編輯器 | 單張影像框選模板、搜尋區、點／線／多邊形／矩形／旋轉矩形 |
| `filmstrip` | 多圖縮圖膠卷列 | 2 張以上獨立影像各自標註（含完成徽章與快速切換） |
| `split` | 左右並排對照 | 左固定 Golden 參考圖、右切換測試圖，支援同步縮放平移與欄位自動切焦點 |
| `pairs` | 同名特徵點配對 | 左右輪流點擊建立 `P1 ↔ P1'`、`P2 ↔ P2'` 對應點 |
| `stack` | 多光源疊圖共用 ROI | 同一座標系多層影像切換或滑桿混色，畫一次 ROI 套用全部圖層 |
| `review` | 偵測框審核 | 點擊切換 **✓ 確認瑕疵 ↔ ✕ 誤判**、一鍵放大、補畫漏抓框 |
| `profile` | 灰階剖面線探針 | 拉一條線即時繪出 1D 灰階剖面曲線與 `Min / Max / Mean / Std / SNR` |
| `mask` | 遮罩與忽略區 | 標記必抓區域與 `Exclude` 忽略區（如反光、Wafer 邊緣毛刺） |
| `metrology` | 量測卡尺 | 定義量測邊緣／距離／卡尺 ROI 與實體比例 |

### 2.3 雙語切換與平台相容提醒

- **自動雙語切換**：中文提問自動顯示繁體中文（也可隨時點右上角 `EN / 繁中` 切換），非中文提問預設英文。
- **Antigravity / Codex / Claude Code**：
  - **Antigravity**：完整支援側邊欄（Side Pane）與內嵌互動畫布。
  - **OpenAI Codex**：支援內嵌互動畫布（若首次安裝須從系統一般終端機執行 `install.ps1`）。
  - **Claude Code Desktop**：若因宿主限制內嵌 Widget 回呼而顯示 *「此宿主環境限制內嵌視窗回呼」*，直接點擊畫面上的 **「在本機瀏覽器開啟編輯器」**（或對話中的 `browser_url`），送出後回到對話說「已送出，請繼續」即可。

---

## 3. 12 大實戰情境操作手冊

> [!TIP]
> 建議**每個情境開一個全新對話**進行測試；下方每段 Prompt 皆可直接複製貼上，且範例檔名均對應本機 **HALCON 26.11.1** 官方範例圖。

---

### 情境 1：單圖 ROI 與參數化形狀匹配

- **適用情境**：剛接到新案子，想在單張圖片上框選標準件，產生**參數集中於頂端、可外部調參、獨立可攜**的腳本。
- **使用模式／工具**：`single`、`halcon_save_script`、`halcon_present_result`
- **複製測試 Prompt**：
  ```text
  請幫我載入官方範例圖 clip.png，並開啟互動介面讓我框選一個迴紋針作為 Golden 範本 ROI，接著使用參數化架構執行迴紋針形狀匹配、計算總數與中心座標，並最終交付 HDevelop 腳本與可攜 ZIP。
  ```
- **預期結果**：開啟 `single` 介面 → 畫完 ROI 按「確認並送出」→ AI 執行並呈現綠色匹配輪廓疊圖、總數、分數與座標 → 交付 `.hdev`、`parameters.json` 與 `project-files.zip`。

---

### 情境 2：超大影像 / XL（>4K / 16K / 32K+）與 1:1 像素級檢視

- **適用情境**：處理晶圓（Wafer）、大面積 PCB／面板圖時，全圖縮放看不見 5px 小瑕疵；或影像超過 `32768 px` 須啟用 **HALCON XL**。
- **使用模式／工具**：Deep-Zoom (`#hdTile` + `#pixelGrid`)、`halcon_crop_patch`、`halcon_ui_pixel`、`WorkerXL`
- **複製測試 Prompt**：
  ```text
  請幫我載入官方範例圖 largebw1.tif，先開互動介面讓我用滾輪放大到 800% 以上，確認出現 HD 1:1 綠標、清楚看到每顆像素與像素格線、以及右下角即時灰階數值；另外請幫我用 halcon_crop_patch 把 (row 400~800, col 400~800) 裁切出 1:1 原圖並回報灰階統計。
  ```
- **預期結果**：
  - 放大超過預覽解析度後亮起 `HD 1:1`，放大到 `>= 800%` 出現像素格線且無內插模糊；滑鼠移動時右下角跳出 `row ... · col ... · G ...`。
  - 對話中同時附帶 1:1 原始裁切圖與 `min_gray / max_gray / mean_gray / std_gray`。
  - 若匯入實拍 `> 32768 px` 大圖並選擇 HDevelop（`.hdev`），`variant="auto"` 會自動路由至 `HalconPlugin.WorkerXL` 執行。

---

### 情境 3：多圖獨立標註（Filmstrip 膠卷列）

- **適用情境**：一次匯入 3～10 張樣品圖，需要在每張圖上分別標註瑕疵或區域。
- **使用模式／工具**：`filmstrip`
- **複製測試 Prompt**：
  ```text
  請幫我載入官方範例圖 blister_01.png、blister_02.png、blister_03.png，開啟多圖互動介面讓我在這三張藥片泡殼圖上各自標註需要檢查的泡殼或瑕疵區域，之後計算各張圖標註區域的灰階統計與差異分析，最後交付 HDevelop 腳本與 ZIP。
  ```
- **預期結果**：自動啟動 `filmstrip` 模式，底部顯示縮圖列表與每張圖的標註數量徽章，支援上／下一張快速切換。

---

### 情境 4：左右並排對照 — Golden 參考圖 vs. 測試圖（Split 模式）

- **適用情境**：產線上有標準黃金樣品（Golden）與待測物（Target），需要一邊看 Golden、一邊畫測試圖搜尋區或排除區。
- **使用模式／工具**：`split`（支援逐欄位自動切換左側／右側畫布焦點與同步縮放平移）
- **複製測試 Prompt**：
  ```text
  請載入 printer_chip_01.png 當作 Golden 參考圖，以及 printer_chip_02.png 當作測試圖，開啟對照介面讓我左邊框選 Golden 範本、右邊框選測試圖的搜尋區，接著用跨圖形狀匹配比對兩張晶片的偏移量與分數，最後交付 HDevelop 腳本與 ZIP。
  ```
- **預期結果**：左邊固定 `printer_chip_01.png`、右邊顯示 `printer_chip_02.png`；點選對應 ROI 欄位時自動聚焦該側畫布。

---

### 情境 5：跨視角同名特徵點配對與拼接（Pairs 模式）

- **適用情境**：雙相機拼接、影像對位、單應性（Homography）校正，需要左右兩圖逐對點選同名特徵點。
- **使用模式／工具**：`pairs`
- **複製測試 Prompt**：
  ```text
  Please load the official mosaic example images pcb_01.png and pcb_02.png, and open an interactive view so I can pick at least 3 corresponding feature point pairs across the left and right images. Then compute the projective alignment between the two views, show the overlay preview, and deliver the HDevelop script and portable ZIP.
  ```
- **預期結果**：自動啟動 `pairs` 模式與英文預設介面，引導建立彩色編號的 `P1 ↔ P1'`、`P2 ↔ P2'`、`P3 ↔ P3'` 配對並回傳 `pairs` 結構資料。

---

### 情境 6：多光源／多曝光疊圖共用 ROI（Stack 模式）

- **適用情境**：光度立體（Photometric Stereo）四方向打光、明暗場雙打光或 HDR 多曝光影像，座標已對齊但不同圖層能看到的特徵不同。
- **使用模式／工具**：`stack`（`sharedRoi=true`）
- **複製測試 Prompt**：
  ```text
  請載入光度立體官方範例 braille_01.png、braille_02.png、braille_03.png、braille_04.png（四個方向光源的對齊影像），讓我可以切換不同光源圖層或拉動混色滑桿並畫出一個共用 ROI 框選點字區，接著在該 ROI 內做四光源光度立體分析（photometric_stereo）並顯示結果疊圖，最後交付 HDevelop 腳本與 ZIP。
  ```
- **預期結果**：上方出現光源切換按鈕與 Blend 滑桿，共用 ROI 一次畫完即套用到所有 4 張對齊影像。

---

### 情境 7：偵測框審核（Review 模式）與固定腳本調參

- **適用情境**：演算法跑出來覺得「多抓（誤判）」或「少抓（漏檢）」，不想口頭描述座標，想直接像標註軟體一樣點掉誤判框、補框漏抓，並讓 AI **只調 `parameters.json` 不改腳本邏輯**。
- **使用模式／工具**：`review`、`halcon_tune_parameters`
- **複製測試 Prompt**：
  ```text
  請用 clip.png 與 HDevelop 建立一支暗色物件門檻分割腳本（把門檻與最小面積寫在最前面讀取 parameters.json）先跑一版；接著開啟 review 模式讓我點掉誤判框並補畫漏抓框，送出後不要修改腳本原始碼，使用固定腳本調參模式（halcon_tune_parameters）根據我的審核結果調整參數重跑並交付最終 ZIP。
  ```
- **預期結果**：
  - `review` 介面載入自動偵測出的所有外框：點一下切換 `✓ 確認 ↔ ✕ 誤判`、點放大鍵飛至該框、點 `＋ 補畫漏抓框` 新增遺漏瑕疵。
  - AI 收到 `review_feedback` 後呼叫 `halcon_tune_parameters`，維持 `scriptVersionId` 與 SHA-256 完全不變，只更新 `parameters.json` 重跑。

---

### 情境 8：OK / NG 批次資料集驗證與參數網格掃描

- **適用情境**：單張圖調好還不夠，需要用整批標記 OK / NG 的樣本來量化過殺率／漏檢率，並從多組參數中選出「微調也不會翻車」的穩健區間。
- **使用模式／工具**：`halcon_run_batch`、`halcon_sweep_parameters`、`review`
- **複製測試 Prompt**：
  ```text
  請幫我載入官方藥片泡殼範例圖 blister_reference.png（標記 ok）、blister_01.png（標記 ok）、blister_02.png（標記 ng）、blister_03.png（標記 ng），使用 HDevelop 寫一支參數化的瑕疵／缺藥檢測腳本（把門檻與最小面積拉到最前面並讀取 parameters.json）。

  接著請執行兩件事：
  1. 用 halcon_run_batch 跑這 4 張圖，產出混淆矩陣（TP/TN/FP/FN、過殺率、漏檢率與 P95 耗時）。
  2. 不要改腳本原始碼，用 halcon_sweep_parameters 對門檻與最小面積做參數網格掃描，列出 Pareto 前緣與 robust_neighbors 最高的穩健參數組合，並針對還有誤判或漏檢的圖開啟 review 模式讓我確認。
  ```
- **預期結果**：獲得完整 Confusion Matrix、`avg/p95/max ms` 耗時統計、固定腳本多軸參數排行，以及最差案例清單。

---

### 情境 9：產線節拍與逐句耗時剖析（Profiler）

- **適用情境**：演算法準度過關，但客戶產線要求單張處理必須在 `150ms` 內完成，需要找出是哪幾個算子拖慢速度。
- **使用模式／工具**：`halcon_profile_script`（以及所有執行結果內建的 `_profile`）
- **複製測試 Prompt**：
  ```text
  請載入官方範例圖 clip.png，用 HDevelop 寫一支迴紋針暗色物件分割與形狀特徵分析腳本並跑一次；接著用 halcon_profile_script（設定產線節拍預算 taktBudgetMs = 150）做逐句耗時剖析，告訴我哪幾個算子佔最多時間、峰值記憶體多少 MB、有沒有超過 150ms 節拍，並給我優化建議。
  ```
- **預期結果**：回報逐行 `elapsed_ms`、`share_pct`、`peak_memory_mb`、`meets_takt_budget` 以及針對高耗時算子（如 `fft_generic`、`create_shape_model`、`mean_image` 等）的加速建議。

---

### 情境 10：既有用戶 `.hdev`/`.hscript` 匯入除錯與中間步驟透視

- **適用情境**：客戶提供一支既有的 `.hdev` 腳本，需要自動檢查它缺少哪些模型／範本檔，或找出瑕疵到底在哪一步驟被濾掉。
- **使用模式／工具**：`halcon_import_script`、`halcon_inspect_steps`
- **複製測試 Prompt**：
  ```text
  請用 halcon_import_script 匯入本機既有腳本：
  %APPDATA%\MVTec\HALCON-26.11-Progress-Steady\examples\hdevelop\Applications\Completeness-Check\ball.hdev
  告訴我它掃描到哪些外部相依檔與缺漏檔。

  接著請另外用官方範例圖 clip.png 建立一支包含多步驟（threshold -> connection -> select_shape）的 HDevelop 腳本，並用 halcon_inspect_steps 把中間變數（二值化區域、連通域、篩選後區域）各自的物件數量與疊圖一次秀給我看。
  ```
- **預期結果**：列出腳本行數、自動掃描的相依模型與缺漏檔；並一次產出每個中間變數的 `object_count` 與對應疊圖預覽。

---

### 情境 11：灰階剖面線、遮罩/忽略區、量測卡尺與 3D 高度圖偽彩

- **適用情境**：需要用數值決定門檻與濾波器、手動塗掉背景干擾區、設定量測卡尺，或檢視 16-bit / float 3D 高度圖。
- **使用模式／工具**：`profile`（`halcon_line_profile`）、`mask`、`metrology`、`halcon_render_colormap` + `3D / Z-Map`
- **複製測試 Prompt（擇一執行）**：
  - **11A. 灰階剖面線（`profile`）**：
    ```text
    請載入官方範例圖 printer_chip_01.png，用 profile 互動模式讓我拉一條橫跨元件與背景的剖面線，即時看灰階曲線與 SNR；送出後根據該線段的最小/最大/平均/標準差建議最合適的二值化門檻。
    ```
  - **11B. 遮罩／忽略區（`mask`）**：
    ```text
    請載入官方範例圖 printer_chip_01.png，用 mask 互動模式讓我框選「必抓檢查區」與「反光忽略區（Exclude）」，送出後在 HDevelop 腳本裡用 difference 排除忽略區再做瑕疵分割。
    ```
  - **11C. 量測卡尺（`metrology`）**：
    ```text
    請載入官方範例圖 clip.png，用 metrology 互動模式讓我拉一條量測線標記要量測的迴紋針寬度，送出後用 HALCON 量測算子計算邊緣間距（像素）並交付 HDevelop 腳本。
    ```
  - **11D. 3D 高度圖偽彩（`3D / Z-Map`）**：
    ```text
    請載入官方 3D 高度圖範例 mreut_dgm_2.0.tif，先用 halcon_render_colormap 分別以 turbo 和 jet 偽彩渲染給我看並回報實際高度範圍 (actual_min_z ~ actual_max_z)，接著開啟互動介面讓我用上方的 3D / Z-Map 工具列即時調整 Z Min / Z Max 與切換偽彩。
    ```

---

### 情境 12：顧問交付包 — 驗收報告、`.hdvp`/C# 整合專案、DL `.hdict` 資料集

- **適用情境**：演算法調校完成準備結案交付時，產出客戶可讀的驗收報告、可直接編譯串接產線軟體的 C# 專案＋`.hdvp` 模組，或把標註框匯出給 HALCON Deep Learning Tool (DLT)。
- **使用模式／工具**：`halcon_generate_report`、`halcon_export_integration`、`halcon_export_dl_dataset`
- **複製測試 Prompt**：
  - **12A. 驗收報告 ＋ `.hdvp`／C# 整合包**（接在任一已執行完成的任務後送出）：
    ```text
    這版結果 OK，請幫我完成客戶交付包：
    1. 用 halcon_generate_report 產出 HTML（內嵌疊圖與數據表）與 Markdown 雙格式客戶驗收報告。
    2. 用 halcon_export_integration 把演算法封裝成 inspect_frame.hdvp，並產出可直接用 dotnet run 執行的 C# (.NET 10 HDevEngine) 整合專案 ZIP。
    請把所有檔案連結都列給我。
    ```
  - **12B. 匯出原生 HALCON DL `.hdict` 資料集**：
    ```text
    請載入官方範例圖 blister_01.png 與 blister_02.png，開 filmstrip 互動介面讓我各自框選瑕疵位置，送出後請用 halcon_export_dl_dataset 匯出原生 HALCON Deep Learning 資料集（taskType="object_detection"，檔名 blister_dl.hdict）與可攜 ZIP。
    ```

---

## 4. 進階部署架構

### 4.1 遠端工控機 Worker 模式（Remote IPC Runner）

當開發者筆電（或無 Dongle 的電腦）沒有安裝 HALCON 授權或 GPU，而廠區工控機已安裝 HALCON 26.11.1 時：

> [!IMPORTANT]
> 若將 `HalconPlugin.Worker.exe serve` 綁定在 `127.0.0.1` 以外介面（例如 `--listen http://0.0.0.0:5876/`），請務必指定高強度 `--token` 並限制於產線私有內網、VPN 或 SSH Tunnel（`ssh -L 5876:127.0.0.1:5876 ipc`）內使用，切勿直接對外網開放埠口。

1. **在有授權的遠端工控機啟動 Worker HTTP 服務**：
   ```powershell
   # Standard Worker（監聽 5876 埠）
   .\HalconPlugin.Worker.exe serve --listen http://0.0.0.0:5876/ --token your-secret-token

   # （選配）XL Worker（監聽 5877 埠，供 >32768px HDevelop 運算）
   .\HalconPlugin.WorkerXL.exe serve --listen http://0.0.0.0:5877/ --token your-secret-token
   ```
2. **在本機設定環境變數**（建議透過 SSH Tunnel 如 `ssh -L 5876:127.0.0.1:5876 ipc` 轉發加密通道）：
   ```powershell
   $env:HALCON_REMOTE_WORKER_URL = "http://127.0.0.1:5876"
   $env:HALCON_REMOTE_WORKER_XL_URL = "http://127.0.0.1:5877"
   $env:HALCON_REMOTE_WORKER_TOKEN = "your-secret-token"
   ```
3. 重開 AI 對話並執行 `halcon_get_environment`，確認 `remote_worker.active = true` 後，所有演算任務皆會自動打包送往工控機執行並回傳結果。

### 4.2 本地 Streamable HTTP MCP 模式

除了預設 `stdio` 傳輸外，也可啟動本地 Streamable HTTP MCP 端點供支援 HTTP 的客戶端或除錯使用：

```powershell
dotnet "C:\Users\<User>\AppData\Local\HalconPlugin\claude-plugin\server\win-x64\HalconPlugin.Server.dll" --http --port 5875
```

啟動後端點為 `http://127.0.0.1:5875/mcp`。

---

## 5. 完整 MCP 工具總覽表

| 類別 | 工具名稱 | 用途說明 |
| :--- | :--- | :--- |
| **環境與知識** | `halcon_ping` / `halcon_get_server_status` | 免 `sessionId` 快速健康檢查；回報伺服器 PID、Uptime、索引與 Runtime 狀態、最近成功／錯誤與 Log 檔路徑 |
| | `halcon_get_environment` | 檢查本機 Standard / XL 引擎、授權、架構與遠端 Worker 狀態 |
| | `halcon_get_connection` | 回報目前連線的 MCP Client 與 MCP App 握手能力 |
| | `halcon_search_knowledge` / `halcon_read_knowledge` | 檢索（支援精準 Operator 排序與 `operatorName` / `sourceType` 篩選）與分頁閱讀本機文件（1–240 行，含 `has_more` / `next_offset`） |
| | `halcon_get_operator_reference` / `halcon_search_in_document` | 按章節（`signature`/`parameters`/`description` 等）或單一參數擷取算子文件；在文件內以關鍵字精準搜尋前後文 |
| | `halcon_find_related_operators` / `halcon_find_related_examples` | 查詢前置／後繼／替代／關聯算子，以及使用該算子的官方 `.hdev`/`.hscript` 範例 |
| | `halcon_get_operator_references` / `halcon_search_solution_guide` | 查詢文獻引用（明確區分官方引用與延伸論文推薦）以及全文檢索本機 HALCON Solution Guide PDF |
| | `halcon_find_image` | 在 HALCON 官方範例庫解析精準檔名 |
| **任務與資產** | `halcon_create_session` / `halcon_get_session` / `halcon_close_session` | 建立、查詢、關閉工作任務（支援 `preview` / `local_only` 政策） |
| | `halcon_get_task` / `halcon_remember_task` / `halcon_clean_workspace` | 讀寫任務摘要與清理暫存檔（保留交付成果） |
| | `halcon_import_image` / `halcon_import_file` | 串流匯入原圖與模型／資料檔案（超過 32K 自動標記 XL） |
| | `halcon_view_image` / `halcon_crop_patch` | 檢視全圖預覽或以 1:1 原圖解析度局部裁切並回報灰階統計 |
| | `halcon_line_profile` / `halcon_render_colormap` | 計算 1D 灰階剖面曲線與 SNR；渲染 Turbo / Jet / Gray 高度圖偽彩 |
| **互動 UI** | `halcon_list_ui_modes` | 列出所有已註冊的互動介面模式與選用指南 |
| | `halcon_request_interaction` / `halcon_get_interaction` / `halcon_reopen_interaction` | 開啟／讀取／重開互動工作台（`single` / `filmstrip` / `split` / `pairs` / `stack` / `review` / `profile` / `mask` / `metrology`） |
| | `halcon_open_workbench` / `halcon_open_chat_attachment` | 開啟檢視工作台或開啟對話附件 |
| | `halcon_ask_question` / `halcon_propose_roi` | 透過 MCP Elicitation 發問；儲存 AI 建議的草稿 ROI |
| **腳本開發與調校** | `halcon_choose_script_format` / `halcon_get_template` | 記錄/詢問交付格式（HDevelop / HScript）；讀取範本（含 `parameterized`） |
| | `halcon_save_script` / `halcon_read_script` | 儲存版本化腳本（含 `defaultParameters`）或讀取原始碼 |
| | `halcon_import_script` | 匯入既有用戶 `.hdev`/`.hscript` 並自動偵測外部相依檔與 `.hdvp` |
| | `halcon_run_script` / `halcon_prepare_script` / `halcon_get_run` / `halcon_cancel_run` | 執行、僅準備環境、查詢或取消執行（`variant="auto"` 自動切換 XL） |
| | `halcon_tune_parameters` | 固定腳本只調參數模式（不改程式碼、只更新 `parameters.json`） |
| **驗證、分析與批次** | `halcon_evaluate_run` | 依據明確數值與參考座標清單評分 |
| | `halcon_run_batch` | 批次跑 OK / NG 資料集，產出混淆矩陣、過殺／漏檢率與 P95 耗時 |
| | `halcon_sweep_parameters` | 固定腳本多軸網格掃描，計算 Pareto 前緣與平坦穩健區間（`robust_neighbors`） |
| | `halcon_profile_script` / `halcon_inspect_steps` | 逐句計時剖析與節拍檢核；擷取中間變數物件數與疊圖快照 |
| | `halcon_get_artifact` / `halcon_record_feedback` | 讀取執行產出檔；記錄人機討論回饋 |
| **交付與匯出** | `halcon_present_result` / `halcon_deliver_script` / `halcon_export_project` | 在對話呈現結果疊圖並交付獨立 `.hdev`/`.hscript` + `parameters.json` + ZIP |
| | `halcon_generate_report` | 產出客戶驗收報告（HTML 含內嵌疊圖 + Markdown） |
| | `halcon_export_integration` | 封裝 `.hdvp` 程序並產出可編譯 C# `.NET 10` 整合專案 ZIP |
| | `halcon_export_dl_dataset` | 匯出原生 HALCON Deep Learning `.hdict` 資料集與 ZIP |
| **App 內部通道** | `halcon_ui_action`, `halcon_ui_preview`, `halcon_ui_crop`, `halcon_ui_pixel`, `halcon_ui_colormap`, `halcon_ui_line_profile`, `halcon_ui_upload`, `halcon_ui_import_attachment` | 供嵌入式 MCP App 畫布使用的可視化內部工具 |

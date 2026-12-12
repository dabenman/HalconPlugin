# HALCON Plugin (`halcon-plugin`)

[English](README.md) | **繁體中文** | [日本語](README.ja.md)

> **專案文件與使用手冊**：[完整使用手冊與 12 大情境指南 (繁體中文)](docs/USER_MANUAL.zh-TW.md) · [User Manual & 12 Scenario Playbooks (EN)](docs/USER_MANUAL.md)

讓 AI（**Codex**、**Antigravity**、**Claude Code** 等支援 MCP 與 MCP Apps 的工具）在對話中直接完成 **MVTec HALCON 26.11 原生視覺演算法開發、互動式 ROI／偵測框審核、固定腳本調參，以及可攜式原生腳本交付**的本機插件。

> **核心特色**：所有影像計算與腳本執行都在**本機原生 HALCON 26.11.1 引擎**上完成（不需將原始大圖上傳給雲端），最終交付的 `.hdev`／`.hscript` 與 `project-files.zip` 可完全脫離插件獨立運行。

---

## 1. 專案用途與核心能力

| 能力 | 說明 |
| --- | --- |
| **原生雙引擎執行** | 支援 **HDevelop (`.hdev`)** 與 **HScript (`.hscript`)**；離線封裝 `MVTec.HalconDotNet`、`MVTec.HalconDotNetXL` 與 `MVTec.HScriptEngineDotNet`（執行期不需連 NuGet）。 |
| **HALCON XL 自動切換** | 預設 `variant="auto"`：匯入或執行超過 `32768 px` 的影像（或 HDevelop 執行期觸發標準版座標上限）時自動切換至獨立的 `HalconPlugin.WorkerXL`（`halconxl.dll` + `hdevenginecppxl.dll`）。註：MVTec 26.11 僅提供 HDevelop XL，`HScriptEngine` 為標準版限定。 |
| **雙語互動式視覺介面（MCP Apps）** | 預設英文、偵測中文自動切換繁體中文，右上角提供 `EN / 繁中` 手動切換；支援點、線、多邊形、矩形、旋轉矩形與邊界自動夾限。 |
| **9 種可累加互動 UI 模式** | AI 可依任務自動選擇：`single`（單圖）、`filmstrip`（多圖膠卷列）、`split`（參考圖／測試圖並排）、`pairs`（同名點配對）、`stack`（多光源疊圖共用 ROI）、`review`（偵測框審核）、`profile`（1D 灰階剖面線與 SNR）、`mask`（必抓／忽略遮罩）、`metrology`（量測卡尺）。 |
| **像素級無內插放大與通道數值** | 支援 `image-rendering: pixelated` 銳利繪製、最高 `6400%`（`>=800%` 顯示像素格線）、局部 `1:1` 原圖即時重繪（`HD 1:1`）、`halcon_crop_patch` 與右下角即時 `(row, col)` + 通道值（`G` / `R G B` / `ch1..N`）。 |
| **參數化腳本與固定腳本調參** | 產生腳本時將可調參數與安全預設值集中在 `main` 頂端，並容錯讀取 `parameters.json`。腳本定案後可用 `halcon_tune_parameters` **不動程式碼、只改參數重跑**。 |
| **OK/NG 批次驗證與參數網格掃描** | `halcon_run_batch` 產出混淆矩陣（過殺／漏檢率）與 P95 耗時；`halcon_sweep_parameters` 掃描多軸參數找出 Pareto 前緣與平坦穩健區間（`robust_neighbors`）。 |
| **節拍耗時剖析與既有 `.hdev` 除錯** | `halcon_profile_script` 逐句剖析耗時、峰值記憶體與節拍檢核；`halcon_import_script` + `halcon_inspect_steps` 可匯入客戶既有 `.hdev` 並擷取中間變數疊圖與計數。 |
| **3D 高度圖、顧問交付包與 DL 匯出** | `halcon_render_colormap`（`Turbo` / `Jet` + `3D / Z-Map` 工具列）、`halcon_generate_report`（HTML/MD 驗收報告）、`halcon_export_integration`（`.hdvp` + C# `.NET 10` 專案）、`halcon_export_dl_dataset`（原生 `.hdict`），並支援遠端工控機 Worker（`serve`）與 Streamable HTTP MCP（`--http`）。 |
| **本機官方知識庫檢索** | 直接檢索本機 HALCON 26.11 算子文件、Solution Guide PDF 與官方範例（`halcon_search_knowledge` / `halcon_get_operator_reference` / `halcon_search_in_document` / `halcon_find_related_operators` / `halcon_get_operator_references` / `halcon_search_solution_guide` / `halcon_find_image`），並提供免 `sessionId` 的健康檢查（`halcon_ping` / `halcon_get_server_status`）。 |
| **獨立可攜式交付** | 交付包含原生 `.hdev`／`.hscript`、縮排美化 `parameters.json`、原始輸入與相對路徑指標、已確認 ROI 與完整 `project-files.zip`，解壓後以該目錄為工作目錄即可直接在 HALCON 執行。 |

---

## 2. 環境需求與授權方式

### 2.1 系統與軟體需求

| 項目 | 需求規格 | 備註 |
| --- | --- | --- |
| **作業系統** | Windows 10 / 11 **x64** | 本插件僅支援 `win-x64`。 |
| **MVTec HALCON** | **HALCON 26.11.1**（`HALCON-26.11-Progress-Steady`） | 必須為 **26.11.1**（執行期會驗證 `halcon.dll` / `halconxl.dll` 版本，版本不符會回報 `runtime_version_mismatch`）。 |
| **HALCON 授權** | 有效的本機授權（USB Dongle / 本機授權檔 / 授權伺服器） | 無有效授權會回報 `license_error`。 |
| **.NET 執行環境** | **一般安裝執行用**：[.NET 10 ASP.NET Core Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)<br>**從原始碼編譯用**：[.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | 確認 `dotnet --list-runtimes` 可看到 `Microsoft.AspNetCore.App 10.x`。 |
| **PowerShell** | PowerShell 7（`pwsh`）或 Windows PowerShell 5.1 | 建議安裝 PowerShell 7 (`pwsh`)。 |
| **主機工具（Host）** | Codex CLI / Desktop（支援 `codex plugin`）、Antigravity 或 Claude Code | 需支援 MCP stdio 與 MCP Apps。 |

### 2.2 環境變數（選填）

| 環境變數 | 用途 | 預設行為 |
| --- | --- | --- |
| `HALCON_PLUGIN_ROOT` | 指定 HALCON 26.11 安裝根目錄（內含 `bin\x64-win64\halcon.dll`） | 依序自動偵測 `HALCONROOT`（須含 `26.11`）、`%LOCALAPPDATA%\Programs\MVTec\HALCON-26.11-Progress-Steady`、`%ProgramFiles%\MVTec\HALCON-26.11-Progress-Steady`。 |
| `HALCON_PLUGIN_EXAMPLES` | 指定 HALCON 官方範例目錄（`halcon_find_image` 與知識庫用） | `%APPDATA%\MVTec\<HALCON資料夾名>\examples` |
| `HALCON_PLUGIN_DATA` | 指定插件任務暫存、SQLite 與交付輸出根目錄 | `%LOCALAPPDATA%\HalconPlugin` |
| `HALCON_LICENSE_FILE` | 指定 HALCON 授權檔路徑 | 沿用系統／HALCON 預設授權設定 |
| `HALCON_LICENSE_SERVER` | 指定 HALCON 網路授權伺服器 | 沿用系統／HALCON 預設授權設定 |
| `HALCON_XL_AUTO_THRESHOLD` | 自訂自動切換 XL 的影像邊長門檻（像素） | `32768`（HALCON Standard 上限） |
| `HALCON_REMOTE_WORKER_URL` / `_XL_URL` | 遠端工控機 Worker HTTP 位址（`HalconPlugin.Worker.exe serve`） | 預設使用本機 Worker |
| `HALCON_REMOTE_WORKER_TOKEN` | 遠端 Worker Bearer 驗證權杖 | 無 |

### 2.3 授權方式與雙方權益聲明

- **專案授權**：本專案採用 **[Apache License 2.0](LICENSE)** 授權，著作權歸屬 **Copyright © 2026 Dabenman**（個人獨立開發工具）。完整聲明請見 [NOTICE](NOTICE)。
- **1. 獨立性與商標聲明**：`MVTec`、`HALCON`、`HDevelop`、`HScript` 為 MVTec Software GmbH 之商標或註冊商標。本專案為 **Dabenman 個人獨立開發之整合工具**，除非另行書面約定，非屬 MVTec Software GmbH 官方產品或官方保固範圍。
- **2. MVTec 原生套件與授權邊界**：Apache-2.0 授權**僅適用於本專案自寫程式碼**。預編譯包內附之 MVTec 官方 .NET 介面套件（`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` `26111.0.0`）仍受 **MVTec EULA**（`licenses/MVTec-eula.txt`）約束；原生 HALCON 26.11.1 執行庫（`halcon.dll`、`halconxl.dll`）與合法授權**不包含於本專案內**，使用者須另行合法取得。
- **3. 個人獨立開發歸屬與開源相依元件**：本專案由 **Dabenman** 以個人工具名義獨立維護，依 Apache-2.0 以「現狀（AS IS）」提供並排除默示擔保。第三方開源相依元件維持各自授權（詳見 [plugin/THIRD-PARTY-NOTICES](plugin/THIRD-PARTY-NOTICES)）：
  - `ModelContextProtocol` / `ModelContextProtocol.AspNetCore` / `ModelContextProtocol.Extensions.Apps` — Apache-2.0
  - `Microsoft.Data.Sqlite` — MIT
  - `SQLitePCLRaw` — Apache-2.0
  - `SQLite` — Public Domain
  - `PdfPig` — Apache-2.0

---

## 3. 安裝方式（免編譯、一行指令直接安裝）

本專案已在 GitHub Releases 提供**預先編譯打包好的 `win-x64` 套件**（包含 `HalconPlugin.Server`、`HalconPlugin.Worker`、`HalconPlugin.WorkerXL` 與 Skill）。**目標電腦完全不需要安裝 .NET SDK，也不需要 `git clone` 或執行任何編譯**，只需具備 **.NET 10 ASP.NET Core Runtime (x64)** 與 **HALCON 26.11.1**。

### 3.1 事前檢查

```powershell
# 1. 確認 .NET 10 ASP.NET Core Runtime (x64)
dotnet --list-runtimes | Select-String "AspNetCore.App 10"

# 2. 確認本機 HALCON 26.11.1 原生 DLL
$halconRoot = if ($env:HALCON_PLUGIN_ROOT) { $env:HALCON_PLUGIN_ROOT } elseif ($env:HALCONROOT -like '*26.11*') { $env:HALCONROOT } else { "$env:LOCALAPPDATA\Programs\MVTec\HALCON-26.11-Progress-Steady" }
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halcon.dll')
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halconxl.dll')
```

### 3.2 一鍵免編譯安裝（支援 Codex / Antigravity / Claude Code）

#### 方式 A：CMD 或 PowerShell 一行安裝（最推薦：免 `gh`、免登入、免 PowerShell 7、自動偵測 Store 版 Codex Desktop）

**命令提示字元（`cmd.exe`）**：
```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1"
```

**PowerShell**：
```powershell
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "$env:TEMP\install-halcon.ps1"; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

腳本完整相容 Windows 內建 PowerShell 5.1 與 PowerShell 7，會自動檢查 `.NET 10 ASP.NET Core Runtime` 與 `HALCON 26.11.1`、下載預編譯 `win-x64` Release ZIP、自動偵測 **Codex CLI／Microsoft Store 版 Codex Desktop**、**Antigravity** 與 **Claude Code**，全程免編譯一次裝到位。

若只想安裝到單一平台（例如只裝到 Codex）：

```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Platform codex
```

#### 升級與移除（`-Action install | upgrade | uninstall`）

同一支 `install.ps1` 支援 **安裝、升級、移除** 三種動作，適用 **Codex / Antigravity / Claude Code**（預設 `-Platform auto`，也可指定 `-Platform codex|antigravity|claude|all`）：

```cmd
:: 升級至最新 GitHub Release（保留歷史任務與交付檔案）
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action upgrade

:: 移除插件（預設保留歷史任務與交付檔案；若要一併清空請加上 -PurgeData）
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action uninstall
```

#### 方式 B：透過 GitHub CLI (`gh`)

```powershell
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

#### 方式 C：離線／廠區內網電腦安裝

從 GitHub Releases 下載 `install.ps1` 與 `halcon-plugin-0.4.0-win-x64.zip` 複製到目標電腦後執行：

```cmd
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -ZipPath .\halcon-plugin-0.4.0-win-x64.zip -Platform codex
```

#### 方式 D：交給本地 Agent 一次裝到位（複製 Prompt 即可）

直接貼給 **Antigravity**、**Claude Code** 或 **Codex**（若在 Codex Desktop 跳出請求沙盒外執行權限，按允許即可一次裝完）：

```text
請幫我「僅使用官方 GitHub Release 預編譯版（https://github.com/dabenman/HalconPlugin/releases/latest）」免編譯安裝 HALCON Plugin。

嚴格規則（禁止違反）：
- 嚴禁執行 `git clone`。
- 嚴禁下載原始碼壓縮檔或檢視原始碼。
- 嚴禁執行 `dotnet build`、`dotnet publish`、`dotnet restore` 或 `scripts/Package.ps1`。
- 禁止失敗時改用原始碼編譯：如果下載、網路或權限步驟失敗，絕對不要改為 clone 或自行編譯。請立即停止、回報完整錯誤訊息，並提供下方單行手動安裝指令與離線 Release ZIP 下載網址（https://github.com/dabenman/HalconPlugin/releases/latest）讓我手動執行。

執行步驟：
1. 請直接執行以下跨 Shell 單行指令（適用於 CMD / PowerShell / Git Bash；若沙盒限制無法寫入 `%USERPROFILE%\.codex`、`%USERPROFILE%\.gemini`、`%USERPROFILE%\.claude` 或 `%LOCALAPPDATA%\HalconPlugin`，請先向我申請沙盒外／提權執行權限）：
   powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item -Force -ErrorAction SilentlyContinue ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); & ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1'))"
2. `install.ps1` 會自動檢查 `.NET 10 ASP.NET Core Runtime (x64)` 與 `HALCON 26.11.1`、從 GitHub Releases 下載預編譯 `halcon-plugin-*-win-x64.zip`，並自動偵測安裝至 Codex（含 Store 版 Codex Desktop）、Antigravity 與 Claude Code。
3. 若主機政策完全禁止寫入工作區以外路徑，請明確告知並把上方單行指令原封不動交給我於 Windows 命令提示字元或 PowerShell 執行。
4. 安裝完成後，回報安裝版本與路徑，並提醒我重新載入插件／開啟新對話呼叫 `halcon_get_environment` 驗證。
```

安裝完成後，請**重新載入 Codex／Antigravity 的插件連線**（或重啟軟體），並開一個**新的對話**讓工具生效。

---

## 4. 檢視安裝狀態與常見排查

### 4.1 檢視安裝是否成功

1. **檢查 HALCON 雙引擎與 XL 狀態**：輸入「幫我檢查本機 HALCON 環境」→ 呼叫 `halcon_get_environment`，應回報 `hscript (standard)`、`hdev (standard)`、`hdev (xl)` 皆 `available: true`。
2. **檢查互動 UI 模式清單**：輸入「列出目前支援的所有互動 UI 模式」→ 呼叫 `halcon_list_ui_modes`，回傳 9 種模式（`single`、`filmstrip`、`split`、`pairs`、`stack`、`review`、`profile`、`mask`、`metrology`）。
3. **檢查 MCP App 連線與伺服器健康狀態**：
   - 呼叫 `halcon_ping` 或 `halcon_get_server_status`（不需 `sessionId`）檢視伺服器 PID、Uptime、HALCON Runtime 與知識索引狀態及 Log 檔路徑。
   - 呼叫 `halcon_get_connection` 檢視實際 MCP client 與內嵌介面握手狀態。

### 4.2 常見問題排查

若遇到連線異常或執行期錯誤，請附上診斷日誌 `%LOCALAPPDATA%\HalconPlugin\logs\server.log`（路徑亦可由 `halcon_get_server_status` 取得）以利快速定位問題。

| 錯誤現象 / 代碼 | 原因 | 解法 |
| --- | --- | --- |
| `The framework 'Microsoft.AspNetCore.App', version '10.0.0' was not found` | 缺少 .NET 10 ASP.NET Core Runtime x64 | 安裝 **.NET 10 ASP.NET Core Runtime (x64)** 後重啟終端與主機軟體。 |
| `pwsh` 無法辨識 | 未安裝 PowerShell 7 | 安裝 PowerShell 7 或改用 `powershell -ExecutionPolicy Bypass -File ...`。 |
| `Codex could not replace the HALCON cache` / `Access is denied` | 舊版 `HalconPlugin.Server.dll` 被背景 `dotnet.exe` 鎖定 | 在 Codex 中斷連線或結束執行中任務後重試 `install.ps1`。 |
| `runtime_missing` | 找不到 HALCON 26.11.1 目錄 | 確認 `bin\x64-win64\halcon.dll` 存在，並設定 `HALCON_PLUGIN_ROOT`。 |
| `runtime_version_mismatch` | 本機 `halcon.dll` 非 `26.11.1` | 設定 `HALCON_PLUGIN_ROOT` 指向 **26.11.1**。 |
| `license_error` | HALCON 授權無效或未插入 Dongle | 確認本機 HDevelop 可啟動，或設定 `HALCON_LICENSE_FILE` / `HALCON_LICENSE_SERVER`。 |
| `xl_hscript_unsupported` | `> 32768 px` 或指定 XL 卻選用 `.hscript` | MVTec 26.11 僅提供 HDevelop XL，請改用 **HDevelop (`.hdev`)**。 |

---

## 5. 完整使用流程

```mermaid
flowchart LR
    A["1. 描述任務與提供影像<br/>(範例圖名或本機絕對路徑)"] --> B["2. 決定腳本格式<br/>(HDevelop .hdev / HScript .hscript)"]
    B --> C["3. 互動式視覺標註<br/>(single / filmstrip / split / pairs / stack)"]
    C --> D["4. 產生參數化腳本並執行<br/>(超過 32K 自動切換 XL)"]
    D --> E["5. 檢視疊圖與 review 模式審核<br/>(點擊標記誤判 / 補框漏抓)"]
    E -->|"需調參不改程式"| F["6. 固定腳本只調參數<br/>(halcon_tune_parameters)"]
    F --> E
    E -->|"結果達標"| G["7. 交付獨立可攜套件<br/>(.hdev/.hscript + parameters.json + ZIP)"]
```

### 5.1 快速實測範例 Prompt

- **單圖 ROI + 參數化形狀匹配**：
  > 請幫我載入官方範例圖 `clip.png`，並開啟互動介面讓我框選一個迴紋針作為 ROI，接著用參數化架構執行迴紋針形狀匹配、計算總數與中心座標，最後交付 HDevelop 腳本與 ZIP。
- **左右並排對照（`split` 模式）**：
  > 請載入 `printer_chip_01.png` 當作 Golden 參考圖，`printer_chip_02.png` 當作測試圖，開啟左右對照介面讓我左邊框選 Golden、右邊框選搜尋區，執行跨圖形狀匹配並交付 HDevelop 腳本。
- **多光源疊圖共用 ROI（`stack` 模式）**：
  > 請載入光度立體官方範例 `braille_01.png`、`braille_02.png`、`braille_03.png`、`braille_04.png`，讓我切換光源圖層並畫出共用 ROI，執行 `photometric_stereo` 分析點字並交付 HDevelop 腳本。
- **偵測框審核（`review` 模式）＋固定腳本調參**：
  > 用 `review` 模式把最新結果的偵測框開給我審核，我要標記誤判與補框漏抓；送出後不要改腳本邏輯，先幫我用固定腳本調參模式調整門檻重跑。

完整 **12 大實戰情境手冊**（含 16K/32K 像素級檢查、OK/NG 批次驗證與網格掃描、耗時剖析、匯入既有 `.hdev`、3D 偽彩高度圖、HTML 報告／C# 整合包、DL `.hdict` 匯出與遠端工控機架構）請參閱 **[docs/USER_MANUAL.zh-TW.md](docs/USER_MANUAL.zh-TW.md)**（英文版：**[docs/USER_MANUAL.md](docs/USER_MANUAL.md)**）。

---

## 6. 從原始碼編譯與測試（維護者用）

```powershell
dotnet restore
dotnet build --no-restore

$env:HALCON_ACCEPTANCE_IMAGE = "$env:APPDATA\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png"
$env:HALCON_TEST_ARTIFACTS   = "$PWD\TestResults\local"
dotnet test --no-restore

# 發布前強制驗收門檻（版本一致性、全套無 --filter 測試、冷啟動競態、深層路徑、Package.ps1、Codex 實測）
pwsh -NoProfile -File scripts/Release-Gate.ps1
# 完整壓力版（48 次冷啟動 + 6 組深層路徑）
pwsh -NoProfile -File scripts/Release-Gate.ps1 -FullStress

# 僅打包 Release 壓縮包
pwsh -NoProfile -File scripts/Package.ps1
```

- Release 壓縮包：`dist/halcon-plugin-0.4.0-win-x64.zip`
- 版本變更紀錄：[CHANGELOG.md](CHANGELOG.md) · [歷史驗收封存](docs/archive)

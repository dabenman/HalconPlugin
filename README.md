# HALCON Plugin (`halcon-plugin`)

讓 AI（Codex / Antigravity 等支援 MCP 與 MCP Apps 的工具）在對話中直接完成 **MVTec HALCON 26.11 原生視覺演算法開發、互動式 ROI／偵測框審核、固定腳本調參，以及可攜式原生腳本交付**的本機插件。

> **核心特色**：所有影像計算與腳本執行都在**本機原生 HALCON 26.11.1 引擎**上完成（不需將原始大圖上傳給雲端），最終交付的 `.hdev`／`.hscript` 與 `project-files.zip` 可完全脫離插件獨立運行。

---

## 1. 專案用途與核心能力

| 能力 | 說明 |
| --- | --- |
| **原生雙引擎執行** | 支援 **HDevelop (`.hdev`)** 與 **HScript (`.hscript`)**；離線封裝 `MVTec.HalconDotNet`、`MVTec.HalconDotNetXL` 與 `MVTec.HScriptEngineDotNet`（執行期不需連 NuGet）。 |
| **HALCON XL 自動切換** | 預設 `variant="auto"`：匯入或執行超過 `32768 px` 的影像（或 HDevelop 執行期觸發標準版座標上限）時自動切換至獨立的 `HalconPlugin.WorkerXL`（`halconxl.dll` + `hdevenginecppxl.dll`）。註：MVTec 26.11 僅提供 HDevelop XL，`HScriptEngine` 為標準版限定。 |
| **雙語互動式視覺介面（MCP Apps）** | 預設英文、偵測中文自動切換繁體中文，右上角提供 `EN / 繁中` 手動切換；支援點、線、多邊形、矩形、旋轉矩形與邊界自動夾限。 |
| **6 種可累加互動 UI 模式** | AI 可依任務自動選擇：`single`（單圖）、`filmstrip`（多圖縮圖列）、`split`（參考圖／測試圖並排對照）、`pairs`（同名點配對）、`stack`（多光源疊圖共用 ROI）、`review`（偵測框審核：點擊切換真瑕疵／誤判、放大檢視、補框漏抓）。 |
| **參數化腳本與固定腳本調參** | 產生腳本時將可調參數與安全預設值集中在 `main` 頂端，並容錯讀取 `parameters.json`（缺檔／損毀／型別錯誤自動回退預設值）。腳本定案後可用 `halcon_tune_parameters` **不動程式碼、只改參數重跑**。 |
| **本機官方知識庫檢索** | 直接檢索本機已安裝 HALCON 26.11 的算子文件與官方範例（`halcon_search_knowledge` / `halcon_read_knowledge` / `halcon_find_image`）。 |
| **獨立可攜式交付** | 交付包含原生 `.hdev`／`.hscript`、縮排美化 `parameters.json`、原始輸入與相對路徑指標、已確認 ROI 與完整 `project-files.zip`，解壓後以該目錄為工作目錄即可直接在 HALCON 執行。 |

---

## 2. 環境需求與授權方式

### 2.1 系統與軟體需求

| 項目 | 需求規格 | 備註 |
| --- | --- | --- |
| **作業系統** | Windows 10 / 11 **x64** | 本插件僅支援 `win-x64`。 |
| **MVTec HALCON** | **HALCON 26.11.1**（`HALCON-26.11-Progress-Steady`） | 必須為 **26.11.1**（執行期會驗證 `halcon.dll` / `halconxl.dll` 版本，版本不符會回報 `runtime_version_mismatch`）。 |
| **HALCON 授權** | 有效的本機授權（USB Dongle / 本機授權檔 / 授權伺服器） | 無有效授權會回報 `license_error`。 |
| **.NET 執行環境** | **執行用**：[.NET 10 ASP.NET Core Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)<br>**從原始碼編譯用**：[.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | 確認 `dotnet --info` 可看到 `Microsoft.AspNetCore.App 10.x`（以及 `10.x` SDK 若需編譯）。 |
| **PowerShell** | PowerShell 7（`pwsh`）或 Windows PowerShell 5.1 | 打包與安裝腳本使用 PowerShell；建議安裝 PowerShell 7 (`pwsh`)。 |
| **主機工具（Host）** | Codex CLI / Desktop（支援 `codex plugin`）或 Antigravity | 需支援 MCP stdio 與 MCP Apps。 |

### 2.2 環境變數（選填）

若您的 HALCON 未安裝在預設路徑，或需指定授權與資料目錄，可設定以下環境變數：

| 環境變數 | 用途 | 預設行為 |
| --- | --- | --- |
| `HALCON_PLUGIN_ROOT` | 指定 HALCON 26.11 安裝根目錄（內含 `bin\x64-win64\halcon.dll`） | 依序自動偵測 `HALCONROOT`（須含 `26.11`）、`%LOCALAPPDATA%\Programs\MVTec\HALCON-26.11-Progress-Steady`、`%ProgramFiles%\MVTec\HALCON-26.11-Progress-Steady`。 |
| `HALCON_PLUGIN_EXAMPLES` | 指定 HALCON 官方範例目錄（`halcon_find_image` 與知識庫用） | `%APPDATA%\MVTec\<HALCON資料夾名>\examples` |
| `HALCON_PLUGIN_DATA` | 指定插件任務暫存、SQLite 與交付輸出根目錄 | `%LOCALAPPDATA%\HalconPlugin` |
| `HALCON_LICENSE_FILE` | 指定 HALCON 授權檔路徑 | 沿用系統／HALCON 預設授權設定 |
| `HALCON_LICENSE_SERVER` | 指定 HALCON 網路授權伺服器 | 沿用系統／HALCON 預設授權設定 |
| `HALCON_XL_AUTO_THRESHOLD` | 自訂自動切換 XL 的影像邊長門檻（像素） | `32768`（HALCON Standard 上限） |

### 2.3 授權方式與第三方元件聲明

1. **MVTec HALCON 授權（需另行合法取得）**
   - 本插件**不包含** HALCON 原生執行庫（`halcon.dll`、`halconxl.dll`）與授權；使用者必須在執行機器上另行安裝合法授權的 **MVTec HALCON 26.11.1**。
   - 打包產物內含 MVTec 官方 .NET 封裝套件（`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` `26111.0.0`），其使用受 MVTec EULA 規範（打包後位於 `licenses/MVTec-eula.txt`）。
2. **開源相依元件**（詳見 [plugin/THIRD-PARTY-NOTICES](plugin/THIRD-PARTY-NOTICES)）
   - `ModelContextProtocol` / `ModelContextProtocol.Extensions.Apps` — Apache-2.0
   - `Microsoft.Data.Sqlite` — MIT
   - `SQLitePCLRaw` — Apache-2.0
   - `SQLite` — Public Domain

---

## 3. 安裝方式（免編譯、一行指令直接安裝）

本專案已在 GitHub Releases 提供**預先編譯打包好的 `win-x64` 套件**（包含 `HalconPlugin.Server`、`HalconPlugin.Worker`、`HalconPlugin.WorkerXL` 與 Skill）。**目標電腦完全不需要安裝 .NET SDK，也不需要 `git clone` 或執行任何編譯**，只需具備 **.NET 10 ASP.NET Core Runtime (x64)** 與 **HALCON 26.11.1**。

### 3.1 事前檢查（建議在新電腦先跑一次）

```powershell
# 1. 確認 .NET 10 ASP.NET Core Runtime (x64)
dotnet --list-runtimes | Select-String "AspNetCore.App 10"

# 2. 確認本機 HALCON 26.11.1 原生 DLL
$halconRoot = if ($env:HALCON_PLUGIN_ROOT) { $env:HALCON_PLUGIN_ROOT } elseif ($env:HALCONROOT -like '*26.11*') { $env:HALCONROOT } else { "$env:LOCALAPPDATA\Programs\MVTec\HALCON-26.11-Progress-Steady" }
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halcon.dll')
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halconxl.dll')
```

---

### 3.2 一鍵免編譯安裝（支援 Codex / Antigravity / Claude Code 自動偵測）

#### 方式 A：透過 GitHub CLI（推薦，私有倉庫也直接可用）

只要該電腦已登入 `gh auth login`，執行以下一行指令即可自動下載預編譯 Release ZIP 並完成安裝：

```powershell
# 自動偵測電腦上已安裝的平台（Codex / Antigravity / Claude Code）並安裝
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1"
```

只安裝指定平台（例如只裝到 Codex）：

```powershell
# 只安裝至 Codex
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform codex

# 只安裝至 Antigravity
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform antigravity

# 只安裝至 Claude Code
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform claude
```

> 若沒有安裝 PowerShell 7（`pwsh`），將上方 `pwsh` 換成 `powershell -ExecutionPolicy Bypass` 即可。

#### 方式 B：公開倉庫或使用 `GITHUB_TOKEN` 一鍵安裝（不需安裝 `gh`）

```powershell
# 若倉庫為私有，先設定 $env:GITHUB_TOKEN = "<你的 GitHub PAT>"
irm https://raw.githubusercontent.com/dabenman/HalconPlugin/main/install.ps1 | iex
```

#### 方式 C：離線／廠區內網電腦安裝（完全免連網、免編譯）

從 GitHub Releases 下載 `install.ps1` 與 `halcon-plugin-0.3.7-win-x64.zip` 複製到目標電腦後執行：

```powershell
pwsh -NoProfile -File .\install.ps1 -ZipPath .\halcon-plugin-0.3.7-win-x64.zip -Platform codex
```

（若 `codex` 不在預設 PATH，可加上 `-Codex "C:\path\to\codex.exe"`。）

#### 方式 D：直接交給本地 Agent 自動安裝（複製 Prompt 即可）

不想自己手動開終端機執行指令時，可直接把下面這段 Prompt 貼到目標電腦的 **Codex / Antigravity / Claude Code** 對話中，讓本地 Agent 自動檢查環境、下載預編譯 Release 套件並完成安裝：

```text
請幫我免編譯安裝 HALCON Plugin（GitHub 倉庫：dabenman/HalconPlugin）：
1. 先檢查本機是否為 Windows x64、是否已安裝 .NET 10 ASP.NET Core Runtime (x64)，以及 HALCON 26.11.1（確認 bin\x64-win64\halcon.dll 與 halconxl.dll 存在；若有缺少請直接告訴我缺哪一項與下載方式）。
2. 不要 git clone，也不要在本機編譯原始碼；請直接從 dabenman/HalconPlugin 最新 GitHub Release 下載 install.ps1（優先用 gh release download，若沒有 gh 則從 https://raw.githubusercontent.com/dabenman/HalconPlugin/main/install.ps1 下載）。
3. 執行該 install.ps1（若系統沒有 pwsh 請改用 powershell -ExecutionPolicy Bypass），依我目前使用的平台自動安裝預編譯好的 win-x64 套件（不要覆蓋我其他既有插件）。
4. 安裝完成後回報安裝路徑、版本號，以及接下來是否需要重新載入插件或開新對話驗證 halcon_get_environment。
```

安裝完成後，請**重新載入 Codex／Antigravity 的插件連線**（或重啟軟體），並開一個**新的對話**讓工具生效。

---

## 4. 檢視安裝狀態與常見排查

### 4.1 檢視安裝是否成功

在新開啟的對話中直接輸入以下指令，確認環境與工具皆正常回報：

1. **檢查 HALCON 雙引擎與 XL 狀態**：
   > 幫我檢查本機 HALCON 環境
   - AI 會呼叫 `halcon_get_environment`，正常應回報：
     - `hscript` (`standard`, `26.11.1.0`)：`available: true`
     - `hdev` (`standard`, `26.11.1.0`)：`available: true`
     - `hdev` (`xl`, `26.11.1.0`)：`available: true`（`auto_threshold_px: 32768`）
2. **檢查互動 UI 模式清單**：
   > 列出目前支援的所有互動 UI 模式
   - AI 會呼叫 `halcon_list_ui_modes`，應回傳 6 種模式：`single`、`filmstrip`、`split`、`pairs`、`stack`、`review`。
3. **檢查 MCP App 連線**：
   - 呼叫 `halcon_get_connection` 可檢視目前 Host 的 MCP client 名稱、MCP Apps 嵌入狀態與能力協商結果。

### 4.2 其他電腦安裝常見問題排查

| 錯誤現象 / 代碼 | 原因 | 解法 |
| --- | --- | --- |
| `scripts/Install.ps1` 找不到檔案 | 尚未執行打包，`dist/` 不存在 | 先執行 `pwsh -NoProfile -File scripts/Package.ps1`，再執行 `scripts/Install.ps1`。 |
| `pwsh` 無法辨識 | 該電腦未安裝 PowerShell 7 | 安裝 PowerShell 7（`winget install Microsoft.PowerShell`）或改用 `powershell -ExecutionPolicy Bypass -File ...`。 |
| `Codex could not replace the HALCON cache` / `Access is denied` | 舊版 `HalconPlugin.Server.dll` 仍被背景 `dotnet.exe` 鎖定 | 在 Codex 中斷連線或關閉正在執行的 HALCON 任務後重試 `install.ps1`（腳本會透過 Restart Manager 自動停止閒置 MCP Server）。 |
| `The framework 'Microsoft.AspNetCore.App', version '10.0.0' was not found` | 缺少 .NET 10 ASP.NET Core Runtime x64 | 安裝 **.NET 10 ASP.NET Core Runtime (x64)** 後重啟終端與 Codex。 |
| `runtime_missing` | 找不到 HALCON 26.11.1 安裝目錄 | 確認 `bin\x64-win64\halcon.dll` 存在，並設定系統環境變數 `HALCON_PLUGIN_ROOT` 指向 HALCON 26.11 根目錄。 |
| `runtime_version_mismatch` | 本機 `halcon.dll` 版本非 `26.11.1` | 確認環境變數 `HALCON_PLUGIN_ROOT` 指向 **26.11.1**（避免 `HALCONROOT` 指到舊版 24.11 / 25.11）。 |
| `license_error` | HALCON 授權無效或未插入 Dongle | 確認本機 HDevelop 可正常啟動，或設定 `HALCON_LICENSE_FILE` / `HALCON_LICENSE_SERVER`。 |
| `xl_hscript_unsupported` | 影像超過 `32768 px` 或指定 XL，卻選用 `.hscript` | MVTec HALCON 26.11 僅提供 HDevelop XL；請將該任務腳本格式改為 **HDevelop (`.hdev`)**。 |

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

### 5.1 標準步驟說明

1. **提供影像與目標**：
   - 可直接說官方範例檔名（如 `clip.png`、`printer_chip_01.png`、`braille_01.png`），或提供本機絕對路徑（例如大尺寸 `16K×20K` BMP，不需透過 Chat 上傳，插件會在本機串流複製並保留原圖像素）。
2. **確認交付腳本格式**：
   - 明確指定要 **HDevelop (`.hdev`)** 或 **HScript (`.hscript`)**；若未指定，AI 會在動手寫程式前詢問。
3. **互動式 ROI 標註**：
   - 需要框選範本、搜尋區或配對點時，Chat 會嵌入互動介面。畫完每個 ROI 按 **「完成 ROI」**，全部完成後按 **「確認並送出」** 即可自動續答。
   - 若介面語系需切換，右上角可隨時點 `EN / 繁中`。
4. **執行、審核與迭代修正**：
   - AI 產生的腳本會把可調參數與安全預設值放在最前面，並自動讀取同目錄的 `parameters.json`（就算 `parameters.json` 遺失或損毀也會安全回退預設值）。
   - 若偵測結果有多抓（誤判）或少抓（漏抓），可請 AI 開啟 **`review` 模式**：在畫布或右側清單點一下即可把該框切為 **✕ 誤判**（也可點「放大」直跳大圖局部細節），少抓處按 **「＋ 補框漏抓」** 直接畫框，送出後 AI 會收到結構化的 `confirmed / false_positives / missed` 回饋並精準修正。
   - 若演算法邏輯已確認、只需微調數值，直接要求「**固定腳本只調參數**」，AI 會透過 `halcon_tune_parameters` 鎖定同一個腳本版本（相同 SHA-256），只更新 `parameters.json` 重跑。
5. **交付與脫離插件獨立執行**：
   - 最終會回傳三個關鍵產物：原生腳本（`.hdev` 或 `.hscript`）、可調參數檔（`parameters.json`）與完整壓縮包（`project-files.zip`）。
   - 將 `project-files.zip` **完整解壓到任意資料夾**，以該資料夾為工作目錄開啟原生腳本即可在任何安裝 HALCON 26.11.1 的電腦獨立執行，完全不需要 MCP Server；後續微調只需直接編輯旁邊的 `parameters.json`。

### 5.2 快速實測範例 Prompt

- **範例 1：單圖 ROI + 參數化形狀匹配（中文介面）**
  > 請幫我載入官方範例圖 `clip.png`，並開啟互動介面讓我框選一個迴紋針作為 ROI，接著用參數化架構執行迴紋針形狀匹配、計算總數與中心座標，最後交付 HDevelop 腳本與 ZIP。
- **範例 2：左右並排對照（`split` 模式）**
  > 請載入 `printer_chip_01.png` 當作 Golden 參考圖，`printer_chip_02.png` 當作測試圖，開啟左右對照介面讓我左邊框選 Golden、右邊框選搜尋區，執行跨圖形狀匹配並交付 HDevelop 腳本。
- **範例 3：多光源疊圖共用 ROI（`stack` 模式）**
  > 請載入光度立體官方範例 `braille_01.png`、`braille_02.png`、`braille_03.png`、`braille_04.png`，讓我切換光源圖層並畫出共用 ROI，執行 `photometric_stereo` 分析點字並交付 HDevelop 腳本。
- **範例 4：偵測框審核（`review` 模式）＋固定腳本調參**
  > 用 `review` 模式把最新結果的偵測框開給我審核，我要標記誤判與補框漏抓；送出後不要改腳本邏輯，先幫我用固定腳本調參模式調整門檻重跑。

---

## 6. 開發與測試（給維護者）

```powershell
dotnet restore
dotnet build --no-restore

# 執行原生 HALCON 與 Playwright 測試（需本機已安裝 HALCON 26.11.1 與有效授權）
$env:HALCON_ACCEPTANCE_IMAGE = "$env:APPDATA\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png"
$env:HALCON_TEST_ARTIFACTS   = "$PWD\TestResults\local"
dotnet test --no-restore

# 打包 Release（含 Server、Worker、WorkerXL 與 ZIP）
pwsh -NoProfile -File scripts/Package.ps1
```

- 打包產物：`dist/halcon-plugin-0.3.7-win-x64.zip`
- 本地 Marketplace 目錄：`dist/marketplace`
- 更多細節與驗收紀錄請見 [plugin/README.zh-TW.md](plugin/README.zh-TW.md) 與 [docs/ACCEPTANCE-v0.3.1.zh-TW.md](docs/ACCEPTANCE-v0.3.1.zh-TW.md)。

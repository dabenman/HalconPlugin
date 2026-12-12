# HALCON Plugin (`halcon-plugin`)

**English** | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md)

> **Project Documentation**: [User Manual & 12 Scenario Playbooks (EN)](docs/USER_MANUAL.md) · [完整使用手冊與 12 大情境指南 (繁體中文)](docs/USER_MANUAL.zh-TW.md)

Chat-led **MVTec HALCON 26.11** algorithm development, interactive ROI & detection-box triage, fixed-script parameter tuning, and portable native script delivery for local AI agents (**Codex**, **Antigravity**, and **Claude Code**).

> **Local-first by design**: All image decoding, computation, and script execution run on your **local native HALCON 26.11.1** engine (full-resolution images never leave your machine). Delivered `.hdev` / `.hscript` scripts and `project-files.zip` run standalone without the plugin service.

---

## 1. Purpose & Key Capabilities

| Capability | Description |
| --- | --- |
| **Native Dual-Engine Execution** | Supports **HDevelop (`.hdev`)** and **HScript (`.hscript`)**; bundles `MVTec.HalconDotNet`, `MVTec.HalconDotNetXL`, and `MVTec.HScriptEngineDotNet` offline (no runtime NuGet connection required). |
| **Automatic HALCON XL Switching** | Defaults to `variant="auto"`: automatically routes images exceeding `32768 px` (or HDevelop runs hitting Standard coordinate limits) to the isolated `HalconPlugin.WorkerXL` (`halconxl.dll` + `hdevenginecppxl.dll`). Note: MVTec HALCON 26.11 provides XL for HDevelop only (`HScriptEngine` is Standard-only). |
| **Bilingual Interactive UI (MCP Apps)** | Defaults to English, auto-switches to Traditional Chinese when Chinese prompts are detected, and includes an in-UI `EN / 繁中` toggle. Supports points, lines, polygons, rectangles, rotated rectangles, and automatic edge clamping. |
| **9 Extensible Interactive UI Modes** | AI automatically selects the right layout: `single`, `filmstrip`, `split`, `pairs`, `stack`, `review`, `profile` (1D gray cross-section & SNR), `mask` (include/exclude zones), and `metrology` (caliper measurement). |
| **Pixel-Exact Deep-Zoom & Channel Readout** | Nearest-neighbor (`pixelated`) rendering up to `6400%` with pixel grid (`>=800%`), on-demand `1:1` viewport tile (`HD 1:1`), `halcon_crop_patch`, and live bottom-right `(row, col)` + per-channel pixel values (`G`, `R G B`, `ch1..N`). |
| **Parameterized Scripts & Fixed-Script Tuning** | Generated scripts declare all tunable parameters with safe defaults at the top of `main` and fault-tolerantly load `parameters.json`. Once logic is locked, use `halcon_tune_parameters` to **tune parameters without editing script source**. |
| **OK/NG Batch Evaluation & Parameter Sweep** | `halcon_run_batch` computes Confusion Matrix (`TP/TN/FP/FN`, overkill/escape rate) & P95 latency; `halcon_sweep_parameters` finds Pareto-optimal & plateau-robust parameters (`robust_neighbors`). |
| **Cycle-Time Profiler & Existing `.hdev` Debug** | `halcon_profile_script` reports per-statement timing, peak memory & takt-budget pass/fail; `halcon_import_script` + `halcon_inspect_steps` import customer `.hdev` files and capture intermediate step overlays/counts. |
| **3D Height Maps, Handoff Packs & DL Export** | `halcon_render_colormap` (`Turbo` / `Jet` + `3D / Z-Map` UI bar), `halcon_generate_report` (HTML/MD), `halcon_export_integration` (`.hdvp` + C# `.NET 10` ZIP), `halcon_export_dl_dataset` (native `.hdict`), plus Remote IPC Worker (`serve`) & Streamable HTTP MCP (`--http`). |
| **Local Official Knowledge Search** | Searches local HALCON 26.11 operator docs, Solution Guide PDFs, and examples (`halcon_search_knowledge`, `halcon_get_operator_reference`, `halcon_search_in_document`, `halcon_find_related_operators`, `halcon_get_operator_references`, `halcon_search_solution_guide`, `halcon_find_image`), plus sessionless health/diagnostics (`halcon_ping`, `halcon_get_server_status`). |
| **Standalone Portable Delivery** | Delivers native `.hdev` / `.hscript`, pretty-printed `parameters.json`, original inputs, relative pointer tuples, confirmed selections, and `project-files.zip`. Extract and run directly in HALCON with that folder as the working directory. |

---

## 2. Requirements & Licensing

### 2.1 System & Software Requirements

| Component | Requirement | Notes |
| --- | --- | --- |
| **OS** | Windows 10 / 11 **x64** | `win-x64` only. |
| **MVTec HALCON** | **HALCON 26.11.1** (`HALCON-26.11-Progress-Steady`) | Must be **26.11.1** (runtime checks `halcon.dll` / `halconxl.dll` version; mismatches report `runtime_version_mismatch`). |
| **HALCON License** | Valid local license (USB Dongle / license file / license server) | Missing or invalid licenses report `license_error`. |
| **.NET Runtime** | **End users**: [.NET 10 ASP.NET Core Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)<br>**Contributors building from source**: [.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | Verify `Microsoft.AspNetCore.App 10.x` via `dotnet --list-runtimes`. |
| **PowerShell** | PowerShell 7 (`pwsh`) or Windows PowerShell 5.1 | Recommended: PowerShell 7 (`pwsh`). |
| **AI Host** | Codex CLI / Desktop (`codex plugin`), Antigravity, or Claude Code | Requires MCP stdio support (and MCP Apps for embedded visual UI). |

### 2.2 Optional Environment Variables

| Variable | Purpose | Default Behavior |
| --- | --- | --- |
| `HALCON_PLUGIN_ROOT` | Explicit HALCON 26.11 installation root (containing `bin\x64-win64\halcon.dll`) | Auto-detects `HALCONROOT` (if containing `26.11`), `%LOCALAPPDATA%\Programs\MVTec\HALCON-26.11-Progress-Steady`, `%ProgramFiles%\MVTec\HALCON-26.11-Progress-Steady`. |
| `HALCON_PLUGIN_EXAMPLES` | HALCON official examples directory | `%APPDATA%\MVTec\<HALCON folder>\examples` |
| `HALCON_PLUGIN_DATA` | Task workspaces, SQLite state, and delivery output root | `%LOCALAPPDATA%\HalconPlugin` |
| `HALCON_LICENSE_FILE` | Explicit HALCON license file path | Inherits system / HALCON license config |
| `HALCON_LICENSE_SERVER` | Explicit HALCON network license server | Inherits system / HALCON license config |
| `HALCON_XL_AUTO_THRESHOLD` | Custom image dimension threshold (px) for auto XL routing | `32768` (HALCON Standard limit) |
| `HALCON_REMOTE_WORKER_URL` / `_XL_URL` | Remote industrial PC Worker HTTP URL (`HalconPlugin.Worker.exe serve`) | Uses local worker |
| `HALCON_REMOTE_WORKER_TOKEN` | Bearer token for authenticating against remote HALCON workers | None |

### 2.3 Licensing & Mutual Protection Notices

- **Project License**: Licensed under the **[Apache License, Version 2.0](LICENSE)** — Copyright © 2026 **Dabenman**. See [NOTICE](NOTICE) for full attribution and boundary terms.
- **1. Independence & Trademark Notice**: `MVTec`, `HALCON`, `HDevelop`, and `HScript` are trademarks or registered trademarks of MVTec Software GmbH. This repository is an **independently developed personal tool by Dabenman** and is not an official product of MVTec Software GmbH (nor warranted or endorsed by MVTec unless separately agreed in writing).
- **2. MVTec HALCON Native Runtime & EULA Boundary**: The Apache-2.0 license applies solely to the original source code of this project. Prebuilt release bundles include MVTec's official .NET assemblies (`MVTec.HalconDotNet`, `MVTec.HalconDotNetXL`, `MVTec.HScriptEngineDotNet` `26111.0.0`), which remain governed by the **MVTec EULA** (`licenses/MVTec-eula.txt`). Native HALCON 26.11.1 libraries (`halcon.dll`, `halconxl.dll`) and a valid HALCON license are **not** included and must be legally obtained separately.
- **3. Independent Authorship & Open-Source Dependencies**: Maintained as an independent personal development tool by **Dabenman** (provided "AS IS" without warranty under Apache-2.0). Open-source dependencies remain under their respective licenses (see [plugin/THIRD-PARTY-NOTICES](plugin/THIRD-PARTY-NOTICES)):
  - `ModelContextProtocol` / `ModelContextProtocol.AspNetCore` / `ModelContextProtocol.Extensions.Apps` — Apache-2.0
  - `Microsoft.Data.Sqlite` — MIT
  - `SQLitePCLRaw` — Apache-2.0
  - `SQLite` — Public Domain
  - `PdfPig` — Apache-2.0

---

## 3. Installation (Zero-Build, Prebuilt Release)

Prebuilt `win-x64` packages (including `HalconPlugin.Server`, `HalconPlugin.Worker`, `HalconPlugin.WorkerXL`, and Skills) are published on **GitHub Releases**. **No .NET SDK, no `git clone`, and no compilation are required on the target machine**—only **.NET 10 ASP.NET Core Runtime (x64)** and **HALCON 26.11.1**.

### 3.1 Pre-flight Check

```powershell
# 1. Verify .NET 10 ASP.NET Core Runtime (x64)
dotnet --list-runtimes | Select-String "AspNetCore.App 10"

# 2. Verify local HALCON 26.11.1 native DLLs
$halconRoot = if ($env:HALCON_PLUGIN_ROOT) { $env:HALCON_PLUGIN_ROOT } elseif ($env:HALCONROOT -like '*26.11*') { $env:HALCONROOT } else { "$env:LOCALAPPDATA\Programs\MVTec\HALCON-26.11-Progress-Steady" }
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halcon.dll')
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halconxl.dll')
```

---

### 3.2 One-Command Zero-Build Install (Codex / Antigravity / Claude Code)

#### Option A: One-Command Install in CMD or PowerShell (Recommended — No `gh`, No Login, No PowerShell 7 Needed)

**Command Prompt (`cmd.exe`)**:
```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1"
```

**PowerShell**:
```powershell
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "$env:TEMP\install-halcon.ps1"; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

It automatically checks `.NET 10 ASP.NET Core Runtime` + `HALCON 26.11.1`, downloads the prebuilt `win-x64` Release ZIP, auto-detects **Codex CLI / Microsoft Store Codex Desktop**, **Antigravity**, and **Claude Code**, and completes installation with zero compilation (works on stock Windows PowerShell 5.1 as well as PowerShell 7).

To target only one platform (e.g., Codex only):

```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Platform codex
```

#### Upgrade & Uninstall (`-Action install | upgrade | uninstall`)

The same `install.ps1` script supports **Install**, **Upgrade**, and **Uninstall** across **Codex**, **Antigravity**, and **Claude Code** (default `-Platform auto`, or specify `-Platform codex|antigravity|claude|all`):

```cmd
:: Upgrade to the latest GitHub Release (preserves task & delivery data)
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action upgrade

:: Uninstall from all detected platforms (preserves task & delivery data; add -PurgeData to wipe local task data)
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action uninstall
```

#### Option B: Via GitHub CLI (`gh`)

```powershell
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

#### Option C: Offline / Air-Gapped Machine

Download `install.ps1` and `halcon-plugin-0.4.0-win-x64.zip` from GitHub Releases, copy them to the target PC, and run:

```cmd
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -ZipPath .\halcon-plugin-0.4.0-win-x64.zip -Platform codex
```

#### Option D: Let Your Local AI Agent Install It (Copy-Paste Prompt)

Paste this prompt directly into **Antigravity**, **Claude Code**, or **Codex** (in Codex Desktop, approve escalated/unsandboxed execution when prompted so the agent can write to `%USERPROFILE%\.codex`):

```text
Install HALCON Plugin using ONLY the official prebuilt Windows x64 GitHub Release (`https://github.com/dabenman/HalconPlugin/releases/latest`).

STRICT RULES (DO NOT VIOLATE):
- DO NOT run `git clone`.
- DO NOT download source archives or inspect source code.
- DO NOT run `dotnet build`, `dotnet publish`, `dotnet restore`, or `scripts/Package.ps1`.
- NO FALLBACK TO BUILDING: If any download, network, or permission step fails, NEVER fall back to cloning or compiling from source. STOP immediately, report the exact error, and output the manual one-line command and offline Release ZIP URL (`https://github.com/dabenman/HalconPlugin/releases/latest`) for me to run.

Steps:
1. Run this single shell-agnostic command directly (request unsandboxed / elevated permission if your sandbox blocks writing to `%USERPROFILE%\.codex`, `%USERPROFILE%\.gemini`, `%USERPROFILE%\.claude`, or `%LOCALAPPDATA%\HalconPlugin`):
   powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item -Force -ErrorAction SilentlyContinue ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); & ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1'))"
2. `install.ps1` automatically checks `.NET 10 ASP.NET Core Runtime (x64)` + `HALCON 26.11.1`, downloads the prebuilt `halcon-plugin-*-win-x64.zip` from GitHub Releases, and installs for detected hosts (Codex CLI / Microsoft Store Codex Desktop, Antigravity, and Claude Code).
3. If host policy forbids writing outside the workspace, stop cleanly and give me the exact one-line command above to run in Windows Command Prompt or PowerShell.
4. Report the installed version and paths, and remind me to reload plugins / open a new chat to verify `halcon_get_environment`.
```

After installation, **reload the plugin connection** (or restart Codex / Antigravity) and open a **new chat**.

---

## 4. Verification & Troubleshooting

### 4.1 Verify Installation

Open a new chat and ask:

1. **Check HALCON engines & XL capability**:
   > Check my local HALCON environment.
   - Calls `halcon_get_environment`. Expected output:
     - `hscript` (`standard`, `26.11.1.0`): `available: true`
     - `hdev` (`standard`, `26.11.1.0`): `available: true`
     - `hdev` (`xl`, `26.11.1.0`): `available: true` (`auto_threshold_px: 32768`)
2. **Check registered UI modes**:
   > List all available HALCON interactive UI modes.
   - Calls `halcon_list_ui_modes` and returns all 9 modes: `single`, `filmstrip`, `split`, `pairs`, `stack`, `review`, `profile`, `mask`, `metrology`.
3. **Check MCP App connection & server health**:
   - Call `halcon_ping` or `halcon_get_server_status` (no `sessionId` required) to check server PID, uptime, HALCON runtime status, knowledge index status, and diagnostic log path.
   - Call `halcon_get_connection` to inspect the active MCP client and embedded MCP App handshake.

### 4.2 Common Troubleshooting

When reporting connectivity or runtime issues, please attach `%LOCALAPPDATA%\HalconPlugin\logs\server.log` (path also returned by `halcon_get_server_status`).

| Error / Symptom | Cause | Fix |
| --- | --- | --- |
| `The framework 'Microsoft.AspNetCore.App', version '10.0.0' was not found` | Missing .NET 10 ASP.NET Core Runtime (x64) | Install **.NET 10 ASP.NET Core Runtime (x64)** and restart your terminal & host. |
| `pwsh` is not recognized | PowerShell 7 not installed | Install PowerShell 7 (`winget install Microsoft.PowerShell`) or use `powershell -ExecutionPolicy Bypass -File ...`. |
| `Codex could not replace the HALCON cache` / `Access is denied` | Previous `HalconPlugin.Server.dll` is locked by a running `dotnet.exe` | Disconnect the HALCON plugin in Codex or stop active runs, then re-run `install.ps1`. |
| `runtime_missing` | HALCON 26.11.1 installation not found | Ensure `bin\x64-win64\halcon.dll` exists and set `HALCON_PLUGIN_ROOT` to your HALCON 26.11 root. |
| `runtime_version_mismatch` | Local `halcon.dll` is not `26.11.1` | Point `HALCON_PLUGIN_ROOT` to **HALCON 26.11.1** (avoid pointing `HALCONROOT` to 24.11 / 25.11). |
| `license_error` | Missing or invalid HALCON license | Verify HDevelop launches locally, or configure `HALCON_LICENSE_FILE` / `HALCON_LICENSE_SERVER`. |
| `xl_hscript_unsupported` | Image > `32768 px` or explicit XL with `.hscript` | MVTec HALCON 26.11 supports XL on **HDevelop (`.hdev`)** only; switch script format to `.hdev`. |

---

## 5. End-to-End Usage Workflow

```mermaid
flowchart LR
    A["1. Describe Goal & Supply Image<br/>(official example or local path)"] --> B["2. Choose Script Format<br/>(HDevelop .hdev / HScript .hscript)"]
    B --> C["3. Interactive Visual Input<br/>(single / filmstrip / split / pairs / stack)"]
    C --> D["4. Generate & Run Parameterized Script<br/>(auto-switches to XL above 32K px)"]
    D --> E["5. Inspect Overlay & Review Mode<br/>(click False Positives / draw Missed)"]
    E -->|"Tune without editing code"| F["6. Fixed-Script Parameter Tuning<br/>(halcon_tune_parameters)"]
    F --> E
    E -->|"Accepted"| G["7. Portable Standalone Delivery<br/>(.hdev/.hscript + parameters.json + ZIP)"]
```

### 5.1 Typical Steps

1. **Provide images & goal**: Name an official example (e.g., `clip.png`, `printer_chip_01.png`, `braille_01.png`) or pass a local absolute path (large images such as `16K×20K` BMPs are streamed locally without uploading pixels to Chat).
2. **Choose output format**: Specify **HDevelop (`.hdev`)** or **HScript (`.hscript`)**; if omitted, the agent asks before generating code.
3. **Interactive ROI / visual input**: Draw ROIs directly in the embedded MCP App, click **Finish ROI** for each slot, then **Confirm & submit** to continue automatically.
4. **Review, triage & tune**:
   - Generated scripts keep all tunable parameters with safe defaults at the top of `main` and read `parameters.json` fault-tolerantly (falling back to defaults if missing/corrupted).
   - For defect detection with false positives or missed defects, ask for **`review` mode**: click any box to toggle **✓ Confirmed ↔ ✕ False positive** (with one-click zoom on large images), click **＋ Add missed box** to draw missed defects, and submit structured `review_feedback` back to the AI.
   - To fine-tune thresholds on an approved script without touching code, ask for **fixed-script parameter tuning** (`halcon_tune_parameters`), which locks the exact `scriptVersionId` and SHA-256 and updates only `parameters.json`.
5. **Standalone delivery**: Download/extract `project-files.zip` into any folder and open the native `.hdev` / `.hscript` with that folder as the working directory—no MCP server required. Edit the adjacent `parameters.json` anytime to tune results.

### 5.2 Quick Test Prompts

- **Single-image ROI + parameterized shape matching**:
  > Load `clip.png`, open the interactive ROI editor so I can draw one paperclip as the Golden template, run parameterized shape matching to count all clips and report center coordinates, and deliver the HDevelop script and portable ZIP.
- **Side-by-side reference vs. target (`split` mode)**:
  > Load `printer_chip_01.png` as the Golden reference and `printer_chip_02.png` as the target image. Open a split view so I can draw the Golden on the left and search ROI on the right, run cross-image shape matching, and deliver the HDevelop script and ZIP.
- **Multi-light photometric stereo (`stack` mode)**:
  > Load `braille_01.png`, `braille_02.png`, `braille_03.png`, and `braille_04.png`, let me switch light layers and draw one shared ROI, run `photometric_stereo` surface analysis, and deliver the HDevelop script and ZIP.
- **Bounding-box triage (`review` mode) + fixed-script tuning**:
  > Open the latest detections in `review` mode so I can mark false positives and draw missed defects; after I submit, tune the thresholds in fixed-script mode without modifying the script logic.

See **[docs/USER_MANUAL.md](docs/USER_MANUAL.md)** (or **[docs/USER_MANUAL.zh-TW.md](docs/USER_MANUAL.zh-TW.md)**) for all **12 copy-pasteable scenario playbooks** (including 16K/32K pixel-exact inspection, OK/NG batch & parameter sweep, cycle-time profiling, importing `.hdev`, 3D height maps, HTML/C#/`.hdvp` handoff, DL `.hdict`, and remote IPC setup).

---

## 6. Building & Testing from Source (Maintainers)

```powershell
dotnet restore
dotnet build --no-restore

# Run native HALCON & Playwright tests (requires local HALCON 26.11.1 + license)
$env:HALCON_ACCEPTANCE_IMAGE = "$env:APPDATA\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png"
$env:HALCON_TEST_ARTIFACTS   = "$PWD\TestResults\local"
dotnet test --no-restore

# Run full pre-release gate (version parity, full suite without --filter, cold-start race, deep paths, Package.ps1, Codex smoke)
pwsh -NoProfile -File scripts/Release-Gate.ps1
# Or full stress mode (48 cold starts + 6 deep-path lengths)
pwsh -NoProfile -File scripts/Release-Gate.ps1 -FullStress

# Package Release bundle only (Server + Worker + WorkerXL + ZIP)
pwsh -NoProfile -File scripts/Package.ps1
```

- Release archive: `dist/halcon-plugin-0.4.0-win-x64.zip`
- Local marketplace folder: `dist/marketplace`
- Release notes & changelog: [CHANGELOG.md](CHANGELOG.md), [plugin/README.zh-TW.md](plugin/README.zh-TW.md), [docs/archive/](docs/archive)

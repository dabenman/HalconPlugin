# HALCON Plugin User Manual (Scenario Playbook)

**English** | [繁體中文](USER_MANUAL.zh-TW.md) | [Back to README](../README.md)

A practical, scenario-driven reference for **HALCON Plugin (`halcon-plugin`)** covering every interactive workbench mode, copy-pasteable prompts using official MVTec HALCON 26.11.1 example images, remote industrial-PC execution, and production delivery workflows.

---

## Table of Contents

- [1. Scenario Quick-Lookup](#1-scenario-quick-lookup)
- [2. Interactive Workbench Guide](#2-interactive-workbench-guide)
- [3. 12 End-to-End Scenario Playbooks](#3-12-end-to-end-scenario-playbooks)
  - [Scenario 1: Single-Image ROI & Parameterized Shape Matching](#scenario-1-single-image-roi--parameterized-shape-matching)
  - [Scenario 2: Large Images / XL (>4K / 16K / 32K+) & 1:1 Pixel-Exact Inspection](#scenario-2-large-images--xl-4k--16k--32k--11-pixel-exact-inspection)
  - [Scenario 3: Multi-Image Independent Annotation (`filmstrip`)](#scenario-3-multi-image-independent-annotation-filmstrip)
  - [Scenario 4: Side-by-Side Golden Reference vs. Target (`split`)](#scenario-4-side-by-side-golden-reference-vs-target-split)
  - [Scenario 5: Cross-View Corresponding Feature Point Pairs (`pairs`)](#scenario-5-cross-view-corresponding-feature-point-pairs-pairs)
  - [Scenario 6: Multi-Light / Multi-Exposure Layer Stack (`stack`)](#scenario-6-multi-light--multi-exposure-layer-stack-stack)
  - [Scenario 7: Detection Bounding-Box Review (`review`) & Fixed-Script Tuning](#scenario-7-detection-bounding-box-review-review--fixed-script-tuning)
  - [Scenario 8: OK / NG Batch Dataset Evaluation & Parameter Grid Sweep](#scenario-8-ok--ng-batch-dataset-evaluation--parameter-grid-sweep)
  - [Scenario 9: Cycle-Time & Takt-Budget Profiling (`halcon_profile_script`)](#scenario-9-cycle-time--takt-budget-profiling-halcon_profile_script)
  - [Scenario 10: Importing & Debugging Existing `.hdev` / `.hscript` Projects](#scenario-10-importing--debugging-existing-hdev--hscript-projects)
  - [Scenario 11: Line Profile, Include/Exclude Masks, Metrology & 3D Height Map Colormaps](#scenario-11-line-profile-includeexclude-masks-metrology--3d-height-map-colormaps)
  - [Scenario 12: Production Handoff — Acceptance Reports, `.hdvp` / C# Integration & DL `.hdict`](#scenario-12-production-handoff--acceptance-reports-hdvp--c-integration--dl-hdict)
- [4. Advanced Deployment Modes](#4-advanced-deployment-modes)
- [5. Complete MCP Tool Reference](#5-complete-mcp-tool-reference)

---

## 1. Scenario Quick-Lookup

| What are you trying to do? | Auto-Selected UI Mode | Key MCP Tools | Section |
| :--- | :--- | :--- | :---: |
| Teach a single-image ROI and deliver a standalone script | `single` | `halcon_request_interaction`, `halcon_save_script`, `halcon_present_result` | [Scenario 1](#scenario-1-single-image-roi--parameterized-shape-matching) |
| Inspect tiny defects on 16K/32K+ images down to individual pixels | `single` / `review` + `HD 1:1` | `halcon_crop_patch`, `halcon_ui_pixel`, `WorkerXL` | [Scenario 2](#scenario-2-large-images--xl-4k--16k--32k--11-pixel-exact-inspection) |
| Annotate separate defects/ROIs across multiple images | `filmstrip` | `halcon_request_interaction` | [Scenario 3](#scenario-3-multi-image-independent-annotation-filmstrip) |
| Compare Reference/Golden (left) vs. Target (right) | `split` | `halcon_request_interaction` (`roiPurposeImageIds`) | [Scenario 4](#scenario-4-side-by-side-golden-reference-vs-target-split) |
| Pick homologous point pairs for stitching / stereo | `pairs` | `halcon_request_interaction` (`minPairs`) | [Scenario 5](#scenario-5-cross-view-corresponding-feature-point-pairs-pairs) |
| Share one ROI across aligned multi-light / HDR layers | `stack` | `halcon_request_interaction` (`sharedRoi=true`) | [Scenario 6](#scenario-6-multi-light--multi-exposure-layer-stack-stack) |
| Mark false positives / missed defects and tune without editing code | `review` | `halcon_tune_parameters` | [Scenario 7](#scenario-7-detection-bounding-box-review-review--fixed-script-tuning) |
| Validate a folder of OK/NG images & sweep parameter plateaus | `review` (on worst cases) | `halcon_run_batch`, `halcon_sweep_parameters` | [Scenario 8](#scenario-8-ok--ng-batch-dataset-evaluation--parameter-grid-sweep) |
| Find operator bottlenecks against a cycle-time budget | — | `halcon_profile_script` | [Scenario 9](#scenario-9-cycle-time--takt-budget-profiling-halcon_profile_script) |
| Debug a customer's existing `.hdev` & inspect intermediate variables | — | `halcon_import_script`, `halcon_inspect_steps` | [Scenario 10](#scenario-10-importing--debugging-existing-hdev--hscript-projects) |
| Measure gray cross-sections, masks, calipers, or 3D Z-maps | `profile` / `mask` / `metrology` + `3D / Z-Map` | `halcon_line_profile`, `halcon_render_colormap` | [Scenario 11](#scenario-11-line-profile-includeexclude-masks-metrology--3d-height-map-colormaps) |
| Deliver customer HTML/MD reports, C# `.hdvp`, or HALCON DL `.hdict` | — | `halcon_generate_report`, `halcon_export_integration`, `halcon_export_dl_dataset` | [Scenario 12](#scenario-12-production-handoff--acceptance-reports-hdvp--c-integration--dl-hdict) |

---

## 2. Interactive Workbench Guide

### 2.1 Pixel-Exact Rendering & Multi-Channel Pixel Readout

1. **Zero-Interpolation Rendering (`image-rendering: pixelated`)**: Pixels are drawn with crisp nearest-neighbor scaling so individual sensor pixels are never blurred by browser bilinear smoothing.
2. **On-Demand 1:1 Deep-Zoom (`HD 1:1`)**: Large images (4K / 16K / 32K+) open instantly with a lightweight preview; as soon as you zoom past the preview ratio, the server crops **only the visible viewport** at native `1:1` resolution (`#hdTile`) and lights up the green **`HD 1:1`** badge—no need to push the entire huge image into browser RAM.
3. **Zoom up to `6400%` + Pixel Grid**: Zoom via mouse wheel or dropdown (`800%`, `1600%`, `3200%`, up to `6400%`). At **`>= 800%`**, an automatic `1×1` SVG pixel grid (`#pixelGrid`) overlays pixel boundaries.
4. **Live Bottom-Right Coordinate & Channel Readout**: Moving the pointer displays integer `(row, col)` alongside exact channel values:
   - 8-bit grayscale: `row 1012 · col 1008 · G 255`
   - 8-bit RGB: `row 20 · col 30 · R 12 G 134 B 245`
   - 16-bit / float height maps & multi-channel images: fetched via native HALCON `pixel_patch` (`ch1`, `ch2`, …).

### 2.2 All 9 Extensible Interactive UI Modes

| Mode ID | Name | Purpose |
| :--- | :--- | :--- |
| `single` | Single Canvas Editor | Single-image ROI annotation (point, line, polygon, rectangle, rotated rectangle) |
| `filmstrip` | Multi-Image Filmstrip | Per-image annotation across 2+ independent images with completion badges |
| `split` | Reference vs. Target Split View | Pinned Reference (left) + Target (right), synchronized zoom/pan, per-slot auto-focus |
| `pairs` | Corresponding Point Pairs | Alternating `P1 ↔ P1'`, `P2 ↔ P2'` point correspondence across two views |
| `stack` | Multi-Light / Exposure Stack | Aligned layer switcher + blend slider; one shared ROI applies to the whole stack |
| `review` | Detection Box Review & Triage | Click boxes to toggle **✓ Confirmed ↔ ✕ False Positive**, one-click zoom, draw missed boxes |
| `profile` | Gray-Value Line Profile | Draw a line for a live 1D intensity chart (`Min / Max / Mean / Std / SNR`) |
| `mask` | Pixel Brush Mask & Exclude Zone | Draw Include vs. Exclude (`don't care` / glare / border) polygon/rect masks |
| `metrology` | Metrology Caliper | Define edge/width/distance calipers and physical calibration ROIs |

### 2.3 Bilingual UI & Host Notes

- **Auto Bilingual UI**: Defaults to English; automatically switches to Traditional Chinese (`繁中`) on Chinese prompts, with an `EN / 繁中` header toggle.
- **Claude Code Desktop Fallback**: When Claude Code Desktop restricts embedded widget `tools/call` callbacks on local stdio MCP servers, the widget automatically shows **Open editor in browser** + the clickable `browser_url`. Complete and submit in the browser, then ask Claude to continue.

---

## 3. 12 End-to-End Scenario Playbooks

> [!TIP]
> Start a **fresh chat** per scenario and paste the prompt directly. All sample filenames exist in **MVTec HALCON 26.11.1**.

---

### Scenario 1: Single-Image ROI & Parameterized Shape Matching

```text
Please load the official example image clip.png and open the interactive ROI editor so I can draw one paperclip as the Golden template ROI. Then create and run a parameterized HDevelop shape matching script (declaring tunable defaults at the top and fault-tolerantly reading parameters.json) to count all clips and report center coordinates, show the overlay, and deliver the HDevelop script and portable ZIP.
```

---

### Scenario 2: Large Images / XL (>4K / 16K / 32K+) & 1:1 Pixel-Exact Inspection

```text
Please load the official example image largebw1.tif and open the interactive workbench so I can zoom above 800% to verify the green HD 1:1 badge, crisp pixel-grid edges, and live pixel gray readout in the bottom-right corner. Also call halcon_crop_patch on (row 400~800, col 400~800) to show a 1:1 native patch and its min/max/mean/std gray statistics.
```
- **Notes**: Any image exceeding `32768 px` (or overflowing Standard coordinates in `.hdev`) automatically routes to `HalconPlugin.WorkerXL` when `variant="auto"`.

---

### Scenario 3: Multi-Image Independent Annotation (`filmstrip`)

```text
Please load blister_01.png, blister_02.png, and blister_03.png and open a multi-image interactive workbench so I can annotate inspection/defect ROIs independently on each image. Compute gray-level statistics and cross-image differences for the selected ROIs, and deliver the HDevelop script and portable ZIP.
```

---

### Scenario 4: Side-by-Side Golden Reference vs. Target (`split`)

```text
Please load printer_chip_01.png as the Golden reference and printer_chip_02.png as the target image. Open a split comparison view so I can draw the Golden template on the left and the Search ROI on the right, run cross-image shape matching to measure offset and score, and deliver the HDevelop script and ZIP.
```

---

### Scenario 5: Cross-View Corresponding Feature Point Pairs (`pairs`)

```text
Please load the official mosaic example images pcb_01.png and pcb_02.png, and open an interactive view so I can pick at least 3 corresponding feature point pairs across the left and right images. Then compute the projective alignment between the two views, show the overlay preview, and deliver the HDevelop script and portable ZIP.
```

---

### Scenario 6: Multi-Light / Multi-Exposure Layer Stack (`stack`)

```text
Please load braille_01.png, braille_02.png, braille_03.png, and braille_04.png (four directional light images) into an aligned layer stack view so I can toggle light layers, adjust blending, and draw one shared ROI over the Braille region. Run photometric_stereo surface analysis inside that ROI, show the overlay, and deliver the HDevelop script and portable ZIP.
```

---

### Scenario 7: Detection Bounding-Box Review (`review`) & Fixed-Script Tuning

```text
Please write and run a parameterized HDevelop dark-object threshold script on clip.png (with top-of-script defaults and parameters.json fallback). Then open the detections in review mode so I can mark false positives and draw any missed boxes. Once I submit, do NOT edit the script source—use halcon_tune_parameters (fixed-script mode) to adjust parameters based on my feedback, rerun, and deliver the final ZIP.
```

---

### Scenario 8: OK / NG Batch Dataset Evaluation & Parameter Grid Sweep

```text
Please load blister_reference.png (expected ok), blister_01.png (expected ok), blister_02.png (expected ng), and blister_03.png (expected ng). Write a parameterized HDevelop defect/missing-pill inspection script using threshold and min_area from parameters.json.

Then do two things:
1. Run halcon_run_batch across all 4 images and report the Confusion Matrix (TP/TN/FP/FN, overkill rate, escape rate, and avg/P95/max latency).
2. Without editing script source, run halcon_sweep_parameters over threshold and min_area to list the Pareto frontier and highest robust_neighbors plateau candidate, and open review mode on any worst-case images.
```

---

### Scenario 9: Cycle-Time & Takt-Budget Profiling (`halcon_profile_script`)

```text
Load clip.png and run a parameterized HDevelop script that segments dark objects and computes shape features. Then run halcon_profile_script with taktBudgetMs=150 to report per-statement elapsed_ms, share_pct, peak_memory_mb, whether it meets the 150ms takt budget, and concrete HALCON optimization hints.
```

---

### Scenario 10: Importing & Debugging Existing `.hdev` / `.hscript` Projects

```text
Call halcon_import_script to import this existing script:
%APPDATA%\MVTec\HALCON-26.11-Progress-Steady\examples\hdevelop\Applications\Completeness-Check\ball.hdev
Report its line count, detected dependencies, and any missing files.

Next, create a multi-step HDevelop script on clip.png (threshold -> connection -> select_shape) and call halcon_inspect_steps to capture intermediate iconic object counts and overlay previews for each stage.
```

---

### Scenario 11: Line Profile, Include/Exclude Masks, Metrology & 3D Height Map Colormaps

- **11A. Gray-Value Line Profile (`profile`)**:
  ```text
  Load printer_chip_01.png and open profile mode so I can draw a cross-section line across a component and background to inspect the live gray curve and SNR, then recommend optimal threshold parameters.
  ```
- **11B. Include / Exclude Mask (`mask`)**:
  ```text
  Load printer_chip_01.png and open mask mode so I can draw an inspection region and an Exclude (glare/ignore) mask, then subtract the Exclude zone via difference in HDevelop before segmentation.
  ```
- **11C. Metrology Caliper (`metrology`)**:
  ```text
  Load clip.png and open metrology mode so I can place a caliper line across a paperclip width, then measure edge distance in pixels using HALCON metrology operators and deliver the HDevelop script.
  ```
- **11D. 3D Height Map Colormap (`3D / Z-Map`)**:
  ```text
  Load the official 3D height map mreut_dgm_2.0.tif, render both turbo and jet previews via halcon_render_colormap with actual_min_z and actual_max_z, and open the workbench so I can adjust Z Min/Max and colormap interactively.
  ```

---

### Scenario 12: Production Handoff — Acceptance Reports, `.hdvp` / C# Integration & DL `.hdict`

- **12A. Report + C# `.NET 10` + `.hdvp` Bundle** (follow-up after any completed run):
  ```text
  This result is accepted. Please finalize the customer handoff package:
  1. Generate both HTML (with embedded overlays & metrics) and Markdown acceptance reports via halcon_generate_report.
  2. Package an inspect_frame.hdvp module plus a compilable C# (.NET 10 HDevEngine) integration ZIP via halcon_export_integration.
  ```
- **12B. Native HALCON Deep Learning `.hdict` Export**:
  ```text
  Load blister_01.png and blister_02.png, open filmstrip mode so I can box defects on each image, and export a native HALCON Deep Learning dataset (taskType="object_detection", outputName="blister_dl.hdict") and portable ZIP via halcon_export_dl_dataset.
  ```

---

## 4. Advanced Deployment Modes

### 4.1 Remote Industrial PC Worker (`serve` Mode)

Run HALCON execution on a licensed remote IPC / GPU workstation while developing from an unlicensed laptop:

> [!IMPORTANT]
> When exposing `HalconPlugin.Worker.exe serve` beyond `127.0.0.1` (e.g., `--listen http://0.0.0.0:5876/`), always set a strong `--token` and restrict access to a trusted private LAN, VPN, or SSH tunnel (`ssh -L 5876:127.0.0.1:5876 ipc`). Never expose the worker port directly to untrusted public networks.

1. **On the licensed remote IPC**:
   ```powershell
   .\HalconPlugin.Worker.exe serve --listen http://0.0.0.0:5876/ --token your-secret-token
   # Optional XL worker (>32768px HDevelop):
   .\HalconPlugin.WorkerXL.exe serve --listen http://0.0.0.0:5877/ --token your-secret-token
   ```
2. **On the client machine** (optionally over `ssh -L 5876:127.0.0.1:5876 ipc`):
   ```powershell
   $env:HALCON_REMOTE_WORKER_URL = "http://127.0.0.1:5876"
   $env:HALCON_REMOTE_WORKER_XL_URL = "http://127.0.0.1:5877"
   $env:HALCON_REMOTE_WORKER_TOKEN = "your-secret-token"
   ```
3. Verify `remote_worker.active = true` via `halcon_get_environment`.

### 4.2 Local Streamable HTTP MCP Mode

Launch the MCP server over Streamable HTTP instead of stdio:

```powershell
dotnet "C:\Users\<User>\AppData\Local\HalconPlugin\claude-plugin\server\win-x64\HalconPlugin.Server.dll" --http --port 5875
```

Endpoint URL: `http://127.0.0.1:5875/mcp`.

---

## 5. Complete MCP Tool Reference

| Category | Tool Name | Purpose |
| :--- | :--- | :--- |
| **Environment & Knowledge** | `halcon_ping` / `halcon_get_server_status` | Sessionless health checks returning PID, uptime, knowledge index & HALCON runtime status, last success/error, and `server.log` path |
| | `halcon_get_environment` | Probe local Standard & XL engines, license status, architecture, and remote worker status |
| | `halcon_get_connection` | Report connected MCP client capabilities and MCP App host handshake |
| | `halcon_search_knowledge` / `halcon_read_knowledge` | Search (with exact operator & `.NET` PascalCase ranking + `operatorName`/`sourceType` filters) and paginated read (1–240 lines, `has_more`/`next_offset`) |
| | `halcon_get_operator_reference` / `halcon_search_in_document` | Fetch structured operator sections (`signature`, `parameters`, etc.) or single parameter block; search keywords with context inside a doc |
| | `halcon_find_related_operators` / `halcon_find_related_examples` | Extract deduplicated predecessors/successors/alternatives/see_also operators and official examples |
| | `halcon_get_operator_references` / `halcon_search_solution_guide` | Retrieve citations (official HALCON references vs. curated academic literature) and full-text search local Solution Guide PDFs |
| | `halcon_find_image` | Resolve exact image filenames inside HALCON official example images |
| **Sessions & Pixels** | `halcon_create_session` / `halcon_get_session` / `halcon_close_session` | Create, inspect, and close task workspaces (`preview` / `local_only`) |
| | `halcon_get_task` / `halcon_remember_task` / `halcon_clean_workspace` | Read/update task memory and clean temporary workspace artifacts |
| | `halcon_import_image` / `halcon_import_file` | Stream original images/models locally (auto-flags `>32768 px` for XL) |
| | `halcon_view_image` / `halcon_crop_patch` | View downscaled preview or extract 1:1 native patches + gray stats |
| | `halcon_line_profile` / `halcon_render_colormap` | Compute 1D gray-value profile & SNR; render Turbo / Jet / Gray height-map colormaps |
| **Interactive UI** | `halcon_list_ui_modes` | List all 9 registered interactive UI modes and usage rules |
| | `halcon_request_interaction` / `halcon_get_interaction` / `halcon_reopen_interaction` | Open, read, or reopen interactive Workbench workflows |
| | `halcon_open_workbench` / `halcon_open_chat_attachment` | Open the Workbench viewer or host-provided chat image attachments |
| | `halcon_ask_question` / `halcon_propose_roi` | Native MCP elicitation choice cards; save AI-proposed draft ROIs |
| **Authoring & Execution** | `halcon_choose_script_format` / `halcon_get_template` | Select `.hdev`/`.hscript` format; read `matching`, `stats`, `probe`, `parameterized` templates |
| | `halcon_save_script` / `halcon_read_script` | Save versioned scripts with `defaultParameters` or read saved source |
| | `halcon_import_script` | Import existing `.hdev`/`.hscript` files and scan `.hdvp` & asset dependencies |
| | `halcon_run_script` / `halcon_prepare_script` / `halcon_get_run` / `halcon_cancel_run` | Run, prepare bindings, poll, or cancel execution (`variant="auto"` routes XL) |
| | `halcon_tune_parameters` | Fixed-script tuning: rerun identical code with updated `parameters.json` |
| **Verification & Analysis** | `halcon_evaluate_run` | Check numeric criteria and 1-to-1 coordinate accuracy against reference JSON |
| | `halcon_run_batch` | Batch evaluate OK/NG images with Confusion Matrix, P95 latency, and worst cases |
| | `halcon_sweep_parameters` | Fixed-script grid sweep identifying Pareto frontier & `robust_neighbors` plateaus |
| | `halcon_profile_script` / `halcon_inspect_steps` | Per-statement cycle-time profiler + takt budget; intermediate variable counts & overlays |
| | `halcon_get_artifact` / `halcon_record_feedback` | Inspect artifacts and record human review notes |
| **Delivery & Export** | `halcon_present_result` / `halcon_deliver_script` / `halcon_export_project` | Present overlays in Chat and deliver standalone scripts + `parameters.json` + ZIP |
| | `halcon_generate_report` | Generate customer HTML (embedded overlays/tables) and Markdown acceptance reports |
| | `halcon_export_integration` | Package `.hdvp` procedure + compilable C# `.NET 10` integration project ZIP |
| | `halcon_export_dl_dataset` | Export native HALCON Deep Learning `.hdict` dataset + portable ZIP |
| **Internal UI Channels** | `halcon_ui_action`, `halcon_ui_preview`, `halcon_ui_crop`, `halcon_ui_pixel`, `halcon_ui_colormap`, `halcon_ui_line_profile`, `halcon_ui_upload`, `halcon_ui_import_attachment` | App-only callbacks powering the embedded MCP App Workbench |

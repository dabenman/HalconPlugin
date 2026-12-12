# Changelog

All notable changes to **HALCON Plugin (`halcon-plugin`)** are documented in this file.

## [0.4.0] - 2026-12-12

Customer-ready prebuilt release (`win-x64`) consolidating all P0–P2 workbench features, pixel-exact Deep-Zoom inspection, HAL-001~006 stability/knowledge upgrades, QA bug fixes, cross-shell zero-build installation, and automated release gating.

### Added
- **9 Extensible Interactive UI Modes (`halcon_list_ui_modes`)**: Added `profile` (1D gray cross-section & SNR via `halcon_line_profile`), `mask` (include/exclude masks), and `metrology` (caliper measurement) alongside `single`, `filmstrip`, `split`, `pairs`, `stack`, and `review`.
- **Pixel-Exact Deep-Zoom & Multi-Channel Readout**: Nearest-neighbor (`pixelated`) canvas rendering up to `6400%`, automatic `1×1` SVG pixel grid at `>= 800%`, on-demand `1:1` native crop tiles (`HD 1:1`, `halcon_crop_patch`), and live bottom-right `(row, col)` + per-channel values (`G`, `R G B`, `ch1..N`, supporting 8/16-bit/float/multi-channel).
- **Batch Evaluation, Sweep, Profiling & Debugging**:
  - `halcon_run_batch`: OK/NG dataset Confusion Matrix (`TP/TN/FP/FN`, overkill/escape rate) & P95 latency.
  - `halcon_sweep_parameters`: Multi-axis parameter grid search with Pareto frontier & plateau robustness (`robust_neighbors`).
  - `halcon_profile_script`: Statement-level timing, peak memory & takt-budget pass/fail check.
  - `halcon_import_script` & `halcon_inspect_steps`: Import existing `.hdev`/`.hscript` scripts, scan missing dependencies, and inspect intermediate iconic variable counts & overlays.
- **3D Colormaps, Customer Handoff & Remote/HTTP Execution**:
  - `halcon_render_colormap` (`Turbo` / `Jet` + Workbench `3D / Z-Map` bar).
  - `halcon_generate_report` (self-contained HTML + Markdown), `halcon_export_integration` (`.hdvp` + C# `.NET 10` ZIP), `halcon_export_dl_dataset` (native HALCON `.hdict`).
  - Remote IPC worker (`HalconPlugin.Worker.exe serve --token ...`) and Streamable HTTP MCP mode (`--http --port 5875`).
- **Stability, Diagnostics & Structured Knowledge (HAL-001 ~ HAL-006)**:
  - Sessionless health checks (`halcon_ping`, `halcon_get_server_status`), SQLite `busy_timeout`, rotating diagnostic logs (`%LOCALAPPDATA%\HalconPlugin\logs\server.log`), and engine-decoupled doc search.
  - Exact operator & `.NET` PascalCase knowledge ranking (`halcon_search_knowledge`), explicit pagination bounds (`count 1..240`), structured section/parameter docs (`halcon_get_operator_reference`, `halcon_search_in_document`), related operators/examples/citations (`halcon_find_related_operators`, `halcon_find_related_examples`, `halcon_get_operator_references`), and full-text local Solution Guide PDF search (`halcon_search_solution_guide`).
- **Release Gate & Bilingual Manuals**:
  - Added `scripts/Release-Gate.ps1` (`-FullStress` for 48 cold starts + 6 deep-path lengths + full un-filtered test suite + Release ZIP verification + live Codex verification).
  - Added scenario-driven [User Manual (EN)](docs/USER_MANUAL.md) and [使用手冊 (繁體中文)](docs/USER_MANUAL.zh-TW.md).

### Fixed
- **Cold-start workbench race**: Awaited Kestrel `ApplicationStarted` before workbench-opening MCP tool calls and added `workbench_unavailable` guard.
- **Empty-session image upload**: Allowed `halcon_request_interaction(operations=["image"])` to start uploads on empty sessions while preserving `image_required` for pure drawing and multi-image modes.
- **Unbounded embedded canvas shrink**: Added `layout-unbounded` handling when embedded hosts do not report `containerDimensions`.
- **Windows MAX_PATH on deep temp folders**: Shortened worker temp directories in `halcon_crop_patch` and `halcon_render_colormap`.
- **Slow-preview input guard & version parity**: Disabled ROI coordinate inputs until image preview readiness and unified version sourcing across server, workbench, and manifests.
- **Zero-build installer resilience**: Added `curl.exe --ssl-no-revoke` fallback for Release API metadata lookup, `HalconPlugin.WorkerXL` file-lock detection in `plugin/install.ps1`, and shell-agnostic Agent Install Prompts (`cmd.exe` / PowerShell / Git Bash).

## [0.3.7] - 2026-12-09 .. 2026-12-11
- Added automatic **HALCON 26.11.1 XL (`HalconPlugin.WorkerXL`)** routing for `> 32768 px` images and runtime coordinate limits.
- Added parameterized script generation (`parameters.json` fallback + `halcon_tune_parameters` fixed-script tuning).
- Added extensible 6-mode bilingual Workbench UI (`single`, `filmstrip`, `split`, `pairs`, `stack`, `review`) with edge clamping and `EN / 繁中` toggle.
- Added Apache-2.0 license with MVTec mutual protection clauses (`NOTICE`) and zero-build installer (`install.ps1`) supporting Codex, Antigravity, and Claude Code.

## [0.3.0] - [0.3.6]
- Initial native HScript & HDevelop dual-engine execution, interactive ROI drafts & assignments, portable standalone script + ZIP delivery, and embedded MCP App integration.

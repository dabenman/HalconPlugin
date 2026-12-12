# Windows 安裝快取占用修正

日期：2026-11-19；Codex CLI 0.170.0、PowerShell 7。

## 原因與證據

一般 PowerShell 與 agent 都可重現 `failed to back up plugin cache entry: Access is denied. (os error 5)`。快取目錄屬於目前使用者，其有效 ACL 允許 FullControl。Windows Restart Manager 回報 HALCON MCP Server 正在使用該快取內的檔案。

Codex 安裝器備份的範圍是整個 `plugins/cache/halcon-local/halcon-plugin`，包括既有版本，再把新快取啟用。執行中的 .NET 服務會使 Windows 拒絕這個重新命名動作。這也解釋了改用一般 PowerShell 仍然失敗。

參照：[Codex 插件安裝原始碼](https://github.com/openai/codex/blob/main/codex-rs/core-plugins/src/store.rs)、[Windows RmGetList](https://learn.microsoft.com/windows/win32/api/restartmanager/nf-restartmanager-rmgetlist)。實際行為另外由本機隔離測試重現。

## 安裝器修正

1. 比對套件內所有檔案。已安裝內容相同時直接完成，保留執行中的服務。
2. 對需要更新的整個快取查詢檔案占用者，涵蓋舊版本。
3. 以檔案占用關係、命令列、程序名稱與啟動時間確認程序身分，再停止對應的 HALCON MCP Server。
4. HALCON Worker 使用快取時先停止更新，讓演算法完成或由使用者取消。其他應用程式占用時回報具體程序。
5. 使用原本的 `codex plugin add` 更新，然後核對所有套件檔案的 hash。

資料仍位於原本的任務與交付目錄。更新成功後重新載入 HALCON 插件連線。

## 回歸驗證

執行 `python scripts/Test-Installer.py`，使用工作區內獨立的 CODEX_HOME、快取與 MCP 服務：

- 原始 `codex plugin add` 在快取中的服務執行時出現相同錯誤。
- 修正後的安裝器完成相同內容更新並核對檔案。
- 另一份位於快取外的服務持續執行。
- Worker 使用快取時拒絕更新，兩個 MCP Server 均持續執行。
- 再次安裝相同內容時成功，已啟動的新服務持續執行。

記錄：`TestResults/v0.2/installer-regression.json`。實際使用者快取與發行包的比對結果在 `dist/release-report.json`。

## 實際安裝結果

修正後已在使用者的真實快取完成 0.2.0 更新。安裝器辨識並停止占用檔案的 HALCON MCP Server，官方安裝命令回傳成功。全部 61 個套件檔案的 hash 與已安裝檔案一致。

真實 Codex 從已安裝快取讀回 Skill、36 個工具、App 資源及雙引擎；記錄在 `TestResults/v0.2/codex-installed-final/codex-installation.json`。再次執行原本的 `scripts/Install.ps1` 成功並略過內容相同的重裝，記錄在 `TestResults/v0.2/installation.log`。

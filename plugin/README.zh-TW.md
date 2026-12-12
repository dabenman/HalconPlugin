# HALCON Plugin v0.4.0

**HALCON Plugin (`halcon-plugin`)** 讓 AI（Codex、Antigravity、Claude Code）在對話中直接完成 MVTec HALCON 26.11 原生視覺演算法開發、互動式 ROI／偵測框審核、固定腳本調參，以及獨立可攜的 `.hdev` / `.hscript` 交付包。

## 系統需求

- Windows 10 / 11 **x64**
- [.NET 10 ASP.NET Core Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)
- 本機 **MVTec HALCON 26.11.1**（Standard 與 XL）及有效授權

## 免編譯一鍵安裝／升級（Windows CMD / PowerShell / Git Bash）

建議直接使用專案根目錄／Release 附帶的 [install.ps1](https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1)（支援 Codex、Antigravity、Claude Code 自動偵測與離線 `-ZipPath` 安裝）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -Action upgrade -Platform codex -ZipPath .\halcon-plugin-0.4.0-win-x64.zip
```

若要直接從本解壓包的手動目錄對 Codex 註冊：

```powershell
New-Item -ItemType Directory -Force .agents/plugins | Out-Null
'{"name":"halcon-local","plugins":[{"name":"halcon-plugin","source":{"source":"local","path":"./halcon-plugin"}}]}' |
    Set-Content .agents/plugins/marketplace.json -Encoding utf8
codex plugin marketplace add (Get-Location).Path
codex plugin add halcon-plugin@halcon-local
```

## 檢視狀態與回報問題

- 檢查環境：新開對話呼叫 `halcon_get_environment` 或 `halcon_get_server_status`
- 任務與交付資料預設保存在 `%LOCALAPPDATA%\HalconPlugin`（可用 `HALCON_PLUGIN_DATA` 覆寫）
- 診斷日誌路徑：`%LOCALAPPDATA%\HalconPlugin\logs\server.log`

## 完整文件

- [GitHub Repository & 安裝說明](https://github.com/dabenman/HalconPlugin)
- [完整使用手冊（12 大實戰情境 · 繁體中文）](https://github.com/dabenman/HalconPlugin/blob/main/docs/USER_MANUAL.zh-TW.md)
- [User Manual (12 Playbooks · English)](https://github.com/dabenman/HalconPlugin/blob/main/docs/USER_MANUAL.md)
- [版本變更紀錄 (CHANGELOG)](https://github.com/dabenman/HalconPlugin/blob/main/CHANGELOG.md)

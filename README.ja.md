# HALCON Plugin (`halcon-plugin`)

[English](README.md) | [繁體中文](README.zh-TW.md) | **日本語**

> **ドキュメント／使用マニュアル**：[User Manual (English)](docs/USER_MANUAL.md) · [完整使用手冊 (繁體中文)](docs/USER_MANUAL.zh-TW.md)

チャット主導で **MVTec HALCON 26.11** のネイティブ画像処理アルゴリズム開発、対話型 ROI・検出枠レビュー、スクリプト固定のパラメータ調整、およびポータブルなネイティブスクリプト納品を行うローカルプラグイン（**Codex** / **Antigravity** / **Claude Code** 対応）。

> **ローカル完結設計**：すべての画像デコード・演算・スクリプト実行は**ローカルのネイティブ HALCON 26.11.1 エンジン**上で動作します（元の高解像度画像をクラウドにアップロードする必要はありません）。納品された `.hdev` / `.hscript` と `project-files.zip` はプラグインなしで単独実行できます。

---

## 1. 主な用途と機能

| 機能 | 概要 |
| --- | --- |
| **ネイティブデュアルエンジン実行** | **HDevelop (`.hdev`)** および **HScript (`.hscript`)** に対応。`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` を同梱（実行時に NuGet 接続不要）。 |
| **HALCON XL 自動切替** | デフォルトは `variant="auto"`。`32768 px` を超える画像の読み込み／実行時、または HDevelop 実行中に Standard の座標上限に達した場合、独立した `HalconPlugin.WorkerXL`（`halconxl.dll` + `hdevenginecppxl.dll`）へ自動切替します。※MVTec HALCON 26.11 の XL は HDevelop のみ対応（`HScriptEngine` は Standard 限定）。 |
| **バイリンガル対話 UI（MCP Apps）** | デフォルト英語・中国語自動検出（繁体字中国語）に加え、右上の `EN / 繁中` で手動切替可能。点・線・多角形・矩形・回転矩形および画像境界への自動クランプに対応。 |
| **9 種類の拡張可能な対話 UI モード** | AI がタスクに応じて自動選択：`single`、`filmstrip`、`split`、`pairs`、`stack`、`review`、`profile`（輝度プロファイル・SNR）、`mask`（検査／除外マスク）、`metrology`（キャリパー計測）。 |
| **ピクセル等倍 Deep-Zoom＆チャンネル値表示** | 非補間（`pixelated`）描画で最大 `6400%`（`>=800%` でピクセルグリッド表示）、表示領域の `1:1` オンデマンド再描画（`HD 1:1`）、`halcon_crop_patch`、右下のリアルタイム座標＆チャンネル値表示（`G` / `R G B` / `ch1..N`）。 |
| **パラメータ化スクリプト＆固定調整** | 生成スクリプトの `main` 先頭に調整用パラメータと安全なデフォルト値を集約し、`parameters.json` をフォールトトレラントに読み込みます。ロジック確定後は `halcon_tune_parameters` により**コードを変更せずパラメータのみ再実行**可能。 |
| **OK/NG バッチ評価＆パラメータ掃引** | `halcon_run_batch` で混同行列（過検出／見逃し率）と P95 レイテンシを算出し、`halcon_sweep_parameters` で Pareto 最適かつ安定したプラトー領域（`robust_neighbors`）を探索。 |
| **処理時間プロファイラ＆既存 `.hdev` デバッグ** | `halcon_profile_script` でステートメント単位の処理時間・メモリ・タクト判定を可視化；`halcon_import_script` + `halcon_inspect_steps` で顧客の既存 `.hdev` を取り込み中間変数の結果を表示。 |
| **3D 高さマップ、納品パック＆DL 出力** | `halcon_render_colormap`（`Turbo` / `Jet`＋`3D / Z-Map` バー）、`halcon_generate_report`（HTML/MD 検収レポート）、`halcon_export_integration`（`.hdvp` + C# `.NET 10` 連携 ZIP）、`halcon_export_dl_dataset`（`.hdict` 出力）、リモート IPC Worker（`serve`）＆ Streamable HTTP MCP（`--http`）対応。 |
| **ローカル公式ドキュメント検索** | ローカルの HALCON 26.11 オペレータ解説、Solution Guide PDF、公式サンプルを検索（`halcon_search_knowledge` / `halcon_get_operator_reference` / `halcon_search_in_document` / `halcon_find_related_operators` / `halcon_get_operator_references` / `halcon_search_solution_guide` / `halcon_find_image`）、およびヘルスチェック（`halcon_ping` / `halcon_get_server_status`）に対応。 |
| **ポータブル単独実行パッケージ** | ネイティブ `.hdev` / `.hscript`、整形済み `parameters.json`、元画像・相対パス参照、確定 ROI、および `project-files.zip` を一括出力。解凍フォルダを作業ディレクトリとして HALCON 単体で実行可能です。 |

---

## 2. 動作環境とライセンス

### 2.1 システム要件

| 項目 | 要件 | 備考 |
| --- | --- | --- |
| **OS** | Windows 10 / 11 **x64** | `win-x64` 専用。 |
| **MVTec HALCON** | **HALCON 26.11.1**（`HALCON-26.11-Progress-Steady`） | **26.11.1** が必須（実行時に `halcon.dll` / `halconxl.dll` のバージョンを検証します）。 |
| **HALCON ライセンス** | 有効なローカルライセンス（USB ドングル／ライセンスファイル／ライセンスサーバ） | ライセンス不正時は `license_error` を返します。 |
| **.NET ランタイム** | **利用者（ビルド不要）**：[.NET 10 ASP.NET Core Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)<br>**ソースビルド開発者**：[.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | `dotnet --list-runtimes` で `Microsoft.AspNetCore.App 10.x` を確認してください。 |
| **PowerShell** | PowerShell 7（`pwsh`）または Windows PowerShell 5.1 | PowerShell 7 (`pwsh`) 推奨。 |
| **ホスト環境** | Codex CLI / Desktop（`codex plugin`）、Antigravity、または Claude Code | MCP stdio（および埋め込み UI 用 MCP Apps）対応が必要。 |

### 2.2 オプションの環境変数

| 環境変数 | 用途 | デフォルト |
| --- | --- | --- |
| `HALCON_PLUGIN_ROOT` | HALCON 26.11 インストールルート（`bin\x64-win64\halcon.dll` を含むフォルダ） | `HALCONROOT`（`26.11` を含む場合）、`%LOCALAPPDATA%\Programs\MVTec\HALCON-26.11-Progress-Steady`、`%ProgramFiles%\MVTec\HALCON-26.11-Progress-Steady` を自動検出。 |
| `HALCON_PLUGIN_EXAMPLES` | HALCON 公式サンプルディレクトリ | `%APPDATA%\MVTec\<HALCONフォルダ名>\examples` |
| `HALCON_PLUGIN_DATA` | タスク作業データ・SQLite・納品物保存先 | `%LOCALAPPDATA%\HalconPlugin` |
| `HALCON_LICENSE_FILE` | HALCON ライセンスファイルパス | システム／HALCON 標準設定を継承 |
| `HALCON_LICENSE_SERVER` | HALCON ネットワークライセンスサーバ | システム／HALCON 標準設定を継承 |
| `HALCON_XL_AUTO_THRESHOLD` | XL 自動切替の辺長しきい値（ピクセル） | `32768`（HALCON Standard 上限） |
| `HALCON_REMOTE_WORKER_URL` / `_XL_URL` | リモート IPC Worker の HTTP URL（`HalconPlugin.Worker.exe serve`） | ローカル Worker を使用 |
| `HALCON_REMOTE_WORKER_TOKEN` | リモート Worker 認証用 Bearer トークン | なし |

### 2.3 ライセンスおよび双方保護条項

- **プロジェクトライセンス**：本プロジェクトは **[Apache License 2.0](LICENSE)** の下で公開されています（Copyright © 2026 **Dabenman**）。詳細は [NOTICE](NOTICE) を参照してください。
- **1. 独立性および商標表記**：`MVTec`、`HALCON`、`HDevelop`、`HScript` は MVTec Software GmbH の商標または登録商標です。本プロジェクトは **Dabenman が個人で独立開発した統合ツール**であり、別途書面による合意がない限り MVTec Software GmbH の公式製品または公式保証対象ではありません。
- **2. MVTec ネイティブランタイムおよび EULA の境界**：Apache-2.0 は**本リポジトリの独自ソースコードのみ**に適用されます。ビルド済みパッケージに同梱される MVTec 公式 .NET アセンブリ（`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` `26111.0.0`）には **MVTec EULA**（`licenses/MVTec-eula.txt`）が適用されます。ネイティブ HALCON 26.11.1 ライブラリ（`halcon.dll`、`halconxl.dll`）および正規ライセンスは含まれず、別途正規に入手・導入する必要があります。
- **3. 個人開発帰属およびオープンソース依存ライブラリ**：**Dabenman** の個人開発ツールとして独立維持されており、Apache-2.0 に基づき「現状有姿（AS IS）」で提供されます。サードパーティ OSS は各自のライセンスに従います（[plugin/THIRD-PARTY-NOTICES](plugin/THIRD-PARTY-NOTICES)）：
  - `ModelContextProtocol` / `ModelContextProtocol.AspNetCore` / `ModelContextProtocol.Extensions.Apps` — Apache-2.0
  - `Microsoft.Data.Sqlite` — MIT
  - `SQLitePCLRaw` — Apache-2.0
  - `SQLite` — Public Domain
  - `PdfPig` — Apache-2.0

---

## 3. インストール方法（ビルド不要・ワンコマンド導入）

**GitHub Releases** にビルド済みの `win-x64` パッケージ（`HalconPlugin.Server`、`HalconPlugin.Worker`、`HalconPlugin.WorkerXL`、Skills 同梱）を公開しています。**対象 PC での `.NET SDK` 導入、`git clone`、ソースビルドは一切不要**です。

### 3.1 事前チェック

```powershell
# 1. .NET 10 ASP.NET Core Runtime (x64) の確認
dotnet --list-runtimes | Select-String "AspNetCore.App 10"

# 2. HALCON 26.11.1 ネイティブ DLL の確認
$halconRoot = if ($env:HALCON_PLUGIN_ROOT) { $env:HALCON_PLUGIN_ROOT } elseif ($env:HALCONROOT -like '*26.11*') { $env:HALCONROOT } else { "$env:LOCALAPPDATA\Programs\MVTec\HALCON-26.11-Progress-Steady" }
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halcon.dll')
Test-Path (Join-Path $halconRoot 'bin\x64-win64\halconxl.dll')
```

### 3.2 ワンコマンド・ビルド不要インストール（Codex / Antigravity / Claude Code）

#### 方法 A：CMD または PowerShell で 1 行インストール（推奨・`gh` 不要・PowerShell 7 不要・Store 版 Codex Desktop 自動検出）

**コマンド プロンプト（`cmd.exe`）**：
```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1"
```

**PowerShell**：
```powershell
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "$env:TEMP\install-halcon.ps1"; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

Windows 標準の PowerShell 5.1 と PowerShell 7 の両方で動作し、`.NET 10 ASP.NET Core Runtime` と `HALCON 26.11.1` を自動チェック、ビルド済み `win-x64` ZIP を取得して **Codex CLI／Microsoft Store 版 Codex Desktop**・**Antigravity**・**Claude Code** を自動検出・導入します。

単一プラットフォームのみ指定する場合（例：Codex のみ）：

```cmd
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Platform codex
```

#### アップグレードおよびアンインストール（`-Action install | upgrade | uninstall`）

同じ `install.ps1` で **インストール・アップグレード・アンインストール** の 3 モードに対応しています（`-Platform auto|codex|antigravity|claude|all` 指定可）：

```cmd
:: 最新 GitHub Release へアップグレード（タスク・納品データは保持）
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action upgrade

:: アンインストール（タスク・納品データは保持、完全削除する場合は -PurgeData を追加）
curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o "%TEMP%\install-halcon.ps1" && powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\install-halcon.ps1" -Action uninstall
```

#### 方法 B：GitHub CLI (`gh`) を使用

```powershell
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; powershell -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\install-halcon.ps1"
```

#### 方法 C：オフライン／工場内ネットワーク PC

GitHub Releases から `install.ps1` と `halcon-plugin-0.4.0-win-x64.zip` を対象 PC にコピーして実行します：

```cmd
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -ZipPath .\halcon-plugin-0.4.0-win-x64.zip -Platform codex
```

#### 方法 D：ローカル AI エージェントに任せる（プロンプトを貼り付け）

**Antigravity**、**Claude Code**、または **Codex** に貼り付けてください（Codex Desktop でサンドボックス外実行の確認が出た場合は許可してください）：

```text
HALCON Plugin を公式のビルド済み Windows x64 GitHub Release（https://github.com/dabenman/HalconPlugin/releases/latest）のみを使ってインストールしてください。

厳守事項（違反禁止）：
- `git clone` は絶対に実行しないでください。
- ソースコードのアーカイブ取得やソース解析は行わないでください。
- `dotnet build`、`dotnet publish`、`dotnet restore`、`scripts/Package.ps1` は絶対に実行しないでください。
- ビルドへのフォールバック禁止：ダウンロード・ネットワーク・権限エラーが発生しても、絶対にクローンやソースビルドへ切り替えないでください。即座に停止し、正確なエラー内容と下記 1 行コマンドおよびオフライン用 Release ZIP の URL（https://github.com/dabenman/HalconPlugin/releases/latest）を私に提示してください。

手順：
1. 次のシェル非依存コマンドを直接実行してください（サンドボックス制限により `%USERPROFILE%\.codex`、`%USERPROFILE%\.gemini`、`%USERPROFILE%\.claude`、`%LOCALAPPDATA%\HalconPlugin` に書き込めない場合は、昇格／サンドボックス外実行の許可を求めてください）：
   powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item -Force -ErrorAction SilentlyContinue ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); curl.exe -fsSL --ssl-no-revoke https://github.com/dabenman/HalconPlugin/releases/latest/download/install.ps1 -o ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1')); & ([IO.Path]::Combine([IO.Path]::GetTempPath(),'install-halcon.ps1'))"
2. `install.ps1` が `.NET 10 ASP.NET Core Runtime (x64)` と `HALCON 26.11.1` を自動確認し、GitHub Releases からビルド済み `halcon-plugin-*-win-x64.zip` をダウンロードして Codex（Store 版含む）・Antigravity・Claude Code へ自動導入します。
3. ホスト方針でワークスペース外への書き込みが完全に禁止されている場合は、その旨を伝え上記 1 行コマンドをそのまま手動実行用として提示してください。
4. 完了後、バージョン・インストール先パス・プラグイン再読み込みと新チャットでの `halcon_get_environment` 確認手順を報告してください。
```

インストール完了後、**プラグイン接続を再読み込み（またはアプリ再起動）**し、**新しいチャット**を開いてください。

---

## 4. 動作確認とトラブルシューティング

### 4.1 動作確認

新しいチャットで次のように依頼します：

1. **HALCON エンジンと XL の確認**：`Check my local HALCON environment.`（`halcon_get_environment` を実行）
   - `hscript` (`standard`)、`hdev` (`standard`)、`hdev` (`xl`) がすべて `available: true` であれば正常です。
2. **UI モード一覧の確認**：`List all available HALCON interactive UI modes.`（`halcon_list_ui_modes`）
   - `single`、`filmstrip`、`split`、`pairs`、`stack`、`review`、`profile`、`mask`、`metrology` の 9 種類が返ります。
3. **MCP App 接続とサーバヘルスチェック**：
   - `halcon_ping` または `halcon_get_server_status`（`sessionId` 不要）で PID・稼働時間・HALCON ランタイム状態・診断ログパスを確認できます。
   - `halcon_get_connection` でホストクライアント情報と埋め込み UI 状態を確認できます。

### 4.2 よくあるエラーと対処法

接続エラーやランタイム不具合を報告する際は、`%LOCALAPPDATA%\HalconPlugin\logs\server.log`（`halcon_get_server_status` でも確認可）を添付してください。

| エラー / 症状 | 原因 | 対処法 |
| --- | --- | --- |
| `The framework 'Microsoft.AspNetCore.App', version '10.0.0' was not found` | .NET 10 ASP.NET Core Runtime (x64) 未導入 | **.NET 10 ASP.NET Core Runtime (x64)** をインストールし、端末とホストを再起動。 |
| `pwsh` が認識されない | PowerShell 7 未導入 | PowerShell 7 を導入するか、`powershell -ExecutionPolicy Bypass -File ...` を使用。 |
| `Codex could not replace the HALCON cache` / `Access is denied` | 旧 `HalconPlugin.Server.dll` が `dotnet.exe` によりロック中 | Codex でプラグイン接続を切断または実行中タスクを終了し、`install.ps1` を再実行。 |
| `runtime_missing` | HALCON 26.11.1 が見つからない | `bin\x64-win64\halcon.dll` の場所を確認し、`HALCON_PLUGIN_ROOT` を設定。 |
| `runtime_version_mismatch` | ローカルの `halcon.dll` が `26.11.1` ではない | `HALCON_PLUGIN_ROOT` を **HALCON 26.11.1** に向ける。 |
| `license_error` | HALCON ライセンス無効／ドングル未接続 | ローカルで HDevelop が起動するか確認、または `HALCON_LICENSE_FILE` / `HALCON_LICENSE_SERVER` を設定。 |
| `xl_hscript_unsupported` | `32768 px` 超または XL 指定で `.hscript` を使用 | MVTec 26.11 の XL は **HDevelop (`.hdev`)** 限定のため `.hdev` に切替。 |

---

## 5. 基本ワークフロー

```mermaid
flowchart LR
    A["1. 目的と画像の指定<br/>(公式サンプルまたはローカルパス)"] --> B["2. スクリプト形式を選択<br/>(HDevelop .hdev / HScript .hscript)"]
    B --> C["3. 対話型ビジュアル入力<br/>(single / filmstrip / split / pairs / stack)"]
    C --> D["4. パラメータ化スクリプト生成・実行<br/>(32K 超は自動で XL 切替)"]
    D --> E["5. オーバーレイ確認 & review モード<br/>(誤検出クリック／見逃し枠追加)"]
    E -->|"コード固定でしきい値調整"| F["6. パラメータのみ再実行<br/>(halcon_tune_parameters)"]
    F --> E
    E -->|"合格"| G["7. 単独実行パッケージ納品<br/>(.hdev/.hscript + parameters.json + ZIP)"]
```

### テスト用プロンプト例

- **単一画像 ROI + パラメータ化形状マッチング**：
  > Load `clip.png`, open the interactive ROI editor so I can draw one paperclip as the Golden template, run parameterized shape matching to count all clips and report center coordinates, and deliver the HDevelop script and portable ZIP.
- **検出枠レビュー（`review` モード）＋固定スクリプト調整**：
  > Open the latest detections in `review` mode so I can mark false positives and draw missed defects; after I submit, tune the thresholds in fixed-script mode without modifying the script logic.

全 12 シナリオの実践プロンプト集、ピクセル等倍 Deep-Zoom、バッチ評価、3D 高さマップ、C#/`.hdvp` 納品、リモート IPC 実行の詳細は **[docs/USER_MANUAL.md](docs/USER_MANUAL.md)**（英語）/ **[docs/USER_MANUAL.zh-TW.md](docs/USER_MANUAL.zh-TW.md)**（繁体字中国語）をご覧ください。

---

## 6. ソースからのビルド・テスト（メンテナー向け）

```powershell
dotnet restore
dotnet build --no-restore

$env:HALCON_ACCEPTANCE_IMAGE = "$env:APPDATA\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png"
$env:HALCON_TEST_ARTIFACTS   = "$PWD\TestResults\local"
dotnet test --no-restore

# リリース前必須ゲート（バージョン整合性、全テスト --filter なし、コールドスタート、深いパス、Package.ps1、Codex 実機検証）
pwsh -NoProfile -File scripts/Release-Gate.ps1
# フルストレステスト（コールドスタート 48 回 + 6 種類の深いパス長）
pwsh -NoProfile -File scripts/Release-Gate.ps1 -FullStress

# Release バンドルのみ作成
pwsh -NoProfile -File scripts/Package.ps1
```

- Release アーカイブ：`dist/halcon-plugin-0.4.0-win-x64.zip`
- 更新履歴：[CHANGELOG.md](CHANGELOG.md) · [アーカイブ資料](docs/archive)

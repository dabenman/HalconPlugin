# HALCON Plugin (`halcon-plugin`)

[English](README.md) | [繁體中文](README.zh-TW.md) | **日本語**

チャット主導で **MVTec HALCON 26.11** のネイティブ画像処理アルゴリズム開発、対話型 ROI・検出枠レビュー、スクリプト固定のパラメータ調整、およびポータブルなネイティブスクリプト納品を行うローカルプラグイン（**Codex** / **Antigravity** / **Claude Code** 対応）。

> **ローカル完結設計**：すべての画像デコード・演算・スクリプト実行は**ローカルのネイティブ HALCON 26.11.1 エンジン**上で動作します（元の高解像度画像をクラウドにアップロードする必要はありません）。納品された `.hdev` / `.hscript` と `project-files.zip` はプラグインなしで単独実行できます。

---

## 1. 主な用途と機能

| 機能 | 概要 |
| --- | --- |
| **ネイティブデュアルエンジン実行** | **HDevelop (`.hdev`)** および **HScript (`.hscript`)** に対応。`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` を同梱（実行時に NuGet 接続不要）。 |
| **HALCON XL 自動切替** | デフォルトは `variant="auto"`。`32768 px` を超える画像の読み込み／実行時、または HDevelop 実行中に Standard の座標上限に達した場合、独立した `HalconPlugin.WorkerXL`（`halconxl.dll` + `hdevenginecppxl.dll`）へ自動切替します。※MVTec HALCON 26.11 の XL は HDevelop のみ対応（`HScriptEngine` は Standard 限定）。 |
| **バイリンガル対話 UI（MCP Apps）** | デフォルト英語・中国語自動検出（繁体字中国語）に加え、右上の `EN / 繁中` で手動切替可能。点・線・多角形・矩形・回転矩形および画像境界への自動クランプに対応。 |
| **6 種類の拡張可能な対話 UI モード** | AI がタスクに応じて自動選択：`single`（単一画像）、`filmstrip`（複数画像フィルムストリップ）、`split`（リファレンス／ターゲット並列比較）、`pairs`（対応点ペア指定）、`stack`（多光源／多露光レイヤー重ね合わせ・共通 ROI）、`review`（検出枠レビュー：クリックで誤検出／確定を切替、拡大表示、見逃し枠の追加描画）。 |
| **パラメータ化スクリプト＆固定スクリプト調整** | 生成スクリプトの `main` 先頭に調整用パラメータと安全なデフォルト値を集約し、`parameters.json` をフォールトトレラントに読み込みます（ファイル欠損・破損・型不一致時は自動でデフォルト値にフォールバック）。ロジック確定後は `halcon_tune_parameters` により**コードを変更せずパラメータのみ再実行**可能。 |
| **ローカル公式ドキュメント検索** | ローカルの HALCON 26.11 オペレータリファレンスおよび公式サンプルを直接検索（`halcon_search_knowledge` / `halcon_read_knowledge` / `halcon_find_image`）。 |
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

### 2.3 ライセンスおよび双方保護条項

- **プロジェクトライセンス**：本プロジェクトは **[Apache License 2.0](LICENSE)** の下で公開されています（Copyright © 2026 **Dabenman**）。詳細は [NOTICE](NOTICE) を参照してください。
- **1. 独立性および商標表記**：`MVTec`、`HALCON`、`HDevelop`、`HScript` は MVTec Software GmbH の商標または登録商標です。本プロジェクトは **Dabenman が個人で独立開発した統合ツール**であり、別途書面による合意がない限り MVTec Software GmbH の公式製品または公式保証対象ではありません。
- **2. MVTec ネイティブランタイムおよび EULA の境界**：Apache-2.0 は**本リポジトリの独自ソースコードのみ**に適用されます。ビルド済みパッケージに同梱される MVTec 公式 .NET アセンブリ（`MVTec.HalconDotNet`、`MVTec.HalconDotNetXL`、`MVTec.HScriptEngineDotNet` `26111.0.0`）には **MVTec EULA**（`licenses/MVTec-eula.txt`）が適用されます。ネイティブ HALCON 26.11.1 ライブラリ（`halcon.dll`、`halconxl.dll`）および正規ライセンスは含まれず、別途正規に入手・導入する必要があります。
- **3. 個人開発帰属およびオープンソース依存ライブラリ**：**Dabenman** の個人開発ツールとして独立維持されており、Apache-2.0 に基づき「現状有姿（AS IS）」で提供されます。サードパーティ OSS は各自のライセンスに従います（[plugin/THIRD-PARTY-NOTICES](plugin/THIRD-PARTY-NOTICES)）：
  - `ModelContextProtocol` / `ModelContextProtocol.Extensions.Apps` — Apache-2.0
  - `Microsoft.Data.Sqlite` — MIT
  - `SQLitePCLRaw` — Apache-2.0
  - `SQLite` — Public Domain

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

#### 方法 A：GitHub CLI (`gh`) を使う（推奨・プライベートリポジトリ対応）

```powershell
# インストール済みホスト（Codex / Antigravity / Claude Code）を自動検出して導入
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1"
```

特定のプラットフォームのみインストールする場合：

```powershell
# Codex のみ
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform codex

# Antigravity のみ
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform antigravity

# Claude Code のみ
gh release download -R dabenman/HalconPlugin -p "install.ps1" -O "$env:TEMP\install-halcon.ps1" --clobber; pwsh -NoProfile -File "$env:TEMP\install-halcon.ps1" -Platform claude
```

> PowerShell 7 (`pwsh`) が未導入の場合は、`pwsh` を `powershell -ExecutionPolicy Bypass` に置き換えて実行してください。

#### 方法 B：パブリックリポジトリまたは `GITHUB_TOKEN` を使用（`gh` 不要）

```powershell
# プライベートリポジトリの場合は事前に $env:GITHUB_TOKEN = "<GitHub PAT>" を設定
irm https://raw.githubusercontent.com/dabenman/HalconPlugin/main/install.ps1 | iex
```

#### 方法 C：オフライン／工場内ネットワーク PC

GitHub Releases から `install.ps1` と `halcon-plugin-0.3.7-win-x64.zip` を対象 PC にコピーして実行します：

```powershell
pwsh -NoProfile -File .\install.ps1 -ZipPath .\halcon-plugin-0.3.7-win-x64.zip -Platform codex
```

#### 方法 D：ローカル AI エージェントにインストールを任せる（プロンプトを貼り付けるだけ）

対象 PC の **Codex / Antigravity / Claude Code** に以下をそのまま貼り付けてください：

```text
HALCON Plugin（GitHub リポジトリ: dabenman/HalconPlugin）をビルド不要のリリース版からインストールしてください：
1. この PC が Windows x64 であること、.NET 10 ASP.NET Core Runtime (x64) と HALCON 26.11.1（bin\x64-win64\halcon.dll および halconxl.dll）が導入済みか確認し、不足があれば不足項目と入手方法を教えてください。
2. git clone やソースからのビルドは行わず、dabenman/HalconPlugin の最新 GitHub Release から install.ps1 をダウンロードしてください（`gh release download` を優先し、利用不可の場合は https://raw.githubusercontent.com/dabenman/HalconPlugin/main/install.ps1 を使用）。
3. install.ps1 を実行し（`pwsh` が無い場合は `powershell -ExecutionPolicy Bypass` を使用）、現在使用中のプラットフォーム向けにビルド済み win-x64 パッケージをインストールしてください（他の既存プラグインは上書きしないこと）。
4. 完了後、インストール先パス・バージョン、および `halcon_get_environment` で動作確認するための再読み込み手順を報告してください。
```

インストール完了後、**プラグイン接続を再読み込み（またはアプリ再起動）**し、**新しいチャット**を開いてください。

---

## 4. 動作確認とトラブルシューティング

### 4.1 動作確認

新しいチャットで次のように依頼します：

1. **HALCON エンジンと XL の確認**：`Check my local HALCON environment.`（`halcon_get_environment` を実行）
   - `hscript` (`standard`)、`hdev` (`standard`)、`hdev` (`xl`) がすべて `available: true` であれば正常です。
2. **UI モード一覧の確認**：`List all available HALCON interactive UI modes.`（`halcon_list_ui_modes`）
   - `single`、`filmstrip`、`split`、`pairs`、`stack`、`review` の 6 種類が返ります。
3. **MCP App 接続確認**：`halcon_get_connection` でホストクライアント情報と埋め込み UI 状態を確認できます。

### 4.2 よくあるエラーと対処法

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

---

## 6. ソースからのビルド・テスト（メンテナー向け）

```powershell
dotnet restore
dotnet build --no-restore

$env:HALCON_ACCEPTANCE_IMAGE = "$env:APPDATA\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png"
$env:HALCON_TEST_ARTIFACTS   = "$PWD\TestResults\local"
dotnet test --no-restore

pwsh -NoProfile -File scripts/Package.ps1
```

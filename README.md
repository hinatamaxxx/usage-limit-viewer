<img src="docs/icon.png" alt="" width="96" align="right">

# Usage Limit Viewer

日本語 | [English](README.en.md)

[T3 Code](https://github.com/pingdotgg/t3code) でログインしている AI サービスの残り利用枠を、Windows 11 のタスクバー（通知領域）に 2 行で常時表示する軽量アプリです。

ビューア側での個別ログインや CLI 設定はいりません。T3 Code で使っているプロバイダだけが自動で並び、追加していないサブスクはそもそも表示されません。

![タスクバーの表示例](docs/taskbar.jpg)

## かんたん導入

**PowerShell で 1 行実行するだけ**で入ります（管理者権限は不要です）。

```powershell
irm https://raw.githubusercontent.com/hinatamaxxx/usage-limit-viewer/main/get.ps1 | iex
```

GitHub Releases から最新版をダウンロードし、SHA-256 を照合してから `%LOCALAPPDATA%\Programs\UsageLimitViewer` に配置します。新規インストール時は Windows サインイン時の自動起動もオンになります。

**T3 Code 上の AI エージェントに任せる場合**は、次のように伝えるだけで導入から動作確認まで進みます（[AGENTS.md](AGENTS.md) 参照）。

> https://github.com/hinatamaxxx/usage-limit-viewer を導入して。

### 前提条件

- **Windows 10 / 11**（Windows 標準の .NET Framework 4.8 で動くため追加ランタイム不要・単一 EXE 約 1.4 MB）
- **[T3 Code](https://github.com/pingdotgg/t3code)** がインストール・起動済みで、表示したいプロバイダにログインしていること
- Pi（Google AI Ultra）の月間枠も出したい場合のみ、ローカルに Pi のログイン（`~/.pi/agent/auth.json`）があること

### 通知領域に常時表示する

Windows の **「設定」→「個人用設定」→「タスクバー」→「その他のシステム トレイ アイコン」** で、Usage Limit Viewer の **4 つのアイコンをすべてオン** にして隣り合わせに並べると、時計の横に 2 行の残量表示が出ます。

## 対応している利用枠

T3 Code 公式コマンド `t3 usage limits` の出力をそのまま読み込むため、**利用枠を消費せず**、T3 Code が対応しているプロバイダの残量を自動で表示します。

| プロバイダ | 表示される主な利用枠 | 取得ルート |
| --- | --- | --- |
| **Codex** | 5 時間枠・週間枠 | T3 Code 経由 |
| **Claude** | 5 時間枠・週間枠・モデル別週間枠（Fable など） | T3 Code 経由 |
| **Antigravity** | Gemini（5 時間枠・週間枠）、Claude / GPT（5 時間枠・週間枠） | T3 Code 経由 |
| **Grok Build / Cursor** | 週間枠・全体枠（プランに応じた枠） | T3 Code 経由 |
| **その他 T3 Code 対応プロバイダ** | OpenCode、Muse Code、複数アカウント、外部ソースなど（T3 側の対応追加にも自動追従） | T3 Code 経由 |
| **Pi（Google AI Ultra）** | 月間枠・モデル別消費内訳（ローカルに Pi のログインがある場合だけ自動表示） | Pi ローカル認証（補完） |

- **追加していないサブスクは表示されません**。T3 Code で未ログイン／無効のプロバイダは一覧に出ないため、余計な空カードで邪魔になりません（タスクバーに表示中のサービスをログアウトした場合のみ、前回値がグレーで残ります）。
- ログイン済みプロバイダが **1 つだけ** のときは上段 1 行だけ表示します。
- 同じプロバイダで複数アカウントを繋いでいる場合は、`Codex` / `Codex (2)` のように自動で分けて表示します。

## できることと使い方

![使用状況のポップアップ](docs/preview-ja.jpg)

| 操作 | 動作 |
| --- | --- |
| **左クリック** | 「使用状況」ポップアップを開きます。もう一度クリックするかポップアップの外をクリックすると閉じます。 |
| **カードのドラッグ＆ドロップ** | カードの順番を入れ替えます。**1 番目がタスクバーの上段、2 番目が下段**になり、3 番目以降は 1 行に折りたたまれます（クリックで開閉）。 |
| **右クリック** | 現在の残量に続き、「使用状況を開く」「T3 Code を開く」「最新値を読み込む」「その他」「アップデート」「アプリを終了する」が並びます。 |
| **ホバーで詳細を開く** | 「その他」からオンにすると、タスクバー残量にカーソルを合わせるだけでポップアップが開きます。 |

- **5 時間枠と週間枠の表示**：両方あるプロバイダは `20%(80%)` のように 1 行で表示します（先頭が 5 時間枠、括弧内が週間枠）。「その他」→「残量の表示順」で `週間（5 時間）の順` にも切り替えられます。
- **読み込みとスリープ対応**：1 分ごとに T3 Code の最新キャッシュを読み込み直します。画面ロック中・スリープ中は停止し、復帰直後に読み込みます。T3 Code が停止している間や、タスクバーに表示中のプロバイダが一時的に取得できないときは、前回の値をグレーで残します。
- **日本語 / 英語切替**：右クリックメニューの「その他」→「Language / 言語」から切り替えられます。

## 自動起動とアップデート

- **自動起動**：右クリックメニューの「その他」→「Windows 起動時に自動起動」からオン／オフできます。Windows の「設定」→「アプリ」→「スタートアップ」の状態とも連動します。
- **自動アップデート**：1 日に 1 回 GitHub Releases を確認し、新しい版があれば SHA-256 を照合したうえで自動差し替え・再起動します（管理者権限なし）。右クリックメニューの「アップデート」から手動確認や自動更新の切り替えができます。

## データとセキュリティ

- **T3 Code の秘密情報には触れません**：T3 Code 側の暗号化ファイルやトークンは一切読まず、公式 CLI `t3 usage limits` が返す残量数値のみを使います。
- **メールアドレス非出力**：T3 Code の応答にメールアドレスやメール由来の表示名が含まれていても自動で除外し、画面・キャッシュ・診断ファイルに書き出しません。
- **Pi 補完の扱い**：Pi（Google AI Ultra）のログインがある場合のみ、ローカルの OAuth トークンを残量問い合わせ先への送信だけに使い、書き換えや外部保存は行いません。

### 変更するレジストリとファイル

| 種類 | 場所 |
| --- | --- |
| レジストリ | `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\UsageLimitViewer`（「インストールされているアプリ」への登録のみ） |
| アプリ本体 | `%LOCALAPPDATA%\Programs\UsageLimitViewer` |
| 設定 | `%APPDATA%\UsageLimitViewer\settings.json` |
| 残量キャッシュ・更新記録・診断結果 | `%LOCALAPPDATA%\UsageLimitViewer` |
| スタートメニュー | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Usage Limit Viewer.lnk` |
| 自動起動（オンのときだけ） | スタートアップフォルダーの `Usage Limit Viewer.lnk` |

## アンインストール

Windows の **「設定」→「アプリ」→「インストールされているアプリ」** から「Usage Limit Viewer」を選んでアンインストールします（設定を残すかどうかも画面で選べます）。

コマンドで消す場合：

```powershell
& "$env:LOCALAPPDATA\Programs\UsageLimitViewer\UsageLimitViewer.exe" --uninstall --silent
```

設定とキャッシュを残したい場合は `--keep-settings` を付けます。なお v2 で Claude Code の status line 連携を有効にしていた場合、`%LOCALAPPDATA%\UsageLimitViewer\ClaudeCodeStatusLine.ps1` と `~/.claude/settings.json` の `statusLine` 設定は残るため、不要であれば手動で削除してください。

## Linux（KDE Plasma 6）

KDE Plasma 6 向けのコンパニオンは [linux/README.md](linux/README.md) を参照してください（Linux 版は Windows 版 v3 とは独立しており、各 CLI / API から直接残量を取得します）。

## 注意事項

- Windows 10 / 11 向けの非公式・未署名の個人開発オープンソースソフトです。T3 Code（Ping Labs / T3 Tools）や各 AI プロバイダとは一切関係ありません。
- 複数モニターで表示倍率が異なる環境は動作未確認です。
- 現状のまま公開しています（[MIT ライセンス](LICENSE)）。利用は自己責任でお願いします。

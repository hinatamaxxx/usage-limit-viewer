# Usage Limit Viewer の導入手順（AI エージェント向け）

利用者に「https://github.com/hinatamaxxx/usage-limit-viewer を導入して」と頼まれたときの手順です。返答は利用者の言語で行ってください。

## 守ること

- UAC・パスワード・ログイン画面の操作は利用者本人に任せる（このアプリの導入では UAC は出ません）。
- 各 AI プロバイダへのログインは利用者本人に T3 Code 上で実行してもらう。ログイン情報・トークン・メールアドレスをチャット・ファイル・リポジトリに書き出さない。

Linux（KDE Plasma）の場合は [linux/README.md](linux/README.md) に従う。

## 1. 前提の確認

- Windows 10 / 11 であること（`[Environment]::OSVersion`）。.NET Framework 4.8 は標準搭載のため追加インストール不要。
- T3 Code がインストール済みで、`%USERPROFILE%\.t3\bin\t3.cmd` が存在し、T3 Code 上で表示したいプロバイダにログイン済みであること。

## 2. インストール

PowerShell（管理者でなくてよい）で実行する:

```powershell
irm https://raw.githubusercontent.com/hinatamaxxx/usage-limit-viewer/main/get.ps1 | iex
```

最新リリースから `usage-limit-viewer.zip` を取得し、`usage-limit-viewer.zip.sha256` と照合してから `%LOCALAPPDATA%\Programs\UsageLimitViewer` に入れます。新規インストール時は自動起動がオンになります。

ソースから入れる場合: リポジトリを取得し、`.\Install.ps1 -Rebuild`（.NET SDK が必要）。

## 3. 初期設定

- 通知領域に 2 行の残量が出ないときは、Windows の「設定」→「個人用設定」→「タスクバー」→「その他のシステム トレイ アイコン」で、Usage Limit Viewer の 4 つのアイコンをすべてオンにし、隣り合うように並べてもらう。
- 表示するプロバイダは、タスクバーの残量表示をクリックして開く「使用状況」で、カードをドラッグして選ぶ（1 番目が上段、2 番目が下段）。

## 4. 確認

- `Get-Process UsageLimitViewer` が動いていること。
- 取得の診断: `Start-Process -FilePath "$env:LOCALAPPDATA\Programs\UsageLimitViewer\UsageLimitViewer.exe" -ArgumentList '--diagnose' -Wait` を実行し、`%LOCALAPPDATA%\UsageLimitViewer\diagnostics.json` の `t3Error` が `null` で `providers` に残量が入っていること。

## 5. トラブル対応

- インストールの失敗理由は `%TEMP%\UsageLimitViewer-Setup.log` にある。
- 「T3 Code をインストールして起動してください」: `%USERPROFILE%\.t3\bin\t3.cmd` が見つからない。T3 Code を起動して CLI コマンドを有効にしてもらう。
- 「T3 Code を起動してください」: T3 Code 本体が起動していない。

## 6. アンインストール

Windows の「設定」→「アプリ」→「インストールされているアプリ」から「Usage Limit Viewer」をアンインストールする。確認なしで行う場合:

```powershell
& "$env:LOCALAPPDATA\Programs\UsageLimitViewer\UsageLimitViewer.exe" --uninstall --silent              # 設定とデータも削除
& "$env:LOCALAPPDATA\Programs\UsageLimitViewer\UsageLimitViewer.exe" --uninstall --silent --keep-settings  # 設定とデータは残す
```

v2 で Claude Code の status line 連携を使っていた場合、`%LOCALAPPDATA%\UsageLimitViewer\ClaudeCodeStatusLine.ps1` と `~/.claude/settings.json` の `statusLine` は残るため、不要なら手動削除する。

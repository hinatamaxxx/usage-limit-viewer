## Usage Limit Viewer v3.0.0

[T3 Code](https://github.com/pingdotgg/t3code) と連携している AI サービスの利用枠の残り割合を、Windows 11 の通知領域（タスクバー）に 2 行で表示するアプリです。T3 Code 側でログイン済みの Codex、Antigravity、Claude、Grok Build など各プロバイダの残量をそのまま参照できます（ローカルに Pi のログインがある場合は Google AI Ultra の月間枠も補完表示）。

> **v2 からの重要な変更点**：v3.0.0 からは **T3 Code が必須** になりました。v2 の各 CLI からの直接取得、Claude Code のログイン切れ通知・ログイン起動、および Claude Code status line 連携は廃止しています。

### 前提条件

- Windows 10 / 11（標準の .NET Framework 4.8 で動作）
- T3 Code がインストール・起動済みであること

### 入れ方

PowerShell で次の 1 行を実行します（管理者権限は不要です）。最新版をダウンロードし、SHA-256 を照合してからインストールします。

```powershell
irm https://raw.githubusercontent.com/hinatamaxxx/usage-limit-viewer/main/get.ps1 | iex
```

T3 Code 上のエージェントに「https://github.com/hinatamaxxx/usage-limit-viewer を導入して。」と頼むこともできます。

### 主な機能

- T3 Code 公式コマンド `t3 usage limits` 経由で、設定済み全プロバイダの残量を枠消費なしでまとめて取得（秘密情報・トークン・メールアドレス非接触）
- タスクバーに 2 つのサービスの残量を表示し、クリックで「使用状況」（リセット日時、残量のバー）を開く
- 「使用状況」のカードをドラッグ＆ドロップして、タスクバーに出すサービスを選ぶ
- 右クリックメニューから「T3 Code を開く」「最新値を読み込む」を実行可能
- 新しい版は自動で更新（毎日確認。右クリックメニューの「アップデート」から切り替え）
- 日本語・英語

### 添付ファイル

- `usage-limit-viewer.zip`: アプリ本体（約 1.4MB。Windows 標準の .NET Framework 4.8 で動作）
- `usage-limit-viewer.zip.sha256`: ZIP の SHA-256。インストールと自動更新は、これと一致したものだけを使います

非公式・未署名の個人開発 OSS です。T3 Code（Ping Labs / T3 Tools）や各 AI プロバイダとは無関係であり、現状のまま公開しています。

---

## English

Usage Limit Viewer v3.0.0 shows remaining AI usage limits from your connected T3 Code providers (Codex, Antigravity, Claude, and Grok Build), plus Google AI Ultra via your local Pi sign-in, as two lines in the Windows 11 taskbar. **Breaking change from v2**: T3 Code is now required locally; v2's direct per-CLI fetching, Claude sign-in notifications, and Claude Code status line bridge have been removed. Install with `irm https://raw.githubusercontent.com/hinatamaxxx/usage-limit-viewer/main/get.ps1 | iex`. Unofficial, unsigned personal OSS provided as is under the MIT License.

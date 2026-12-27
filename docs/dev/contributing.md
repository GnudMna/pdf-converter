# 開発の進め方

## Git 運用

### ブランチ

- 作業ブランチは最新の `origin/develop` から切り、Pull Request の向き先も `develop` にする。`main` へはリリースのときだけ、`release/vX.Y.Z` から取り込む ([ブランチの流れ](#ブランチの流れ))
- upstream は `develop` (`main`) にしない
- 1 ブランチ 1 目的にする。無関係な修正は別ブランチに分ける
- ブランチ名は `<prefix>/<kebab-case>`。後半は内容が分かる英小文字・数字・ハイフンで書く (例: `fix/page-range-fullwidth-symbols`, `feature/portable-edition`)
- prefix は次から選ぶ。新機能と既存機能の変更はどちらも `feature` を使う (`feat` / `update` は使わない)

| prefix | 用途 | コミットの Type |
| :--- | :--- | :--- |
| `feature` | 新機能・既存機能の変更 | `Feat` / `Update` |
| `fix` | 不具合修正 | `Fix` |
| `refactor` | 挙動を変えない内部の整理 | `Refactor` |
| `chore` | ビルド・依存・設定・開発環境 | `Chore` |
| `docs` | ドキュメント | `Docs` |
| `test` | テストの追加・修正 | `Test` |
| `security` | 脆弱性・防御の強化 | `Security` |
| `release` | `release/vX.Y.Z` の形式 | `Release` |

### ブランチの流れ

```text
feature/* (fix/* など)
  ↓ Squash
develop
  ↓ ブランチを切る
release/vX.Y.Z
  ↓ Merge Commit
main
  ↓ Merge Commit
develop
```

| 向き | マージ方法 | 内容 |
| :--- | :--- | :--- |
| 作業ブランチ → `develop` | Squash | 通常の変更。1 Pull Request が 1 コミットになる |
| `develop` → `release/vX.Y.Z` | ブランチを切る | リリース準備。バージョン更新と配布物の作成・署名までをここで行う |
| `release/vX.Y.Z` → `main` | Merge Commit | リリースの取り込み。`main` はリリース済みの状態だけを持つ |
| `main` → `develop` | Merge Commit | `release/vX.Y.Z` のコミットと `main` の履歴を `develop` へ戻す |

- `release/vX.Y.Z` は `main` へ取り込んだ後に削除する。手順は [リリース後の作業](release.md#リリース後の作業) に従う
- `main` へ直接コミットしない。`develop` と `main` の差はリリース時の取り込みだけにする

### worktree

`git worktree` で作ったブランチは `<ユーザー名>/<作業名>` のような自動の名前が付く。そのまま使わず、最初のコミットの前に規約の名前へ改める。

```powershell
git fetch origin develop

# 新しくブランチを切る (develop を checkout しない)
git switch -c <prefix>/<kebab-case> origin/develop

# 自動命名のブランチを使う (origin/develop より進んでいないことを確認する)
git branch -m <prefix>/<kebab-case>
```

- `develop` は別の worktree が checkout していることがあるため、worktree 内で `develop` を切り替えて `git pull` しない。常に `git fetch` して `origin/develop` を起点にする
- 起点が古いときは、未 push に限り `git rebase origin/develop` で取り込む

### コミット

- コミットメッセージは `<Type>: <日本語の要約>`。Type は上表の `Feat` / `Update` / `Fix` / `Refactor` / `Test` / `Docs` / `Chore` / `Security` (リリースは `Release: vX.Y.Z`)
- 要約は体言止めで、不具合は症状と修正を書く (例: `Fix: ページ範囲の入力で全角のハイフンを受け付けない問題を修正`)。句点は付けない
- 1 コミット 1 目的にする。コードを変えたら、対応するテストと [ドキュメント同期](#ドキュメント同期) の対象を同じコミットに含める
- 利用者に影響する変更は `CHANGELOG.md` の `Unreleased` に同じコミットで追記する。書き方は [変更履歴の書き方](#変更履歴の書き方) に従う
- [Git フック](testing.md#git-フック) を有効にしておく。`--no-verify` や `PDF_CONVERTER_SKIP_HOOK` でのスキップは、原因が分かっていて Pull Request に理由を書けるときだけにする

### Pull Request

- 作成前に `./scripts/build/test.ps1 -NoPause` を通す。CI がないため、このローカルの品質チェックが唯一の検査である。通せなかった項目は本文に書く
- 向き先は `develop`。リリースのときだけ [ブランチの流れ](#ブランチの流れ) の向きに従う
- タイトルはコミットメッセージと同じ `<Type>: <日本語の要約>` にする。`develop` への Squash で、タイトルとその参照番号がコミットの件名、本文がコミットの本文になる。テンプレート (`.gitea/default_merge_message/SQUASH_TEMPLATE.md`) は件名だけを定める。本文は Gitea が Pull Request の本文と `Co-authored-by:` から組み立てるため、テンプレートに `${PullRequestDescription}` を入れると本文が二重になる
- 本文は [テンプレート](../../.gitea/PULL_REQUEST_TEMPLATE.md) に沿って書く。項目は次のとおり

| 項目 | 内容 |
| :--- | :--- |
| 概要 | 何を変えたか。不具合修正なら症状と原因 |
| 変更内容 | 具体的な変えた内容 |
| 動作確認 | 実行した品質チェックと手動確認の内容 |
| 備考 | レビューで見てほしい点・未対応の事項・通せなかった品質チェックとその理由など |

- 本文がそのままコミットの本文になるため、Squash 後も履歴として読める内容にする

## コーディング規約

規約は `.claude/rules/` に置いている。Claude Code が対象ファイルを扱うときに自動で読み込むが、人が書くときも同じ規約に従う。

| 規約 | 対象 |
| :--- | :--- |
| [`cs-section-comments.md`](../../.claude/rules/cs-section-comments.md) | C# のセクション区切りコメント (区切り線の幅・見出しラベル) |
| [`cs-tests.md`](../../.claude/rules/cs-tests.md) | 単体テストの配置・命名・ドキュメントコメント |
| [`japanese-text-style.md`](../../.claude/rules/japanese-text-style.md) | 日本語のコメント・UI 文言・Markdown の括弧と半角スペース |
| [`docs.md`](../../.claude/rules/docs.md) | Markdown 文書の文体と文書ごとの規約 |

ほかに次の点に注意する。

- インデントは 4 スペース、改行は CRLF (`.editorconfig`)
- 本体は Nullable 参照型が有効。null を取り得る値は `?` で明示し、Try 系メソッドの `out` 引数には `[NotNullWhen]` を付ける。テストプロジェクトは無効のまま
- クラスとメンバーには XML ドキュメントコメントを書く。設計上の判断 (なぜそうしているか) は `<remarks>` に書く
- `Settings.Designer.cs` / `Resources.Designer.cs` は Visual Studio のカスタムツールの生成物で、dotnet CLI では再生成されない。設定・リソースを足すときは `Settings.settings` / `Resources.resx` を変え、Designer 側も同じ変更で生成形式どおりに更新する。手書きのロジックやセクション区切りは足さない
- AssemblyInfo 属性は `Properties/AssemblyInfo.cs` で手で管理する。SDK の自動生成との重複は `src/Directory.Build.props` で無効化している

## ドキュメント同期

次を変えたら、同じ変更で対応する文書も更新する。

| 変更 | 更新先 |
| :--- | :--- |
| 画面の操作・使い方 | `docs/user/usage.md`、必要なら `README.md` |
| CLI オプション・終了コード | `docs/user/cli.md`、必要なら `README.md` |
| 既知の不具合・回避策 | `docs/user/troubleshooting.md` |
| 利用者に見える挙動 | `CHANGELOG.md` の `Unreleased` |
| 構成・設計・ビルド手順・リリース手順 | `docs/dev/` の該当ページ |
| mdBook の版 | `scripts/publish/licenses/user-docs-notices.txt` |
| PDFiumCore の版 | `scripts/publish/licenses/PDFium.txt` |

`docs/user/` はインストーラーに同梱してオフラインで読むため、`docs/user/` の外へ相対リンクしない。`docs/user/changelog.md` は `CHANGELOG.md` を取り込むだけのため編集しない。

## 変更履歴の書き方

`CHANGELOG.md` は [Keep a Changelog](https://keepachangelog.com/ja/1.1.0/) の形式に従い、バージョン番号は [Semantic Versioning](https://semver.org/lang/ja/) に準拠する。

各リリースは次の節で分類する (該当が無い節は省略する)。

| 節 | 内容 |
| :--- | :--- |
| **Breaking changes** | 互換性のない変更 (操作・設定・出力) と移行方法 |
| **Settings** | ユーザー設定 (`user.config`) の引き継ぎ・初期化に関する変更 |
| **Added** | 新機能 |
| **Changed** | 既存機能の変更 |
| **Fixed** | 不具合修正 |
| **Security** | 脆弱性・防御の強化 |
| **Removed** | 削除した機能 |

項目は次のとおり書く。

- 利用者に影響する変更だけを書く。テスト・リファクタリング・ビルド用スクリプト・ドキュメント整理・依存更新など、利用者から見えない変更は書かない (セキュリティ修正の依存更新は除く)
- 1 項目 1 文で、100 字程度までにする。補足は入れ子の箇条書きにする
- 文末は「〜した」とせず、「〜を追加」「〜を修正」のように体言止めにする (動詞は「〜する」の形)
- 利用者から見た症状と、変更後の挙動を書く。原因や内部実装の説明は書かない
- クラス名・メソッド名などの識別子の列挙は避け、画面の表示名・CLI オプション・ファイル名など、利用者が目にするものだけ書く

## 依存パッケージの更新

| パッケージ | 注意点 |
| :--- | :--- |
| PDFiumCore | ネイティブ DLL は [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries/releases) のビルド。`scripts/publish/licenses/PDFium.txt` を同じ版のリリースに含まれるライセンスに差し替える。不一致は `generate-third-party-notices.ps1` がエラーにする |
| そのほかの NuGet パッケージ | 更新後に `README.md` のオープンソース一覧の版を合わせる。ライセンスが変わっていないか確かめる |
| dotnet ローカルツール | `dotnet-tools.json` (カバレッジの計測・レポート生成)。`dotnet tool update <パッケージ名>` で更新する |
| .NET SDK | 最低版は `global.json` で固定している。メジャー版を上げるときは、`scripts/common/build-common.ps1` の `$script:RequiredDotNetSdkMajor`、`scripts/` の各スクリプト冒頭の「必要環境」のコメント、`README.md`・`CLAUDE.md`・[開発環境とビルド](setup.md#必要なツール) の記載も合わせる。コード解析のレベルは `src/Directory.Build.props` の `AnalysisLevel` で固定しており、SDK を上げただけではルールは増えない。レベルを上げるときは、増えた警告を確かめる |

NuGet パッケージを変えたら、`dotnet restore src/PdfConverter.slnx -p:Platform=x64` で `packages.lock.json` を更新し、同じ変更に含める ([依存パッケージのロック](setup.md#依存パッケージのロック) を参照)。

依存を更新したら、x64 と x86 の両方でビルドとテストを通し、インストーラーを作って `THIRD-PARTY-NOTICES.txt` を確かめる。

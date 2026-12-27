# コマンドライン

## ファイルを指定して起動する

起動時に PDF / Word のパスを渡すと、起動後に自動で読み込む。
複数の引数を渡した場合は、先頭から順に調べ、最初に開けるパスを使う。

```powershell
# 絶対パスで指定
& ".\PDF Converter.exe" "C:\docs\report.pdf"

# 相対パスでも指定できる (起動時の作業フォルダーが基準)
& ".\PDF Converter.exe" ".\sample.docx"
```

エクスプローラーで PDF / Word をアプリのアイコンへドラッグしたり、「プログラムから開く」に登録して使うこともできる。
インストール時に **ファイルの関連付け** を選ぶと、`.pdf` / `.doc` / `.docx` の「プログラムから開く」に表示される。

## バッチ変換 (ウィンドウを表示しない)

`--output` などのオプションを 1 つでも指定すると、ウィンドウを表示せずに変換だけを行って終了する。
スクリプトやタスク スケジューラからの自動化に使える。
進捗とエラーは標準出力・標準エラーに表示し、詳細は画面で使う場合と同じログファイルにも記録する ([トラブルシューティング](troubleshooting.md#ログ) を参照)。
コンソールの無い状態 (タスク スケジューラなど) で起動した場合は、リダイレクトしていない進捗とエラーは表示されない。結果は終了コードで確認し、原因はログファイルで確認する。
ログには、引数エラーとパスワードの読み取り失敗も記録する。指定した値は、パスワードが紛れても残らないよう `***` に置き換える。

タスク スケジューラの操作には、`PDF Converter.exe` を直接指定する。`pdfconv.exe` はコンソール アプリのため、ログオン中のみ実行するタスクではコンソールのウィンドウが表示される。

```powershell
# PDF の全ページを PNG 画像として出力
& ".\PDF Converter.exe" --output "C:\out" "C:\docs\report.pdf"

# ページ範囲・形式・解像度を指定 (-o=value の形式も可)
& ".\PDF Converter.exe" -o "C:\out" -f png -p "1-3,5" --resolution-mode width -r 1920 "report.pdf"

# 複数ファイルを一括変換 (ファイルごとに <出力先>\<ファイル名>\<ファイル名>_page_001.png の形式)
& ".\PDF Converter.exe" -o "C:\out" "a.pdf" "b.pdf"

# Word を PDF として保存 (出力先に .pdf を指定すると、そのパスへ直接保存)
& ".\PDF Converter.exe" --export-pdf -o "C:\out\proposal.pdf" "proposal.docx"

# パスワード付き PDF を変換 (指定したパスワードをすべての入力ファイルに使う)
& ".\PDF Converter.exe" -o "C:\out" --password "secret" "locked.pdf"

# パスワードをコマンドラインに書かずに渡す (ファイル・環境変数・標準入力)
& ".\PDF Converter.exe" -o "C:\out" --password-file "C:\keys\pdf.txt" "locked.pdf"
& ".\PDF Converter.exe" -o "C:\out" --password-env PDF_PASSWORD "locked.pdf"

# 既存ファイルを上書き
& ".\PDF Converter.exe" -o "C:\out" --overwrite "report.pdf"

# 先頭が - のパスを渡す場合は -- で区切る
& ".\PDF Converter.exe" -o "C:\out" -- "-report.pdf"

# ヘルプを表示
& ".\PDF Converter.exe" --help
```

### 出力先

| 入力 | 画像の出力先 |
| :--- | :--- |
| 1 ファイル | `<出力先>\<ファイル名>_page_001.png`、`<出力先>\<ファイル名>_page_002.png`、… |
| 複数ファイル | `<出力先>\<ファイル名>\<ファイル名>_page_001.png`、… |

別フォルダーの同名ファイル (`a\x.docx` と `b\x.docx` など) のように出力先が重なる場合は、2 件目以降の名前に `_2`、`_3` を付けて別の出力先にする (`<出力先>\x\`、`<出力先>\x_2\`、…)。画像名の `<ファイル名>` にも同じ連番が付く (`x_2_page_001.png`)。
`--export-pdf` でも同様に、`x.pdf`、`x_2.pdf`、… の名前で保存する。変更した名前は進捗メッセージに表示する。

ページ番号は 3 桁までゼロ埋めする (1000 ページ以上の文書は総ページ数の桁数)。拡張子は出力形式に応じて `.png` / `.jpg` / `.bmp` になる。

出力先に同じ名前のファイルが既にある場合、`--overwrite` を指定していなければ、その入力ファイルは変換エラーになる。画像は、対象のページのうち 1 つでも既にあると、どのページも書き出さない。

### オプション

| オプション | 説明 |
| :--- | :--- |
| `--output`, `-o <path>` | 画像の出力先フォルダー、または PDF の出力先 (必須) |
| `--pages`, `-p <範囲>` | 出力するページ (例: `1-3,5`。`5-` で 5 ページ目から最終ページまで)。省略時は全ページ |
| `--format`, `-f <形式>` | `png` / `jpeg` (`jpg` も可) / `bmp`。省略時は画面で保存した設定 |
| `--resolution-mode <方式>` | `width` (幅 px) / `height` (高さ px) / `dpi` / `default` (PDF のページサイズのまま。72 DPI 相当で、画面には無い選択肢)。省略時は画面で保存した設定 |
| `--resolution`, `-r <数値>` | 解像度の数値 (`--resolution-mode` の幅・高さ・DPI)。上限は幅・高さが 30000 px、DPI が 1200。省略時は画面で保存した設定。画面で保存した方式と異なる `--resolution-mode` を指定した場合は、その方式の既定値 (幅 1080 / 高さ 1920 / DPI 150) |
| `--jpeg-quality <1-100>` | JPEG の品質。出力形式が JPEG のときのみ有効で、`--format` に JPEG 以外を指定すると引数エラーになる。省略時は画面で保存した設定 (既定は 90) |
| `--transparent` | 透明度を保持する (PNG のみ。`--format` に PNG 以外を指定すると引数エラーになる) |
| `--no-transparent` | 白背景で合成する |
| `--password <文字列>` | パスワード付き PDF を開くパスワード。すべての入力ファイルに使う。値は前後の空白や `"` も含めてそのまま使い、`-` や `/` で始まる値も指定できる。次の引数は常にパスワードとして扱う |
| `--password-file <path>` | パスワードをファイルの 1 行目から読み取る ([パスワードの渡し方](#パスワードの渡し方) を参照) |
| `--password-env <変数名>` | パスワードを環境変数から読み取る |
| `--password-stdin` | パスワードを標準入力の 1 行目から読み取る |
| `--overwrite` | 既存ファイルを上書きする。省略時は、既存ファイルがあると変換エラーになる |
| `--export-pdf` | Word を PDF として保存する (画像には変換しない)。入力に PDF を指定すると変換エラーになる。複数ファイルを変換するときは、`--output` に `.pdf` ではなくフォルダーを指定する |
| `--batch`, `-b` | バッチ変換であることを明示する。ほかのオプションと同様にウィンドウを表示しない動作になるだけで、指定しなくても結果は変わらない |
| `--quiet`, `-q` | 進捗メッセージを表示しない |
| `--help`, `-h`, `/?`, `--?` | ヘルプを表示する |

オプションは `-o=value` / `--output=value` の形式でも指定できる。
値を取らないオプションも `--overwrite=false` のように `true` / `false` を指定できる (指定なしは `true`)。
`--resolution` だけを指定すると、画面で保存した方式 (幅・高さ・DPI) の数値として扱う。スクリプトでは、結果が画面の設定に左右されないよう `--resolution-mode` も指定する。
`--export-pdf` と `--pages` は同時に指定できない。
`--password` / `--password-file` / `--password-env` / `--password-stdin` は同時に 1 つだけ指定できる。
`/` で始まる引数のうち、`//server/share/a.pdf` のように `/` や `\` を含むものはオプションではなくファイルパスとして扱う。

### 画面の設定との関係

出力形式・解像度・JPEG 品質・透明度のオプションを省略すると、画面で保存した設定を使う。
Word 文書の変換に使うソフト (Microsoft Word / LibreOffice) や PDF 形式などはオプションでは指定できず、画面の [Word 設定](usage.md#word-文書) に従う。

インストール版の設定は Windows のユーザーごとに保存する。タスク スケジューラなどで別のユーザーとして実行すると、画面で変えた設定ではなく、そのユーザーの設定 (無ければ既定値) を使う。

### パスワードの渡し方

`--password` に指定したパスワードは、実行中のプロセスのコマンドラインとして他のプログラムから見える。共有環境では、次のいずれかを使う。

| 方法 | 内容 |
| :--- | :--- |
| `--password-file` | ファイルの 1 行目をパスワードとする。UTF-8 で保存し、行末の改行は含めない。前後の空白や `"` はそのまま使う。ファイルには自分だけが読めるアクセス権を設定する |
| `--password-env` | 指定した名前の環境変数の値をそのままパスワードとする。未設定や空の場合は引数エラーになる。同じ環境変数を持つ子プロセスからは読めるため、スクリプト内で設定してから実行する |
| `--password-stdin` | 標準入力の 1 行目をパスワードとする。UTF-8 で渡す。パイプやリダイレクトで渡す。`pdfconv` 経由で実行する (次の節を参照) |

```powershell
# PowerShell: パスワードを標準入力へ渡す
"secret" | .\pdfconv.exe -o "C:\out" --password-stdin "locked.pdf"
```

```bat
rem cmd: ファイルをリダイレクトして標準入力へ渡す
pdfconv -o "C:\out" --password-stdin "locked.pdf" < "C:\keys\pdf.txt"
```

パスワードを読み取れない場合 (ファイルが無い・空・環境変数が未設定・標準入力が空) は、変換を始めずに終了コード `2` で終了する。

`--password-stdin` の入力は、コンソールのコードページにかかわらず UTF-8 として読み取る。
パスワードに日本語などの ASCII 以外の文字を含む場合は、次の点に注意する。迷う場合は、UTF-8 で保存したファイルを `--password-file` で指定する。

- Windows PowerShell 5.1 は、パイプで渡す文字を既定で ASCII へ変換するため、そのままでは正しく渡せない。PowerShell 7 以降は、既定の設定では UTF-8 で渡す
- cmd の `echo` からのパイプは、コンソールのコードページ (日本語環境の既定は 932) で渡るため、そのままでは正しく渡せない
- ファイルをリダイレクトする場合は、UTF-8 で保存する

### 出力の文字コード

進捗・エラー・ヘルプは、コンソールの出力コードページ (日本語環境の既定は 932 = Shift_JIS) で出力する。
画面への表示だけでなく、リダイレクトやパイプで受け取る場合も同じで、`pdfconv` 経由でも変わらない。

- cmd の `> log.txt` で保存したファイルは、コンソールのコードページになる
- PowerShell でリダイレクトした場合は、PowerShell が受け取った文字を自身の文字コードで保存する
- コードページで表せない文字 (ファイル名の絵文字など) は、`?` などに置き換わる。そのまま出力するには、`chcp 65001` でコンソールを UTF-8 に切り替えてから実行する (出力も BOM なしの UTF-8 になる)

### 終了コード

| コード | 意味 |
| :--- | :--- |
| `0` | 成功 |
| `1` | 変換エラー |
| `2` | 引数エラー |

複数ファイルの変換では、一部のファイルが失敗しても残りの変換を続ける。1 件でも失敗すると (入力ファイルが見つからない場合を含む)、終了コードは `1` になる。

`--pages` の書式の誤りと `--resolution` の不正な値は、変換を始めずに引数エラーになる。
文書のページ数を超える `--pages` の指定は、文書を開くまで分からないため変換エラーになる。

変換中に Ctrl+C を押すと、実行中の Word / LibreOffice を終了し、一時ファイルを削除してから終了コード `1` で終了する。
Word が応答しない場合は、終了までに 15 秒ほどかかることがある。

## コンソールから実行する (pdfconv)

本体 (`PDF Converter.exe`) は Windows アプリ (GUI サブシステム) のため、cmd や PowerShell は変換の終了を待たずに次のコマンドへ進む。
そのまま実行すると `%ERRORLEVEL%` / `$LASTEXITCODE` に終了コードは入らず、標準出力のリダイレクトや標準入力のパイプも本体へ届かない。

インストール先には、コンソール用の起動プログラム `pdfconv.exe` を同梱している。
`pdfconv.exe` は引数をそのまま本体へ渡し、変換の終了を待って終了コードを返す。標準入力・標準出力・標準エラーも本体へ中継する。
オプションと終了コードは本体と同じ。

```powershell
# PowerShell: 終了を待ち、$LASTEXITCODE に終了コードが入る
& "$env:LOCALAPPDATA\Programs\PDF Converter\pdfconv.exe" -o "C:\out" "report.pdf"
$LASTEXITCODE

# 出力をファイルへリダイレクトできる
& "$env:LOCALAPPDATA\Programs\PDF Converter\pdfconv.exe" -o "C:\out" "report.pdf" *> "C:\out\log.txt"
```

```bat
rem cmd: 終了を待ち、%ERRORLEVEL% に終了コードが入る
"%LOCALAPPDATA%\Programs\PDF Converter\pdfconv.exe" -o "C:\out" "report.pdf"
echo %ERRORLEVEL%
```

ポータブル版では、展開したフォルダーの `pdfconv.exe` を指定する。

インストール先のフォルダーを `PATH` に追加すると、`pdfconv -o "C:\out" "report.pdf"` のように短く実行できる。
画面を開く通常の使い方には `PDF Converter.exe` を使う (`pdfconv.exe` は閉じるまで待つため、スクリプトからの実行向け)。

`pdfconv.exe` を使わずに本体を直接実行する場合は、終了を待つ起動方法で実行する。

```powershell
# PowerShell: Start-Process -Wait -PassThru で待ち、ExitCode を確認する
$p = Start-Process -FilePath ".\PDF Converter.exe" -ArgumentList '-o "C:\out" "report.pdf"' -Wait -PassThru
$p.ExitCode
```

```bat
rem cmd: start /wait で待つと、%ERRORLEVEL% に終了コードが入る
start /wait "" "PDF Converter.exe" -o "C:\out" "report.pdf"
echo %ERRORLEVEL%
```

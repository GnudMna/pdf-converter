# PDF Converter — 単体テストの実行スクリプト
#
# 最初に build.ps1 (復元・書式チェック・リビルド) を実行し、成功したらテスト実行ファイルを起動する。
# -Coverage のときはカバレッジも計測し、artifacts\coverage\ にレポートを出す。
#
# 必要環境:
#   - .NET SDK 11 以降 (dotnet CLI)
#
# 使用例:
#   .\test.ps1                  # Debug / x64 でビルドしてテスト実行
#   .\test.ps1 -Configuration Release
#   .\test.ps1 -Platform x86
#   .\test.ps1 -SkipRestore     # パッケージ復元をスキップ (build.ps1 へ渡す)
#   .\test.ps1 -SkipBuild       # ビルドを省略し、ビルド済みの出力でテストだけ実行
#   .\test.ps1 -Coverage        # カバレッジを計測して artifacts\coverage\ にレポートを出す
#   .\test.ps1 -NoPause         # 完了後のキー入力待ちを省略

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [ValidateSet('x64', 'x86')]
    [string] $Platform = 'x64',

    [switch] $SkipRestore,

    [switch] $SkipBuild,

    [switch] $Coverage,

    [switch] $NoPause,

    [string] $SolutionPath
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\common\build-common.ps1')

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$testExePath = Join-Path $repoRoot "src\PdfConverter.Tests\bin\$Platform\$Configuration\PdfConverter.Tests.exe"
$coverageDir = Join-Path $repoRoot 'artifacts\coverage'
$coverageSettingsPath = Join-Path $PSScriptRoot 'coverage.settings.xml'

function Assert-TestResultPassed {
    param(
        [Parameter(Mandatory = $true)]
        [string] $Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "テスト結果が見つかりません: $Path"
    }

    [xml] $result = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    $failed = 0
    $errors = 0
    foreach ($assembly in $result.assemblies.assembly) {
        $failed += [int] $assembly.failed
        $errors += [int] $assembly.errors
    }

    if ($failed -ne 0 -or $errors -ne 0) {
        throw "テストに失敗しました (失敗: $failed 件、エラー: $errors 件)"
    }
}

$shouldPauseOnExit = -not $NoPause -and (Test-DoubleClickLaunch)
$exitCode = 0

try {
    $dotnet = Find-DotNet
    Write-Host "dotnet: $dotnet"

    if (-not $SkipBuild) {
        # 子スクリプトの失敗は終了コードで受け取る (build.ps1 がエラーを表示済み)
        $buildArguments = @{ Configuration = $Configuration; Platform = $Platform; NoPause = $true }
        if ($SkipRestore) { $buildArguments.SkipRestore = $true }
        if ($SolutionPath) { $buildArguments.SolutionPath = $SolutionPath }

        $global:LASTEXITCODE = 0
        & (Join-Path $PSScriptRoot 'build.ps1') @buildArguments
        if ($LASTEXITCODE -ne 0) {
            throw 'ビルドに失敗したため、テストを実行しません'
        }

        Write-Host ''
    }

    if (-not (Test-Path -LiteralPath $testExePath)) {
        throw "テスト実行ファイルが見つかりません: $testExePath (-SkipBuild を付けずに実行するか、先に build.ps1 でビルドしてください)"
    }

    if ($Coverage) {
        # 計測・レポート生成のツールはリポジトリのツールマニフェスト (dotnet-tools.json) で版を固定している
        Write-Host 'ローカルツールを復元しています...'
        Push-Location $repoRoot
        try {
            & $dotnet tool restore
            if ($LASTEXITCODE -ne 0) {
                throw 'ローカルツールの復元に失敗しました'
            }

            if (Test-Path -LiteralPath $coverageDir) {
                Remove-Item -LiteralPath $coverageDir -Recurse -Force
            }

            # dotnet-coverage の終了コードは計測対象の終了コードを引き継がない場合があるため、テストの成否は結果の XML で判定する
            $coberturaPath = Join-Path $coverageDir 'coverage.cobertura.xml'
            $testResultPath = Join-Path $coverageDir 'test-results.xml'
            Write-Host '単体テストを実行し、カバレッジを計測しています...'
            & $dotnet dotnet-coverage collect --nologo --settings $coverageSettingsPath -f cobertura -o $coberturaPath $testExePath -result-xml $testResultPath
            $collectExitCode = $LASTEXITCODE

            Assert-TestResultPassed -Path $testResultPath
            if ($collectExitCode -ne 0) {
                throw "カバレッジの計測に失敗しました (終了コード: $collectExitCode)"
            }

            $reportDir = Join-Path $coverageDir 'report'
            & $dotnet reportgenerator "-reports:$coberturaPath" "-targetdir:$reportDir" '-reporttypes:Html;TextSummary' '-verbosity:Warning'
            if ($LASTEXITCODE -ne 0) {
                throw 'カバレッジレポートの生成に失敗しました'
            }
        }
        finally {
            Pop-Location
        }

        Write-Host ''
        Get-Content -LiteralPath (Join-Path $reportDir 'Summary.txt') -Encoding UTF8 | Select-Object -First 16 | ForEach-Object { Write-Host $_ }
        Write-Host "カバレッジレポート: $(Join-Path $reportDir 'index.html')"
    }
    else {
        Write-Host '単体テストを実行しています...'
        & $testExePath
        if ($LASTEXITCODE -ne 0) {
            throw "テストに失敗しました (終了コード: $LASTEXITCODE)"
        }
    }

    Write-Host ''
    Write-Host 'ビルドとテストが正常に完了しました。'
}
catch {
    Write-Host ''
    Write-Host "エラー: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}
finally {
    if ($shouldPauseOnExit) {
        Wait-ForKeyPress
    }

    if ($exitCode -ne 0) {
        exit $exitCode
    }
}

# PDF Converter — ビルドスクリプト
#
# 必要環境:
#   - .NET SDK 11 以降 (dotnet CLI)
#
# 実行する項目:
#   1. NuGet パッケージの復元 (locked mode。packages.lock.json との食い違いをエラーにする)
#   2. 書式チェック (dotnet format whitespace。改行コード・インデント・文字コードなど .editorconfig の書式)
#   3. ソリューションのリビルド (コード解析の警告もエラー)
#
# 単体テストは test.ps1 で実行する (test.ps1 は最初にこのスクリプトを呼ぶため、通常は単独で実行しなくてよい)。
#
# 使用例:
#   .\build.ps1                  # Debug / x64 でビルド
#   .\build.ps1 -Configuration Release
#   .\build.ps1 -Platform x86
#   .\build.ps1 -SkipRestore     # パッケージ復元をスキップ
#   .\build.ps1 -NoPause         # 完了後のキー入力待ちを省略

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [ValidateSet('x64', 'x86')]
    [string] $Platform = 'x64',

    [switch] $SkipRestore,

    [switch] $NoPause,

    [string] $SolutionPath
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\common\build-common.ps1')

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$solutionPath = Resolve-SolutionPath -RepoRoot $repoRoot -PreferredPath $SolutionPath

$shouldPauseOnExit = -not $NoPause -and (Test-DoubleClickLaunch)
$exitCode = 0

try {
    $dotnet = Find-DotNet
    Write-Host "dotnet: $dotnet"

    if (-not $SkipRestore) {
        Restore-Packages -Path $solutionPath -Platform $Platform
    }

    Write-Host '書式をチェックしています...'
    Test-CodeFormat -RepoRoot $repoRoot

    Write-Host "ソリューションをビルドしています ($Configuration / $Platform)..."
    & $dotnet build $solutionPath -c $Configuration "-p:Platform=$Platform" --no-restore --no-incremental -v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw 'ビルドに失敗しました'
    }

    Write-Host ''
    Write-Host 'ビルドが正常に完了しました。'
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

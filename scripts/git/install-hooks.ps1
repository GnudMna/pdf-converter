# PDF Converter — Git フックの有効化スクリプト
#
# core.hooksPath を scripts/git/hooks に設定し、コミット・プッシュ時の品質チェックを有効にする。
# 無効にするときは uninstall-hooks.ps1 を使う。
#
# 必要環境:
#   - Git
#
# 使用例:
#   .\install-hooks.ps1
#   .\install-hooks.ps1 -NoPause         # 完了後のキー入力待ちを省略

[CmdletBinding()]
param(
    [switch] $NoPause
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\common\build-common.ps1')

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$hooksRelativePath = 'scripts/git/hooks'
$requiredHooks = @('pre-commit', 'pre-push')

$shouldPauseOnExit = -not $NoPause -and (Test-DoubleClickLaunch)
$exitCode = 0

try {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        throw 'git が見つかりません'
    }

    foreach ($hookName in $requiredHooks) {
        $hookPath = Join-Path $repoRoot "$hooksRelativePath/$hookName"
        if (-not (Test-Path -LiteralPath $hookPath)) {
            throw "フックが見つかりません: $hooksRelativePath/$hookName"
        }
    }

    $currentHooksPath = git -C $repoRoot config --get core.hooksPath
    # 未設定時の終了コード 1 は想定内のため、後続の判定に持ち込まない
    $global:LASTEXITCODE = 0
    if ($currentHooksPath -and $currentHooksPath -ne $hooksRelativePath) {
        throw "core.hooksPath が別の値に設定されています (現在: $currentHooksPath、期待: $hooksRelativePath)。解除する場合は git config --unset core.hooksPath を実行する"
    }

    git -C $repoRoot config core.hooksPath $hooksRelativePath
    if ($LASTEXITCODE -ne 0) {
        throw 'core.hooksPath の設定に失敗しました'
    }

    Write-Host 'Git フックを有効にしました。'
    Write-Host ''
    Write-Host "  core.hooksPath = $hooksRelativePath"
    Write-Host '  pre-commit: 書式チェック (check-pre-commit.ps1)'
    Write-Host '  pre-push:   test.ps1 (Debug / x64)'
    Write-Host ''
    Write-Host 'スキップ:'
    Write-Host '  PDF_CONVERTER_SKIP_HOOK=1'
    Write-Host '  git commit --no-verify / git push --no-verify'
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

# PDF Converter — Git フックの無効化スクリプト
#
# install-hooks.ps1 が設定した core.hooksPath を解除する。
#
# 必要環境:
#   - Git
#
# 使用例:
#   .\uninstall-hooks.ps1
#   .\uninstall-hooks.ps1 -NoPause       # 完了後のキー入力待ちを省略

[CmdletBinding()]
param(
    [switch] $NoPause
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\common\build-common.ps1')

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$hooksRelativePath = 'scripts/git/hooks'

$shouldPauseOnExit = -not $NoPause -and (Test-DoubleClickLaunch)
$exitCode = 0

try {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        throw 'git が見つかりません'
    }

    $currentHooksPath = git -C $repoRoot config --get core.hooksPath
    $global:LASTEXITCODE = 0
    if (-not $currentHooksPath) {
        Write-Host 'core.hooksPath は設定されていません。'
    }
    elseif ($currentHooksPath -ne $hooksRelativePath) {
        throw "core.hooksPath がこのリポジトリのフックではありません (現在: $currentHooksPath、期待: $hooksRelativePath)。解除する場合は git config --unset core.hooksPath を実行する"
    }
    else {
        git -C $repoRoot config --unset core.hooksPath
        if ($LASTEXITCODE -ne 0) {
            throw 'core.hooksPath の解除に失敗しました'
        }

        Write-Host 'Git フックを無効にしました。'
    }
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

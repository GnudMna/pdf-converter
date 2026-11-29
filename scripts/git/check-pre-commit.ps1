# PDF Converter — pre-commit フック用の書式チェックスクリプト
#
# src\ 配下の C# ファイルが .editorconfig の書式 (dotnet format whitespace) に沿っているかを検証する。
# Git フック (scripts/git/hooks/pre-commit) から呼ばれる。手動でも実行できる。
#
# 必要環境:
#   - .NET SDK 11 以降 (dotnet CLI)
#
# 使用例:
#   .\check-pre-commit.ps1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

if ($env:PDF_CONVERTER_SKIP_HOOK -eq '1') {
    Write-Host 'note: pre-commit をスキップしました (PDF_CONVERTER_SKIP_HOOK=1)'
    exit 0
}

. (Join-Path $PSScriptRoot '..\common\build-common.ps1')

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')

Write-Host 'pre-commit: 書式を検証しています...'
try {
    Test-CodeFormat -RepoRoot $repoRoot
}
catch {
    Write-Host ''
    Write-Host "エラー: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host '  スキップ: git commit --no-verify'
    exit 1
}

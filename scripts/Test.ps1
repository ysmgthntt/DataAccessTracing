[CmdletBinding(DefaultParameterSetName = 'Test')]
param(
    [ValidateSet('All', 'Net11', 'Net472', 'NetStandard', 'Net35')]
    [string] $Target,

    [Parameter(ParameterSetName = 'Class', Mandatory)]
    [string] $Class,

    [Parameter(ParameterSetName = 'Method', Mandatory)]
    [string] $Method,

    [Parameter(ParameterSetName = 'Build', Mandatory)]
    [switch] $BuildOnly,

    [switch] $Restore
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (!$Target) {
    $Target = if ($Class -or $Method) { 'Net11' } else { 'All' }
}

# Git Bash などから起動すると既定が Shift_JIS になり、dotnet の UTF-8 出力が文字化けするため固定する。
$originalEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $rootPattern = [regex]::Escape("$PWD\")

    # 絶対パスをリポジトリからの相対パスにし、規則の説明 URL を除き、同じ警告・エラーを 1 回にする。
    # ビルドはまとめとターゲットフレームワークごとに、format はファイルをリンクするプロジェクトごとに同じ行を出すため、
    # 行末のプロジェクト名を除いた内容で重複を判定する（残す行のプロジェクト名は最初の 1 つ）。
    function Compress-Diagnostics([string[]] $Lines, [switch] $RemoveProject) {
        $seen = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($line in $Lines) {
            $line = $line -replace $rootPattern, '' -replace ' \(https://[^)]+\)', ''
            $withoutProject = $line -replace ' \[[^\]]+\]$', ''
            if ($line -match ': (warning|error) ' -and !$seen.Add($withoutProject)) {
                continue
            }
            if ($RemoveProject) { $withoutProject } else { $line }
        }
    }

    $build = @('build', '--nologo', '-v', 'q')
    $test = @('test', '--no-build', '--no-ansi', '--no-progress')
    if (!$Restore) {
        $build += '--no-restore'
    }

    if ($Target -eq 'All') {
        # 最終確認用。ビルド済みだとコンパイルが省略されて警告が表示されないため、リビルドする。
        $build += '--no-incremental'
    }
    else {
        # プロジェクト名と、複数ターゲットのプロジェクトで選ぶフレームワーク
        $projects = @{
            Net11       = 'DataAccessTracing.Tests', 'net11.0'
            Net472      = 'DataAccessTracing.Tests', 'net472'
            NetStandard = 'DataAccessTracing.Tests.NetStandard', $null
            Net35       = 'DataAccessTracing.Tests.Net35', $null
        }
        $name, $framework = $projects[$Target]
        $project = "tests/$name/$name.csproj"
        $build += @($project, '/clp:ErrorsOnly')
        $test += @('--project', $project)
        if ($framework) {
            $build += @('-f', $framework)
            $test += @('-f', $framework)
        }
    }

    if ($Class) {
        $test += @('--filter-class', "*$Class")
    }
    if ($Method) {
        $test += @('--filter-method', "*$Method")
    }

    Compress-Diagnostics @(dotnet @build)
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    $formatCode = 0
    if ($Target -eq 'All') {
        # 最終確認では .editorconfig との差分も確認する。差分があってもテストは続ける。
        # format は診断を標準エラーに出す。Windows PowerShell 5.1 では Stop のまま 2>&1 で受け取ると例外になるため、
        # このスコープだけ Continue にする。
        $formatOutput = & {
            $ErrorActionPreference = 'Continue'
            @(dotnet format DataAccessTracing.slnx --verify-no-changes --no-restore -v q 2>&1)
        }
        $formatCode = $LASTEXITCODE
        switch ($formatCode) {
            0 {
                'dotnet format: 差分なし'
            }
            2 {
                'dotnet format: 差分あり'
                Compress-Diagnostics $formatOutput -RemoveProject
            }
            default {
                # 差分の確認以前の失敗（ソリューションの読み込み失敗など）。原因の調査のため出力を削らない。
                "dotnet format: 実行に失敗しました（終了コード $formatCode）"
                $formatOutput -replace $rootPattern, ''
            }
        }
    }

    if ($BuildOnly) {
        exit $formatCode
    }

    $output = @(dotnet @test)
    $code = $LASTEXITCODE

    # 成功時は、最後の概要だけを残す（進行状況や testcontainers のログは不要なため）。
    # 失敗時は、Docker 関連の障害の調査にも必要なため、ログをすべて残す。
    if ($code -eq 0) {
        $summary = [array]::FindLastIndex([string[]]$output, [Predicate[string]] { param($line) $line -match '^(テストの実行の概要|Test run summary)' })
        if ($summary -ge 0) {
            $output = $output[$summary..($output.Count - 1)]
        }
    }

    $output -replace $rootPattern, ''
    if ($code -eq 0) {
        $code = $formatCode
    }
    exit $code
}
finally {
    Pop-Location
    [Console]::OutputEncoding = $originalEncoding
}

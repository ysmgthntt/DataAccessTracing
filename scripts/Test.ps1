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

    dotnet @build
    if ($LASTEXITCODE -ne 0 -or $BuildOnly) {
        exit $LASTEXITCODE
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

    $output -replace [regex]::Escape("$PWD\"), ''
    exit $code
}
finally {
    Pop-Location
    [Console]::OutputEncoding = $originalEncoding
}

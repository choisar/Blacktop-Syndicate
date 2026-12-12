<#
.SYNOPSIS
    Blacktop Syndicate automated evaluation harness (Architecture Guardrails + Headless .NET Tests + Unity CLI Pipeline Console/PlayMode Gate).

.DESCRIPTION
    Runs deterministic evaluation gates for hill-climbing iterations and agent verification:
      1. Static architecture & cleanliness guardrails (ARCH-01, PHYS-01)
      2. Headless .NET Release build (/warnaserror) & xUnit test suite with locale-independent TRX parsing
      3. Official Unity CLI (com.unity.pipeline) Editor status, optional script recompile, console error gate, and optional Play Mode smoke / Game View capture

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label baseline
    powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label iter-01 -SkipUnity
    powershell -ExecutionPolicy Bypass -File scripts/run_eval.ps1 -Label iter-02 -Recompile -PlayModeSmoke -CaptureGameView
#>

[CmdletBinding()]
param(
    [string]$Label = "eval",
    [string]$UnityProjectPath = "unity",
    [string]$OutputDir = ".dotnet-build/eval",
    [switch]$SkipDotnet,
    [switch]$SkipUnity,
    [switch]$Recompile,
    [switch]$PlayModeSmoke,
    [switch]$CaptureGameView,
    [int]$PlayModeSeconds = 3,
    [int]$RecompileTimeoutSeconds = 120
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$ResolvedUnityPath = if ([System.IO.Path]::IsPathRooted($UnityProjectPath)) {
    $UnityProjectPath
} else {
    Join-Path $RepoRoot $UnityProjectPath
}
$ResolvedOutputDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir
} else {
    Join-Path $RepoRoot $OutputDir
}

if (-not (Test-Path $ResolvedOutputDir)) {
    New-Item -ItemType Directory -Path $ResolvedOutputDir -Force | Out-Null
}

$Timestamp = (Get-Date).ToUniversalTime().ToString("yyyyMMdd_HHmmss")
$SafeLabel = ($Label -replace '[^a-zA-Z0-9_\-]', '_')
$RunStartedUtc = (Get-Date).ToUniversalTime().ToString("o")

function Invoke-NativeCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $lines = & $FilePath @Arguments 2>&1 | ForEach-Object { $_.ToString() }
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }

    $raw = ($lines -join [Environment]::NewLine).Trim()
    return [pscustomobject]@{
        ExitCode  = $exitCode
        RawOutput = $raw
        Lines     = @($lines)
    }
}

function Try-ParseJson {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $null
    }

    # Try full text first
    try {
        return ($Text | ConvertFrom-Json)
    } catch {
    }

    # Fallback: extract JSON object/array substring if banner lines precede/follow JSON
    $firstBrace = $Text.IndexOf('{')
    $lastBrace = $Text.LastIndexOf('}')
    if ($firstBrace -ge 0 -and $lastBrace -gt $firstBrace) {
        $candidate = $Text.Substring($firstBrace, $lastBrace - $firstBrace + 1)
        try {
            return ($candidate | ConvertFrom-Json)
        } catch {
        }
    }

    return $null
}

function Get-NestedPropertyValue {
    param(
        [object]$Object,
        [string[]]$CandidatePaths
    )

    if ($null -eq $Object) {
        return $null
    }

    foreach ($path in $CandidatePaths) {
        $curr = $Object
        $found = $true
        foreach ($segment in $path.Split('.')) {
            if ($null -eq $curr) {
                $found = $false
                break
            }
            $prop = $curr.PSObject.Properties[$segment]
            if ($null -eq $prop) {
                $found = $false
                break
            }
            $curr = $prop.Value
        }
        if ($found) {
            return $curr
        }
    }

    return $null
}

function Invoke-UnityCommandJson {
    param(
        [Parameter(Mandatory = $true)][string]$ProjectPath,
        [Parameter(Mandatory = $true)][string[]]$CommandArgs
    )

    $allArgs = @("command", "--project-path", $ProjectPath) + $CommandArgs + @("--format", "json", "--no-banner", "--non-interactive")
    $res = Invoke-NativeCommand -FilePath "unity" -Arguments $allArgs
    $parsed = Try-ParseJson -Text $res.RawOutput
    return [pscustomobject]@{
        ExitCode  = $res.ExitCode
        RawOutput = $res.RawOutput
        Json      = $parsed
    }
}

# ============================================================================
# Stage 1: Static Architecture & Cleanliness Guardrails (ARCH-01, PHYS-01)
# ============================================================================
Write-Host "=== [1/3] Static Architecture & Cleanliness Guardrails ===" -ForegroundColor Cyan

$guardrailFailures = New-Object System.Collections.Generic.List[string]

$asmdefPath = Join-Path $RepoRoot "core\Runtime\Blacktop.Core.asmdef"
if (-not (Test-Path $asmdefPath)) {
    $guardrailFailures.Add("Missing core/Runtime/Blacktop.Core.asmdef")
} else {
    $asmdef = Get-Content -Raw -Path $asmdefPath | ConvertFrom-Json
    if (-not $asmdef.noEngineReferences) {
        $guardrailFailures.Add("Blacktop.Core.asmdef must enforce noEngineReferences: true (ARCH-01)")
    }
}

$coreBin = Join-Path $RepoRoot "core\bin"
$coreObj = Join-Path $RepoRoot "core\obj"
if (Test-Path $coreBin) { $guardrailFailures.Add("core/bin exists on disk (violates Directory.Build.props isolation)") }
if (Test-Path $coreObj) { $guardrailFailures.Add("core/obj exists on disk (violates Directory.Build.props isolation)") }

$coreRuntimeDir = Join-Path $RepoRoot "core\Runtime"
if (Test-Path $coreRuntimeDir) {
    $coreCsFiles = Get-ChildItem -Path $coreRuntimeDir -Filter "*.cs" -Recurse -File
    foreach ($f in $coreCsFiles) {
        $text = Get-Content -Raw -Path $f.FullName
        if ($text -match 'using\s+UnityEngine' -or $text -match '\bMonoBehaviour\b') {
            $guardrailFailures.Add("Unity reference found in core file: $($f.FullName)")
        }
    }
}

$corePhysicsDir = Join-Path $RepoRoot "core\Runtime\Physics"
if (Test-Path $corePhysicsDir) {
    $physicsFiles = Get-ChildItem -Path $corePhysicsDir -Filter "*.cs" -Recurse -File
    foreach ($f in $physicsFiles) {
        $text = Get-Content -Raw -Path $f.FullName
        if ($text -match '\bProfileId\b' -or $text -match '\bCompetitiveId\b' -or $text -match '\bStreetActionId\b') {
            $guardrailFailures.Add("Profile/mode identifier found in physics solver file: $($f.FullName)")
        }
    }
}

$guardrailPassed = ($guardrailFailures.Count -eq 0)
if ($guardrailPassed) {
    Write-Host "PASS: Architecture and workspace cleanliness guardrails." -ForegroundColor Green
} else {
    Write-Host "FAIL: Architecture guardrails failed:" -ForegroundColor Red
    foreach ($msg in $guardrailFailures) {
        Write-Host "  - $msg" -ForegroundColor Red
    }
}

# ============================================================================
# Stage 2: Headless .NET Build & Test Suite
# ============================================================================
$dotnetStage = [ordered]@{
    status          = "skipped"
    passed          = $true
    buildExitCode   = $null
    testExitCode    = $null
    totalTests      = 0
    passedTests     = 0
    failedTests     = 0
    skippedTests    = 0
    durationSeconds = 0.0
    trxPath         = $null
    errorSummary    = $null
}

if (-not $SkipDotnet) {
    Write-Host ""
    Write-Host "=== [2/3] Headless .NET Build & Tests (Release) ===" -ForegroundColor Cyan

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $slnPath = Join-Path $RepoRoot "BlacktopSyndicate.sln"
    $trxFileName = "eval_${Timestamp}_${SafeLabel}.trx"
    $trxFullPath = Join-Path $ResolvedOutputDir $trxFileName

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
    $env:DOTNET_NOLOGO = "1"
    if ([string]::IsNullOrWhiteSpace($env:DOTNET_ROLL_FORWARD)) {
        $env:DOTNET_ROLL_FORWARD = "Major"
    }

    $buildRes = Invoke-NativeCommand -FilePath "dotnet" -Arguments @(
        "build", $slnPath,
        "--configuration", "Release",
        "--nologo",
        "/warnaserror"
    )
    $dotnetStage.buildExitCode = $buildRes.ExitCode

    if ($buildRes.ExitCode -ne 0) {
        $sw.Stop()
        $dotnetStage.status = "failed_build"
        $dotnetStage.passed = $false
        $dotnetStage.durationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
        $dotnetStage.errorSummary = $buildRes.RawOutput
        Write-Host "FAIL: dotnet build failed (exit $($buildRes.ExitCode))." -ForegroundColor Red
        Write-Host $buildRes.RawOutput
    } else {
        $testRes = Invoke-NativeCommand -FilePath "dotnet" -Arguments @(
            "test", $slnPath,
            "--configuration", "Release",
            "--no-build",
            "--nologo",
            "--results-directory", $ResolvedOutputDir,
            "--logger", "trx;LogFileName=$trxFileName"
        )
        $sw.Stop()
        $dotnetStage.testExitCode = $testRes.ExitCode
        $dotnetStage.durationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)

        if (Test-Path $trxFullPath) {
            $dotnetStage.trxPath = $trxFullPath
            [xml]$trxXml = Get-Content -Raw -Path $trxFullPath
            $counters = $trxXml.TestRun.ResultSummary.Counters
            if ($null -ne $counters) {
                $dotnetStage.totalTests = [int]$counters.total
                $dotnetStage.passedTests = [int]$counters.passed
                $dotnetStage.failedTests = [int]$counters.failed
                $dotnetStage.skippedTests = [int]$counters.total - [int]$counters.executed
            }
        }

        if ($testRes.ExitCode -eq 0 -and $dotnetStage.failedTests -eq 0 -and $dotnetStage.totalTests -gt 0) {
            $dotnetStage.status = "passed"
            $dotnetStage.passed = $true
            Write-Host ("PASS: dotnet test ({0}/{1} passed, 0 failed, {2}s)." -f $dotnetStage.passedTests, $dotnetStage.totalTests, $dotnetStage.durationSeconds) -ForegroundColor Green
        } else {
            $dotnetStage.status = "failed_tests"
            $dotnetStage.passed = $false
            $dotnetStage.errorSummary = $testRes.RawOutput
            Write-Host ("FAIL: dotnet test exited {0} ({1}/{2} passed, {3} failed)." -f $testRes.ExitCode, $dotnetStage.passedTests, $dotnetStage.totalTests, $dotnetStage.failedTests) -ForegroundColor Red
            Write-Host $testRes.RawOutput
        }
    }
} else {
    Write-Host ""
    Write-Host "=== [2/3] Headless .NET Build & Tests (SKIPPED) ===" -ForegroundColor Yellow
}

# ============================================================================
# Stage 3: Unity CLI (com.unity.pipeline) Status, Recompile & Console Gate
# ============================================================================
$unityStage = [ordered]@{
    status            = "skipped"
    passed            = $true
    cliVersion        = $null
    projectPath       = $ResolvedUnityPath
    editorStatus      = $null
    recompiled        = $false
    recompileStatus   = $null
    consoleErrors     = $null
    compilationFailed = $null
    playModeSmoke     = $false
    capturePath       = $null
    errors            = @()
    errorSummary      = $null
}

if (-not $SkipUnity) {
    Write-Host ""
    Write-Host "=== [3/3] Unity CLI (com.unity.pipeline) Gate ===" -ForegroundColor Cyan

    $unityCmd = Get-Command "unity" -ErrorAction SilentlyContinue
    if ($null -eq $unityCmd) {
        $unityStage.status = "failed_cli_missing"
        $unityStage.passed = $false
        $unityStage.errorSummary = "Unity CLI ('unity') was not found on PATH. Install via 'winget install Unity.CLI' or pass -SkipUnity."
        Write-Host "FAIL: $($unityStage.errorSummary)" -ForegroundColor Red
    } else {
        $verRes = Invoke-NativeCommand -FilePath "unity" -Arguments @("--version", "--no-banner")
        $unityStage.cliVersion = $verRes.RawOutput

        $edRes = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("editor", "status")
        if ($edRes.ExitCode -ne 0) {
            $unityStage.status = "failed_editor_unreachable"
            $unityStage.passed = $false
            $unityStage.errorSummary = "Unity Editor Pipeline server is unreachable for '$ResolvedUnityPath'. Open it with 'unity open ./unity --until-ready' or pass -SkipUnity. Details: $($edRes.RawOutput)"
            Write-Host "FAIL: $($unityStage.errorSummary)" -ForegroundColor Red
        } else {
            $edState = Get-NestedPropertyValue -Object $edRes.Json -CandidatePaths @("status", "result.status", "data.status", "state", "result.state")
            $unityStage.editorStatus = if ($null -ne $edState) { $edState.ToString() } else { "connected" }

            if ($unityStage.editorStatus -eq "blocked_by_dialog") {
                $unityStage.status = "failed_blocked_by_dialog"
                $unityStage.passed = $false
                $unityStage.errorSummary = "Unity Editor is blocked by a modal dialog: $($edRes.RawOutput)"
                Write-Host "FAIL: $($unityStage.errorSummary)" -ForegroundColor Red
            } else {
                $unityOk = $true

                # Optional script recompile
                if ($Recompile) {
                    Write-Host "Triggering Unity script recompile..." -ForegroundColor DarkCyan
                    $recompStart = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("script", "recompile")
                    $unityStage.recompiled = $true
                    if ($recompStart.ExitCode -ne 0) {
                        $unityOk = $false
                        $unityStage.recompileStatus = "trigger_failed"
                        $unityStage.errorSummary = "script recompile failed: $($recompStart.RawOutput)"
                    } else {
                        $deadline = (Get-Date).AddSeconds($RecompileTimeoutSeconds)
                        $finalRecompState = "timeout"
                        while ((Get-Date) -lt $deadline) {
                            Start-Sleep -Seconds 2
                            $poll = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("script", "recompile_status")
                            if ($poll.ExitCode -ne 0 -or $null -eq $poll.Json) {
                                # Transient domain-reload disconnect is expected
                                continue
                            }
                            $st = Get-NestedPropertyValue -Object $poll.Json -CandidatePaths @("status", "result.status", "data.status", "state", "result.state")
                            $failedFlag = Get-NestedPropertyValue -Object $poll.Json -CandidatePaths @("failed", "result.failed", "data.failed")
                            if ($failedFlag -eq $true) {
                                $finalRecompState = "failed"
                                $unityOk = $false
                                $unityStage.errorSummary = "Unity script compilation failed: $($poll.RawOutput)"
                                break
                            }
                            if ($st -in @("completed", "up_to_date", "idle")) {
                                $finalRecompState = $st
                                break
                            }
                        }
                        $unityStage.recompileStatus = $finalRecompState
                        if ($finalRecompState -eq "timeout") {
                            $unityOk = $false
                            $unityStage.errorSummary = "Timed out waiting for Unity script recompile ($RecompileTimeoutSeconds s)."
                        }
                    }
                }

                # Optional Play Mode smoke test (always restores stopped state in finally)
                if ($unityOk -and $PlayModeSmoke) {
                    Write-Host "Running Play Mode smoke check ($PlayModeSeconds s)..." -ForegroundColor DarkCyan
                    $pmStart = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("editor.playmode", "start")
                    if ($pmStart.ExitCode -ne 0) {
                        $unityOk = $false
                        $unityStage.errorSummary = "Failed to enter Play Mode: $($pmStart.RawOutput)"
                    } else {
                        $unityStage.playModeSmoke = $true
                        try {
                            Start-Sleep -Seconds $PlayModeSeconds
                            if ($CaptureGameView) {
                                $capPath = Join-Path $ResolvedOutputDir "gameview_${Timestamp}_${SafeLabel}.png"
                                $capRes = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("capture", "game_view", "--output-path", $capPath)
                                if ($capRes.ExitCode -eq 0) {
                                    $unityStage.capturePath = $capPath
                                }
                            }
                        } finally {
                            $null = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("editor.playmode", "stop")
                            Start-Sleep -Seconds 1
                        }
                    }
                } elseif ($unityOk -and $CaptureGameView) {
                    $capPath = Join-Path $ResolvedOutputDir "gameview_${Timestamp}_${SafeLabel}.png"
                    $capRes = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("capture", "game_view", "--output-path", $capPath)
                    if ($capRes.ExitCode -eq 0) {
                        $unityStage.capturePath = $capPath
                    }
                }

                # Console status gate
                if ($unityOk) {
                    $conRes = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("console", "status")
                    if ($conRes.ExitCode -ne 0) {
                        $unityOk = $false
                        $unityStage.errorSummary = "console status failed: $($conRes.RawOutput)"
                    } else {
                        $errCount = Get-NestedPropertyValue -Object $conRes.Json -CandidatePaths @(
                            "groundTruth.consoleErrors",
                            "result.groundTruth.consoleErrors",
                            "data.groundTruth.consoleErrors",
                            "consoleErrors",
                            "result.consoleErrors",
                            "errorCount",
                            "result.errorCount"
                        )
                        $compFailed = Get-NestedPropertyValue -Object $conRes.Json -CandidatePaths @(
                            "groundTruth.compilationFailed",
                            "result.groundTruth.compilationFailed",
                            "data.groundTruth.compilationFailed",
                            "compilationFailed",
                            "result.compilationFailed"
                        )

                        $unityStage.consoleErrors = if ($null -ne $errCount) { [int]$errCount } else { 0 }
                        $unityStage.compilationFailed = [bool]$compFailed

                        if ($unityStage.consoleErrors -gt 0 -or $unityStage.compilationFailed) {
                            $unityOk = $false
                            $errLogRes = Invoke-UnityCommandJson -ProjectPath $ResolvedUnityPath -CommandArgs @("console", "get", "--level", "error")
                            $unityStage.errors = @($errLogRes.RawOutput)
                            $unityStage.errorSummary = "Unity console reported $($unityStage.consoleErrors) error(s) (compilationFailed=$($unityStage.compilationFailed))."
                        }
                    }
                }

                if ($unityOk) {
                    $unityStage.status = "passed"
                    $unityStage.passed = $true
                    Write-Host ("PASS: Unity CLI ({0}) connected, consoleErrors=0, compilationFailed=False." -f $unityStage.cliVersion) -ForegroundColor Green
                } else {
                    $unityStage.status = "failed"
                    $unityStage.passed = $false
                    Write-Host "FAIL: $($unityStage.errorSummary)" -ForegroundColor Red
                }
            }
        }
    }
} else {
    Write-Host ""
    Write-Host "=== [3/3] Unity CLI (com.unity.pipeline) Gate (SKIPPED) ===" -ForegroundColor Yellow
}

# ============================================================================
# Final Report
# ============================================================================
$overallPassed = $guardrailPassed -and $dotnetStage.passed -and $unityStage.passed
$report = [ordered]@{
    label           = $Label
    timestampUtc    = $RunStartedUtc
    overallPassed   = $overallPassed
    guardrails      = [ordered]@{
        passed   = $guardrailPassed
        failures = @($guardrailFailures)
    }
    dotnet          = $dotnetStage
    unity           = $unityStage
}

$reportPath = Join-Path $ResolvedOutputDir "${Timestamp}_${SafeLabel}.json"
$latestPath = Join-Path $ResolvedOutputDir "latest.json"
$jsonText = $report | ConvertTo-Json -Depth 8
Set-Content -Path $reportPath -Value $jsonText -Encoding UTF8
Set-Content -Path $latestPath -Value $jsonText -Encoding UTF8

Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ("EVAL RESULT [{0}]: {1}" -f $Label, $(if ($overallPassed) { "PASS" } else { "FAIL" })) -ForegroundColor $(if ($overallPassed) { "Green" } else { "Red" })
Write-Host "Report: $reportPath"
Write-Host "========================================" -ForegroundColor Cyan

if ($overallPassed) {
    exit 0
} else {
    exit 1
}

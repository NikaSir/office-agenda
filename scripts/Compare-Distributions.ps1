$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class AgendaTrialWindow {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
'@

function Measure-Preview([string]$exe) {
    $info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $exe).Path)
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in '--preview-settings', 'panel', 'light') { $info.ArgumentList.Add($arg) }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $proc = [Diagnostics.Process]::Start($info)
    try {
        $err = $proc.StandardError.ReadToEndAsync()
        $line = $proc.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(25)).GetAwaiter().GetResult()
        $elapsed = $watch.Elapsed.TotalMilliseconds
        $handle = 0L
        if (![long]::TryParse($line, [ref]$handle) -or $handle -eq 0) { throw "Preview did not report a window: $line" }
        Start-Sleep -Milliseconds 500
        $proc.Refresh()
        $sample = [ordered]@{ ready_ms = [math]::Round($elapsed, 2); private_bytes = $proc.PrivateMemorySize64; working_set_bytes = $proc.WorkingSet64 }
        if (![AgendaTrialWindow]::PostMessage([IntPtr]$handle, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) -or !$proc.WaitForExit(5000)) { throw 'Preview did not close normally.' }
        if ($proc.ExitCode -ne 0) { throw "Preview exit $($proc.ExitCode): $($err.GetAwaiter().GetResult())" }
        return $sample
    } finally {
        if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }
        $proc.Dispose()
    }
}
function Measure-Percentile($samples, [string]$key, [double]$q) {
    $sorted = @($samples | ForEach-Object { $_[$key] } | Sort-Object)
    return $sorted[[math]::Max(0, [int][math]::Ceiling($q*$sorted.Count)-1)]
}
function Measure-Pack([string]$kind, [string]$dir) {
    $exe = Join-Path $dir 'OfficeAgenda.exe'
    $stage = Join-Path $env:RUNNER_TEMP "agenda-comparison-$kind"
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Copy-Item $exe, 'LICENSE', 'README.txt' -Destination $stage
    Copy-Item 'third-party' -Destination $stage -Recurse
    if ($kind -eq 'compact') {
        $readme = Join-Path $stage 'README.txt'
        $source = Get-Content $readme -Raw -Encoding utf8
        $source = $source.Replace('Переносимая сборка для Windows x64 со встроенной средой .NET 10.0.15 LTS', 'Компактная испытательная сборка Windows x64. В комплексе Office Tools поместите EXE в Apps/Office Agenda; прямой запуск использует соседнюю Runtime/dotnet/10.0.16-x64. Можно также запускать из Launcher с локальным Runtime либо с системной .NET Desktop Runtime 10 x64 (10.0.15+). SDK не требуется. Среда не устанавливается автоматически.')
        Set-Content $readme $source -Encoding utf8
    }
    $zip = if ($kind -eq "compact") {"comparison/OfficeAgenda_0.1.0-beta001_win-x64_compact.zip"} else {"comparison/OfficeAgenda_0.1.0_win-x64_$kind.zip"}
    Compress-Archive -Path "$stage/*" -DestinationPath $zip -CompressionLevel Optimal -Force
    $first = Measure-Preview $exe
    $warm = @(1..10 | ForEach-Object { Measure-Preview $exe })
    $summary = [ordered]@{}
    foreach ($key in 'ready_ms', 'private_bytes', 'working_set_bytes') {
        $summary[$key] = @{ p50 = (Measure-Percentile $warm $key 0.5); p95 = (Measure-Percentile $warm $key 0.95) }
    }
    return [ordered]@{ exe_bytes = (Get-Item $exe).Length; exe_sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash; zip_bytes = (Get-Item $zip).Length; zip_sha256 = (Get-FileHash $zip -Algorithm SHA256).Hash; distribution_bytes = (Get-ChildItem $stage -File -Recurse | Measure-Object Length -Sum).Sum; publish_files = @(Get-ChildItem $dir -File -Recurse | ForEach-Object { $_.FullName.Substring((Resolve-Path $dir).Path.Length + 1) }); first_observed_preview = $first; warm_preview_samples = $warm; warm_preview_summary = $summary }
}

New-Item -ItemType Directory comparison -Force | Out-Null
$standalone = Measure-Pack 'standalone' 'publish'
$compact = Measure-Pack 'compact' 'publish-compact'
if (@($compact.publish_files | Where-Object { $_ -ne 'OfficeAgenda.exe' }).Count -ne 0) { throw 'Unexpected compact publish files; review single-file packaging.' }
$runtimeConfig = 'source/bin/Release/net10.0-windows/win-x64/OfficeAgenda.runtimeconfig.json'
$config = Get-Content $runtimeConfig -Raw | ConvertFrom-Json -AsHashtable
if ($config.runtimeOptions.rollForward -ne 'LatestPatch') { throw 'Expected LatestPatch runtime policy.' }
$required = @($config.runtimeOptions.frameworks)
if ('Microsoft.WindowsDesktop.App' -notin $required.name -or 'Microsoft.NETCore.App' -notin $required.name) { throw 'Expected both desktop and core frameworks.' }
$installed = @(dotnet --list-runtimes)
$dotnetRoot = Split-Path (Get-Command dotnet).Source
$isolated = Join-Path $env:RUNNER_TEMP 'agenda-runtime-only'
New-Item -ItemType Directory -Path "$isolated/host", "$isolated/shared" -Force | Out-Null
Copy-Item "$dotnetRoot/host/fxr" "$isolated/host" -Recurse
$runtimeSizes = [ordered]@{}
foreach ($framework in $required) {
    $frameworkRoot = Join-Path "$dotnetRoot/shared" $framework.name
    $minimum = [version]$framework.version
    $selected = Get-ChildItem $frameworkRoot -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | Where-Object { $v = [version]$_.Name; $v.Major -eq $minimum.Major -and $v.Minor -eq $minimum.Minor -and $v -ge $minimum } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$selected) { throw "No compatible installed runtime for $($framework.name) $minimum" }
    $dest = Join-Path "$isolated/shared" $framework.name
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    Copy-Item $selected.FullName $dest -Recurse
    $runtimeSizes[$framework.name] = @{ version = $selected.Name; bytes = (Get-ChildItem $selected.FullName -Recurse -File | Measure-Object Length -Sum).Sum }
}
$oldRoot = $env:DOTNET_ROOT; $oldRootX64 = $env:DOTNET_ROOT_X64; $oldGui = $env:DOTNET_DISABLE_GUI_ERRORS
try {
    $env:DOTNET_ROOT = $isolated; $env:DOTNET_ROOT_X64 = $isolated; $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $runtimeOnly = Measure-Preview 'publish-compact/OfficeAgenda.exe'
    # Direct launch with the real Office Tools layout and no inherited DOTNET_ROOT.
    $relativeRoot = Join-Path $env:RUNNER_TEMP ('Office Tools relative-'+[Guid]::NewGuid().ToString('N'))
    $appDir = Join-Path $relativeRoot 'Apps/Office Agenda'
    $localRuntime = Join-Path $relativeRoot 'Runtime/dotnet/10.0.16-x64'
    New-Item -ItemType Directory -Force $appDir,(Split-Path $localRuntime) | Out-Null
    Copy-Item $isolated $localRuntime -Recurse
    Copy-Item 'publish-compact/OfficeAgenda.exe' $appDir
    $trace = Join-Path $relativeRoot 'host-trace.txt'
    $roots = @(Get-ChildItem Env: | Where-Object Name -Like 'DOTNET_ROOT*')
    try {
        $roots | ForEach-Object { Remove-Item -LiteralPath ('Env:'+ $_.Name) }
        $env:DOTNET_HOST_TRACE='1'; $env:DOTNET_HOST_TRACEFILE=$trace
        $relativePreview=Measure-Preview (Join-Path $appDir 'OfficeAgenda.exe')
        $traceText=Get-Content -LiteralPath $trace -Raw
        if($traceText -notmatch [regex]::Escape($localRuntime) -or $traceText -notmatch 'hostfxr.dll'){throw 'Relative local runtime not proven by host trace.'}
        $relativePreview['local_runtime']=$localRuntime
    } finally {
        Remove-Item Env:DOTNET_HOST_TRACE,Env:DOTNET_HOST_TRACEFILE -ErrorAction SilentlyContinue
        foreach($item in $roots){Set-Item -LiteralPath ('Env:'+ $item.Name) -Value $item.Value}
        Remove-Item -LiteralPath $relativeRoot -Recurse -Force
    }

    Move-Item "$isolated/shared/Microsoft.WindowsDesktop.App" "$isolated/desktop-disabled"
    $standaloneWithoutDesktop = Measure-Preview 'publish/OfficeAgenda.exe'
    $info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path 'publish-compact/OfficeAgenda.exe').Path)
    $info.UseShellExecute = $false; $info.RedirectStandardError = $true; $info.RedirectStandardOutput = $true
    $info.ArgumentList.Add('--preview-settings'); $info.ArgumentList.Add('panel')
    $proc = [Diagnostics.Process]::Start($info)
    try {
        $stderr = $proc.StandardError.ReadToEndAsync(); $stdout = $proc.StandardOutput.ReadToEndAsync()
        if (!$proc.WaitForExit(20000)) { throw 'Compact unexpectedly stayed running without Desktop Runtime.' }
        $diagnostic = $stderr.GetAwaiter().GetResult() + $stdout.GetAwaiter().GetResult()
        if ($proc.ExitCode -eq 0 -or $diagnostic -notmatch 'Microsoft.WindowsDesktop.App') { throw "Expected missing Desktop Runtime diagnostic: $diagnostic" }
        $missingDesktop = @{ exit_code = $proc.ExitCode; diagnostic = $diagnostic }
    } finally { if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }; $proc.Dispose() }
} finally { $env:DOTNET_ROOT = $oldRoot; $env:DOTNET_ROOT_X64 = $oldRootX64; $env:DOTNET_DISABLE_GUI_ERRORS = $oldGui }
$reduction = [math]::Round((1 - $compact.zip_bytes/$standalone.zip_bytes)*100, 2)
$result = [ordered]@{ commit = $env:GITHUB_SHA; version = '0.1.0'; method = 'Same runner and source; settings preview only, first observed (not OS cold), ten subsequent launches, memory 500ms after readiness; nearest-rank percentiles. ZIPs both Optimal compression.'; standalone = $standalone; compact = $compact; zip_reduction_percent = $reduction; size_goal_met = ($compact.zip_bytes -le 5000000 -or $reduction -ge 90); runtime_config = $config; runtime_list = $installed; selected_shared_runtimes = $runtimeSizes; compact_runtime_only_preview = $runtimeOnly; direct_relative_runtime_preview = $relativePreview; standalone_no_desktop_preview = $standaloneWithoutDesktop; missing_desktop = $missingDesktop; manual_acceptance = 'Pending: actual Outlook calendar, recurrence, conference links, tray, reminders, sessions, DPI/multi-monitor, rollback and normal startup/memory on Windows.' }
$result | ConvertTo-Json -Depth 20 | Set-Content comparison/measurements.json -Encoding utf8
Get-Content comparison/measurements.json

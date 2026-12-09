# Windows PowerShell 5.1 / PowerShell 7. Local relay only; no arbitrary GUI actions.
[CmdletBinding()]
param(
    [switch]$Run,
    [ValidateRange(15,1800)][int]$Seconds=60,
    [switch]$LaunchAndroid,
    [string]$ReportPath
)
$ErrorActionPreference='Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Run on the interactive Windows desktop.' }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]
$Scope=[System.Windows.Automation.TreeScope]::Descendants
$folder=Join-Path $env:LOCALAPPDATA 'Stream-sys32\diagnostics'
if (-not $ReportPath) { $ReportPath=Join-Path $folder ('relay-test-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'.json') }
$report=[ordered]@{schema=1; mode='preflight'; startedUtc=[DateTime]::UtcNow.ToString('o'); requestedSeconds=$Seconds; status='inconclusive'; reason=''; desktop=$null; androidBefore=$null; androidAfter=$null; events=@{}; metrics=@{}}
function Find-Window {
    $apps=@(Get-Process -Name Desktop -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -eq ('Stream-sys32 '+[char]0xB7+' Studio')})
    if ($apps.Count -ne 1) { throw 'Expected exactly one Stream-sys32 desktop main window.' }
    return $AE::FromHandle($apps[0].MainWindowHandle)
}
function Find-Control([string]$Id) {
    $root=Find-Window
    $cond=[System.Windows.Automation.PropertyCondition]::new($AE::AutomationIdProperty,$Id)
    $all=$root.FindAll($Scope,$cond)
    if ($all.Count -ne 1) { return $null }
    return $all.Item(0)
}
function Visible($element) {
    return ($null -ne $element -and $element.Current.IsEnabled -and -not $element.Current.IsOffscreen)
}
function Stress-Checked($element) {
    if ($null -eq $element) { return $false }
    return ($element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
}
function Start-Guard {
    $check=Find-Control 'RelayStressTest'
    $summary=Find-Control 'WorkflowSummary'
    $start=Find-Control 'StartButton'
    if (-not (Visible $check) -or -not (Stress-Checked $check) -or $null -eq $summary -or
        $summary.Current.IsOffscreen -or $summary.Current.Name -notmatch '^LOCAL STRESS TEST' -or
        -not (Visible $start) -or $start.Current.Name -ne 'Start stress test') {
        throw 'Open Go Live and manually verify Phone relay and the no-publishing stress checkbox. Start is blocked.'
    }
    return $start
}
function Android-State {
    if (-not (Get-Command adb -ErrorAction SilentlyContinue)) { return @{state='adb_missing'} }
    $state=(& adb get-state 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $state -ne 'device') { return @{state='one_authorized_device_required'} }
    $pkg=(& adb shell dumpsys package io.sys32.stream 2>$null | Out-String)
    $version=$null
    if ($pkg -match '(?m)^\s*versionName=([0-9]+\.[0-9]+\.[0-9]+)\s*$') { $version=$Matches[1] }
    $appPid=(& adb shell pidof io.sys32.stream 2>$null | Out-String).Trim()
    $services=(& adb shell dumpsys activity services io.sys32.stream 2>$null | Out-String)
    $thermal=(& adb shell dumpsys thermalservice 2>$null | Out-String)
    $thermalStatus=$null
    if ($thermal -match '(?im)^\s*(?:Thermal Status|mStatus):\s*([0-6])\s*$') { $thermalStatus=[int]$Matches[1] }
    return @{state='device'; appVersion=$version; appRunning=($appPid -match '^\d+(?:\s+\d+)*$'); relayServiceListed=($services -match 'io\.sys32\.stream/\.RelayService'); thermalStatus=$thermalStatus}
}
function Phone-Epoch {
    try {
        $raw=(& adb shell date +%s 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $raw -match '^\d{10}
    # Never export raw logs. Accept only fixed event names and finite numeric arrays.
    foreach ($file in @('native-engine.previous.jsonl','native-engine.jsonl')) {
        $path=Join-Path $folder $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        try {
            if ((Get-Item -LiteralPath $path).Length -gt 4194304) { continue }
            foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction Stop)) {
                try {
                    $e=$line | ConvertFrom-Json -ErrorAction Stop
                    if ($e.event -notmatch '^(session\.(begin|end|failed)|process\.sample|native\.(configuration|source\.mode|camera\.(ready|timing|failure|stop|layer(\.timing)?|stale)|display\.change|session\.(ready|stop)|group\.(first|timing|failure|mux\.failure|queue)|worker\.failure|audio\.(first|failure|discontinuity)|queue\.failure|mux\.failure|relay\.(stop|failure)|privacy\.transition|gpu\.(load|memory)|cadence\.change|gif\.ready|bitrate\.(auto|applied|failure)|scene\.transition|preview\.(sample|failure))|rtmp\.(connected|failure)|video\.live\.(failure|timing))$') { continue }
                    if ($e.run -notmatch '^[a-f0-9]{32}$' -or [DateTimeOffset]::Parse([string]$e.utc) -lt $Since) { continue }
                    $values=@($e.values)
                    if ($values.Count -gt 12 -or @($values | Where-Object {$_ -isnot [ValueType] -or $_ -is [bool] -or [double]::IsNaN([double]$_) -or [double]::IsInfinity([double]$_)}).Count) { continue }
                    [pscustomobject]@{utc=[DateTimeOffset]::Parse([string]$e.utc); run=$e.run; event=$e.event; values=$values}
                } catch { continue } # concurrent partial line; retry on next poll
            }
        } catch { continue }
    }
}
function Session-Events([DateTimeOffset]$Since) {
    $all=@(Read-Events $Since | Sort-Object utc)
    $begin=$all | Where-Object event -eq 'session.begin' | Select-Object -First 1
    if ($null -eq $begin) { return }
    $all | Where-Object {$_.run -eq $begin.run -and $_.utc -ge $begin.utc}
}
function Invoke-Stop {
    $stop=Find-Control 'StopButton'
    if ((Visible $stop) -and $stop.Current.Name -eq 'Stop stress test') {
        $stop.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    }
    return $false
}
$since=[DateTimeOffset]::UtcNow
$attempted=$false
$phoneSince=$null
$completedWindow=$false
$stopRequested=$false
try {
    $report.androidBefore=Android-State
    if ($LaunchAndroid) {
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion) { throw 'Install Android app and authorize exactly one device before launching.' }
        & adb shell am start -n io.sys32.stream/.MainActivity 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Android launch failed.' }
        Start-Sleep -Seconds 2
        $report.androidBefore=Android-State
    }
    $window=Find-Window
    $report.desktop=@{found=$true; stressReady=$false}
    try { $null=Start-Guard; $report.desktop.stressReady=$true } catch {}
    if (-not $Run) {
        $report.status='preflight'
        $report.reason='No stream started. Configure and pair devices manually, then run with -Run.'
    } else {
        $report.mode='local_relay'
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion -or -not $report.androidBefore.relayServiceListed) { throw 'Android relay service not detected. Start relay and pair manually.' }
        $start=Start-Guard
        $phoneSince=Phone-Epoch
        $since=[DateTimeOffset]::UtcNow
        $attempted=$true
        Write-Host 'Review and accept the native local-test confirmation manually, then focus the approved test app. The script will not approve generic dialogs.'
        $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $readyAt=$null
        $deadline=[DateTimeOffset]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Seconds 2
            $events=@(Session-Events $since)
            if ($events.event -contains 'rtmp.connected') { throw 'Unexpected publisher event; stop immediately.' }
            if ($events.event -contains 'session.failed' -or $events.event -contains 'session.end') { throw 'Session ended before completing the requested test.' }
            if (-not $readyAt -and $events.event -contains 'native.session.ready') {
                $readyAt=[DateTimeOffset]::UtcNow
                $deadline=$readyAt.AddSeconds($Seconds)
            }
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        if (-not $readyAt) { throw 'Native session readiness was not observed within 45 seconds.' }
        $completedWindow=$true
    }
} catch {
    $report.status='inconclusive'
    $report.reason='Preflight, readiness, or runtime check failed. Inspect local application UI; no credentials are included in this report.'
} finally {
    if ($attempted) {
        try {
            $stopRequested=Invoke-Stop
            $until=[DateTimeOffset]::UtcNow.AddSeconds(20)
            do {
                Start-Sleep -Seconds 1
                $events=@(Session-Events $since)
            } while ($events.event -notcontains 'session.end' -and [DateTimeOffset]::UtcNow -lt $until)
        } catch {}
        $events=@(Session-Events $since)
        foreach ($group in ($events | Group-Object event)) { $report.events[$group.Name]=$group.Count }
        $report.timeline=@($events | Select-Object -Last 5000)
        $cpu=@($events | Where-Object {$_.event -eq 'process.sample' -and $_.values.Count -ge 2})
        if ($cpu.Count) {
            $report.metrics.cpuMeanPercent=[math]::Round(($cpu | ForEach-Object {$_.values[0]} | Measure-Object -Average).Average,2)
            $report.metrics.peakWorkingSetMiB=[math]::Round(($cpu | ForEach-Object {$_.values[1]} | Measure-Object -Maximum).Maximum/1MB,2)
        }
        $timing=@($events | Where-Object {$_.event -eq 'native.group.timing' -and $_.values.Count -ge 12})
        $report.metrics.groups=@($timing | Group-Object {$_.values[0]} | ForEach-Object {
            @{index=[int]$_.Name; samples=$_.Count; meanFps=[math]::Round(($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Average).Average,2); minSampleFps=($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Minimum).Minimum; repeatedFrames=($_.Group | ForEach-Object {$_.values[11]} | Measure-Object -Sum).Sum}
        })
        $report.metrics.stopRequested=$stopRequested
        $report.phoneDiscards=@()
        if ($null -ne $phoneSince) {
            $until=[DateTimeOffset]::UtcNow.AddSeconds(10)
            $groupCount=@($timing | Group-Object {$_.values[0]}).Count
            do {
                $report.phoneDiscards=@(Phone-DiscardEvents $phoneSince)
                if ($report.phoneDiscards.Count -ge [Math]::Max(1,$groupCount)) { break }
                Start-Sleep -Seconds 1
            } while ([DateTimeOffset]::UtcNow -lt $until)
        }
        $report.metrics.phoneMediaConfirmed=($report.phoneDiscards.Count -gt 0 -and $report.phoneDiscards.Count -eq @($timing | Group-Object {$_.values[0]}).Count -and @($report.phoneDiscards | Where-Object {$_.video -le 0 -or $_.audio -le 0 -or $_.keyframes -le 0 -or $_.reason -in @(1,5,7)}).Count -eq 0)
        $faults=@($events | Where-Object {$_.event -match '(?:\.failure|\.failed|^rtmp\.)$' -or $_.event -eq 'rtmp.connected'})
        if ($faults.Count) { $report.status='fail'; $report.reason='Native failure or unexpected publishing event recorded.' }
        elseif ($completedWindow -and $stopRequested -and $events.event -contains 'session.end' -and $events.event -contains 'native.group.first' -and $events.event -contains 'native.audio.first' -and $timing.Count -gt 0 -and $report.metrics.phoneMediaConfirmed -and @($timing | Where-Object {$_.values[1] -le 0}).Count -eq 0) {
            $report.status='pass'; $report.reason='Local native pipeline stayed ready for requested interval with clean desktop end and phone media counters. Decoded media quality and target FPS still require separate validation.'
        } else {
            $report.status='inconclusive'; $report.reason='Missing complete session evidence. Verify relay, foreground approved app, native diagnostics and stop state manually.'
        }
    }
    try { $report.androidAfter=Android-State } catch {}
    $report.finishedUtc=[DateTime]::UtcNow.ToString('o')
    $out=Split-Path -Parent ([IO.Path]::GetFullPath($ReportPath))
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    $report | ConvertTo-Json -Depth 8
}
if ($Run -and $report.status -ne 'pass') { exit 1 }
) { return [long]$raw }
    } catch {}
    return $null
}
function Phone-DiscardEvents($Since) {
    if ($null -eq $Since) { return }
    try {
        $lines=@(& adb logcat -d -v epoch -t 2000 -s 'SS32Native:I' '*:S' 2>$null)
        if ($LASTEXITCODE -ne 0) { return }
        $starts=@{}
        foreach ($line in $lines) {
            if ($line -match '^\s*(\d+)(?:\.\d+)?\s+\d+\s+\d+\s+I\s+SS32Native\s*:\s*discard\.begin\s+(\d+)\s*
    # Never export raw logs. Accept only fixed event names and finite numeric arrays.
    foreach ($file in @('native-engine.previous.jsonl','native-engine.jsonl')) {
        $path=Join-Path $folder $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        try {
            if ((Get-Item -LiteralPath $path).Length -gt 4194304) { continue }
            foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction Stop)) {
                try {
                    $e=$line | ConvertFrom-Json -ErrorAction Stop
                    if ($e.event -notmatch '^(session\.(begin|end|failed)|process\.sample|native\.(configuration|source\.mode|camera\.(ready|timing|failure|stop|layer|stale)|session\.(ready|stop)|group\.(first|timing|failure|mux\.failure|queue)|worker\.failure|audio\.(first|failure|discontinuity)|queue\.failure|mux\.failure|relay\.(stop|failure)|privacy\.transition|gpu\.(load|memory)|cadence\.change|scene\.transition|preview\.(sample|failure))|rtmp\.(connected|failure)|video\.live\.(failure|timing))$') { continue }
                    if ($e.run -notmatch '^[a-f0-9]{32}$' -or [DateTimeOffset]::Parse([string]$e.utc) -lt $Since) { continue }
                    $values=@($e.values)
                    if ($values.Count -gt 12 -or @($values | Where-Object {$_ -isnot [ValueType] -or $_ -is [bool] -or [double]::IsNaN([double]$_) -or [double]::IsInfinity([double]$_)}).Count) { continue }
                    [pscustomobject]@{utc=[DateTimeOffset]::Parse([string]$e.utc); run=$e.run; event=$e.event; values=$values}
                } catch { continue } # concurrent partial line; retry on next poll
            }
        } catch { continue }
    }
}
function Session-Events([DateTimeOffset]$Since) {
    $all=@(Read-Events $Since | Sort-Object utc)
    $begin=$all | Where-Object event -eq 'session.begin' | Select-Object -First 1
    if ($null -eq $begin) { return }
    $all | Where-Object {$_.run -eq $begin.run -and $_.utc -ge $begin.utc}
}
function Invoke-Stop {
    $stop=Find-Control 'StopButton'
    if ((Visible $stop) -and $stop.Current.Name -eq 'Stop stress test') {
        $stop.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    }
    return $false
}
$since=[DateTimeOffset]::UtcNow
$attempted=$false
$completedWindow=$false
$stopRequested=$false
try {
    $report.androidBefore=Android-State
    if ($LaunchAndroid) {
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion) { throw 'Install Android app and authorize exactly one device before launching.' }
        & adb shell am start -n io.sys32.stream/.MainActivity 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Android launch failed.' }
        Start-Sleep -Seconds 2
        $report.androidBefore=Android-State
    }
    $window=Find-Window
    $report.desktop=@{found=$true; stressReady=$false}
    try { $null=Start-Guard; $report.desktop.stressReady=$true } catch {}
    if (-not $Run) {
        $report.status='preflight'
        $report.reason='No stream started. Configure and pair devices manually, then run with -Run.'
    } else {
        $report.mode='local_relay'
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion -or -not $report.androidBefore.relayServiceListed) { throw 'Android relay service not detected. Start relay and pair manually.' }
        $start=Start-Guard
        $since=[DateTimeOffset]::UtcNow
        $attempted=$true
        Write-Host 'Review and accept the native local-test confirmation manually, then focus the approved test app. The script will not approve generic dialogs.'
        $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $readyAt=$null
        $deadline=[DateTimeOffset]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Seconds 2
            $events=@(Session-Events $since)
            if ($events.event -contains 'rtmp.connected') { throw 'Unexpected publisher event; stop immediately.' }
            if ($events.event -contains 'session.failed' -or $events.event -contains 'session.end') { throw 'Session ended before completing the requested test.' }
            if (-not $readyAt -and $events.event -contains 'native.session.ready') {
                $readyAt=[DateTimeOffset]::UtcNow
                $deadline=$readyAt.AddSeconds($Seconds)
            }
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        if (-not $readyAt) { throw 'Native session readiness was not observed within 45 seconds.' }
        $completedWindow=$true
    }
} catch {
    $report.status='inconclusive'
    $report.reason='Preflight, readiness, or runtime check failed. Inspect local application UI; no credentials are included in this report.'
} finally {
    if ($attempted) {
        try {
            $stopRequested=Invoke-Stop
            $until=[DateTimeOffset]::UtcNow.AddSeconds(20)
            do {
                Start-Sleep -Seconds 1
                $events=@(Session-Events $since)
            } while ($events.event -notcontains 'session.end' -and [DateTimeOffset]::UtcNow -lt $until)
        } catch {}
        $events=@(Session-Events $since)
        foreach ($group in ($events | Group-Object event)) { $report.events[$group.Name]=$group.Count }
        $cpu=@($events | Where-Object {$_.event -eq 'process.sample' -and $_.values.Count -ge 2})
        if ($cpu.Count) {
            $report.metrics.cpuMeanPercent=[math]::Round(($cpu | ForEach-Object {$_.values[0]} | Measure-Object -Average).Average,2)
            $report.metrics.peakWorkingSetMiB=[math]::Round(($cpu | ForEach-Object {$_.values[1]} | Measure-Object -Maximum).Maximum/1MB,2)
        }
        $timing=@($events | Where-Object {$_.event -eq 'native.group.timing' -and $_.values.Count -ge 12})
        $report.metrics.groups=@($timing | Group-Object {$_.values[0]} | ForEach-Object {
            @{index=[int]$_.Name; samples=$_.Count; meanFps=[math]::Round(($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Average).Average,2); minSampleFps=($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Minimum).Minimum; repeatedFrames=($_.Group | ForEach-Object {$_.values[11]} | Measure-Object -Sum).Sum}
        })
        $report.metrics.stopRequested=$stopRequested
        $faults=@($events | Where-Object {$_.event -match '(?:\.failure|\.failed|^rtmp\.)$' -or $_.event -eq 'rtmp.connected'})
        if ($faults.Count) { $report.status='fail'; $report.reason='Native failure or unexpected publishing event recorded.' }
        elseif ($completedWindow -and $stopRequested -and $events.event -contains 'session.end' -and $events.event -contains 'native.group.first' -and $events.event -contains 'native.audio.first' -and $timing.Count -gt 0) {
            $report.status='pass'; $report.reason='Local native pipeline stayed ready for requested interval and recorded clean session end. Media quality and phone receipt require separate validation.'
        } else {
            $report.status='inconclusive'; $report.reason='Missing complete session evidence. Verify relay, foreground approved app, native diagnostics and stop state manually.'
        }
    }
    try { $report.androidAfter=Android-State } catch {}
    $report.finishedUtc=[DateTime]::UtcNow.ToString('o')
    $out=Split-Path -Parent ([IO.Path]::GetFullPath($ReportPath))
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    $report | ConvertTo-Json -Depth 8
}
if ($Run -and $report.status -ne 'pass') { exit 1 }
) {
                if ([long]$Matches[1] -ge $Since) { $starts[$Matches[2]]=$true }
            } elseif ($line -match '^\s*(\d+)(?:\.\d+)?\s+\d+\s+\d+\s+I\s+SS32Native\s*:\s*discard\.end\s+(\d+)\s+([0-7])\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*
    # Never export raw logs. Accept only fixed event names and finite numeric arrays.
    foreach ($file in @('native-engine.previous.jsonl','native-engine.jsonl')) {
        $path=Join-Path $folder $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        try {
            if ((Get-Item -LiteralPath $path).Length -gt 4194304) { continue }
            foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction Stop)) {
                try {
                    $e=$line | ConvertFrom-Json -ErrorAction Stop
                    if ($e.event -notmatch '^(session\.(begin|end|failed)|process\.sample|native\.(configuration|source\.mode|camera\.(ready|timing|failure|stop|layer|stale)|session\.(ready|stop)|group\.(first|timing|failure|mux\.failure|queue)|worker\.failure|audio\.(first|failure|discontinuity)|queue\.failure|mux\.failure|relay\.(stop|failure)|privacy\.transition|gpu\.(load|memory)|cadence\.change|scene\.transition|preview\.(sample|failure))|rtmp\.(connected|failure)|video\.live\.(failure|timing))$') { continue }
                    if ($e.run -notmatch '^[a-f0-9]{32}$' -or [DateTimeOffset]::Parse([string]$e.utc) -lt $Since) { continue }
                    $values=@($e.values)
                    if ($values.Count -gt 12 -or @($values | Where-Object {$_ -isnot [ValueType] -or $_ -is [bool] -or [double]::IsNaN([double]$_) -or [double]::IsInfinity([double]$_)}).Count) { continue }
                    [pscustomobject]@{utc=[DateTimeOffset]::Parse([string]$e.utc); run=$e.run; event=$e.event; values=$values}
                } catch { continue } # concurrent partial line; retry on next poll
            }
        } catch { continue }
    }
}
function Session-Events([DateTimeOffset]$Since) {
    $all=@(Read-Events $Since | Sort-Object utc)
    $begin=$all | Where-Object event -eq 'session.begin' | Select-Object -First 1
    if ($null -eq $begin) { return }
    $all | Where-Object {$_.run -eq $begin.run -and $_.utc -ge $begin.utc}
}
function Invoke-Stop {
    $stop=Find-Control 'StopButton'
    if ((Visible $stop) -and $stop.Current.Name -eq 'Stop stress test') {
        $stop.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    }
    return $false
}
$since=[DateTimeOffset]::UtcNow
$attempted=$false
$completedWindow=$false
$stopRequested=$false
try {
    $report.androidBefore=Android-State
    if ($LaunchAndroid) {
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion) { throw 'Install Android app and authorize exactly one device before launching.' }
        & adb shell am start -n io.sys32.stream/.MainActivity 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Android launch failed.' }
        Start-Sleep -Seconds 2
        $report.androidBefore=Android-State
    }
    $window=Find-Window
    $report.desktop=@{found=$true; stressReady=$false}
    try { $null=Start-Guard; $report.desktop.stressReady=$true } catch {}
    if (-not $Run) {
        $report.status='preflight'
        $report.reason='No stream started. Configure and pair devices manually, then run with -Run.'
    } else {
        $report.mode='local_relay'
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion -or -not $report.androidBefore.relayServiceListed) { throw 'Android relay service not detected. Start relay and pair manually.' }
        $start=Start-Guard
        $since=[DateTimeOffset]::UtcNow
        $attempted=$true
        Write-Host 'Review and accept the native local-test confirmation manually, then focus the approved test app. The script will not approve generic dialogs.'
        $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $readyAt=$null
        $deadline=[DateTimeOffset]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Seconds 2
            $events=@(Session-Events $since)
            if ($events.event -contains 'rtmp.connected') { throw 'Unexpected publisher event; stop immediately.' }
            if ($events.event -contains 'session.failed' -or $events.event -contains 'session.end') { throw 'Session ended before completing the requested test.' }
            if (-not $readyAt -and $events.event -contains 'native.session.ready') {
                $readyAt=[DateTimeOffset]::UtcNow
                $deadline=$readyAt.AddSeconds($Seconds)
            }
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        if (-not $readyAt) { throw 'Native session readiness was not observed within 45 seconds.' }
        $completedWindow=$true
    }
} catch {
    $report.status='inconclusive'
    $report.reason='Preflight, readiness, or runtime check failed. Inspect local application UI; no credentials are included in this report.'
} finally {
    if ($attempted) {
        try {
            $stopRequested=Invoke-Stop
            $until=[DateTimeOffset]::UtcNow.AddSeconds(20)
            do {
                Start-Sleep -Seconds 1
                $events=@(Session-Events $since)
            } while ($events.event -notcontains 'session.end' -and [DateTimeOffset]::UtcNow -lt $until)
        } catch {}
        $events=@(Session-Events $since)
        foreach ($group in ($events | Group-Object event)) { $report.events[$group.Name]=$group.Count }
        $cpu=@($events | Where-Object {$_.event -eq 'process.sample' -and $_.values.Count -ge 2})
        if ($cpu.Count) {
            $report.metrics.cpuMeanPercent=[math]::Round(($cpu | ForEach-Object {$_.values[0]} | Measure-Object -Average).Average,2)
            $report.metrics.peakWorkingSetMiB=[math]::Round(($cpu | ForEach-Object {$_.values[1]} | Measure-Object -Maximum).Maximum/1MB,2)
        }
        $timing=@($events | Where-Object {$_.event -eq 'native.group.timing' -and $_.values.Count -ge 12})
        $report.metrics.groups=@($timing | Group-Object {$_.values[0]} | ForEach-Object {
            @{index=[int]$_.Name; samples=$_.Count; meanFps=[math]::Round(($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Average).Average,2); minSampleFps=($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Minimum).Minimum; repeatedFrames=($_.Group | ForEach-Object {$_.values[11]} | Measure-Object -Sum).Sum}
        })
        $report.metrics.stopRequested=$stopRequested
        $faults=@($events | Where-Object {$_.event -match '(?:\.failure|\.failed|^rtmp\.)$' -or $_.event -eq 'rtmp.connected'})
        if ($faults.Count) { $report.status='fail'; $report.reason='Native failure or unexpected publishing event recorded.' }
        elseif ($completedWindow -and $stopRequested -and $events.event -contains 'session.end' -and $events.event -contains 'native.group.first' -and $events.event -contains 'native.audio.first' -and $timing.Count -gt 0) {
            $report.status='pass'; $report.reason='Local native pipeline stayed ready for requested interval and recorded clean session end. Media quality and phone receipt require separate validation.'
        } else {
            $report.status='inconclusive'; $report.reason='Missing complete session evidence. Verify relay, foreground approved app, native diagnostics and stop state manually.'
        }
    }
    try { $report.androidAfter=Android-State } catch {}
    $report.finishedUtc=[DateTime]::UtcNow.ToString('o')
    $out=Split-Path -Parent ([IO.Path]::GetFullPath($ReportPath))
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    $report | ConvertTo-Json -Depth 8
}
if ($Run -and $report.status -ne 'pass') { exit 1 }
) {
                if ([long]$Matches[1] -ge $Since -and $starts.ContainsKey($Matches[2])) {
                    [pscustomobject]@{id=[long]$Matches[2];reason=[int]$Matches[3];durationMs=[long]$Matches[4];video=[long]$Matches[5];audio=[long]$Matches[6];keyframes=[long]$Matches[7];mediaBytes=[long]$Matches[8]}
                }
            }
        }
    } catch {}
}
function Read-Events([DateTimeOffset]$Since) {
    # Never export raw logs. Accept only fixed event names and finite numeric arrays.
    foreach ($file in @('native-engine.previous.jsonl','native-engine.jsonl')) {
        $path=Join-Path $folder $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        try {
            if ((Get-Item -LiteralPath $path).Length -gt 4194304) { continue }
            foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction Stop)) {
                try {
                    $e=$line | ConvertFrom-Json -ErrorAction Stop
                    if ($e.event -notmatch '^(session\.(begin|end|failed)|process\.sample|native\.(configuration|source\.mode|camera\.(ready|timing|failure|stop|layer|stale)|session\.(ready|stop)|group\.(first|timing|failure|mux\.failure|queue)|worker\.failure|audio\.(first|failure|discontinuity)|queue\.failure|mux\.failure|relay\.(stop|failure)|privacy\.transition|gpu\.(load|memory)|cadence\.change|scene\.transition|preview\.(sample|failure))|rtmp\.(connected|failure)|video\.live\.(failure|timing))$') { continue }
                    if ($e.run -notmatch '^[a-f0-9]{32}$' -or [DateTimeOffset]::Parse([string]$e.utc) -lt $Since) { continue }
                    $values=@($e.values)
                    if ($values.Count -gt 12 -or @($values | Where-Object {$_ -isnot [ValueType] -or $_ -is [bool] -or [double]::IsNaN([double]$_) -or [double]::IsInfinity([double]$_)}).Count) { continue }
                    [pscustomobject]@{utc=[DateTimeOffset]::Parse([string]$e.utc); run=$e.run; event=$e.event; values=$values}
                } catch { continue } # concurrent partial line; retry on next poll
            }
        } catch { continue }
    }
}
function Session-Events([DateTimeOffset]$Since) {
    $all=@(Read-Events $Since | Sort-Object utc)
    $begin=$all | Where-Object event -eq 'session.begin' | Select-Object -First 1
    if ($null -eq $begin) { return }
    $all | Where-Object {$_.run -eq $begin.run -and $_.utc -ge $begin.utc}
}
function Invoke-Stop {
    $stop=Find-Control 'StopButton'
    if ((Visible $stop) -and $stop.Current.Name -eq 'Stop stress test') {
        $stop.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    }
    return $false
}
$since=[DateTimeOffset]::UtcNow
$attempted=$false
$completedWindow=$false
$stopRequested=$false
try {
    $report.androidBefore=Android-State
    if ($LaunchAndroid) {
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion) { throw 'Install Android app and authorize exactly one device before launching.' }
        & adb shell am start -n io.sys32.stream/.MainActivity 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Android launch failed.' }
        Start-Sleep -Seconds 2
        $report.androidBefore=Android-State
    }
    $window=Find-Window
    $report.desktop=@{found=$true; stressReady=$false}
    try { $null=Start-Guard; $report.desktop.stressReady=$true } catch {}
    if (-not $Run) {
        $report.status='preflight'
        $report.reason='No stream started. Configure and pair devices manually, then run with -Run.'
    } else {
        $report.mode='local_relay'
        if ($report.androidBefore.state -ne 'device' -or -not $report.androidBefore.appVersion -or -not $report.androidBefore.relayServiceListed) { throw 'Android relay service not detected. Start relay and pair manually.' }
        $start=Start-Guard
        $since=[DateTimeOffset]::UtcNow
        $attempted=$true
        Write-Host 'Review and accept the native local-test confirmation manually, then focus the approved test app. The script will not approve generic dialogs.'
        $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $readyAt=$null
        $deadline=[DateTimeOffset]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Seconds 2
            $events=@(Session-Events $since)
            if ($events.event -contains 'rtmp.connected') { throw 'Unexpected publisher event; stop immediately.' }
            if ($events.event -contains 'session.failed' -or $events.event -contains 'session.end') { throw 'Session ended before completing the requested test.' }
            if (-not $readyAt -and $events.event -contains 'native.session.ready') {
                $readyAt=[DateTimeOffset]::UtcNow
                $deadline=$readyAt.AddSeconds($Seconds)
            }
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        if (-not $readyAt) { throw 'Native session readiness was not observed within 45 seconds.' }
        $completedWindow=$true
    }
} catch {
    $report.status='inconclusive'
    $report.reason='Preflight, readiness, or runtime check failed. Inspect local application UI; no credentials are included in this report.'
} finally {
    if ($attempted) {
        try {
            $stopRequested=Invoke-Stop
            $until=[DateTimeOffset]::UtcNow.AddSeconds(20)
            do {
                Start-Sleep -Seconds 1
                $events=@(Session-Events $since)
            } while ($events.event -notcontains 'session.end' -and [DateTimeOffset]::UtcNow -lt $until)
        } catch {}
        $events=@(Session-Events $since)
        foreach ($group in ($events | Group-Object event)) { $report.events[$group.Name]=$group.Count }
        $cpu=@($events | Where-Object {$_.event -eq 'process.sample' -and $_.values.Count -ge 2})
        if ($cpu.Count) {
            $report.metrics.cpuMeanPercent=[math]::Round(($cpu | ForEach-Object {$_.values[0]} | Measure-Object -Average).Average,2)
            $report.metrics.peakWorkingSetMiB=[math]::Round(($cpu | ForEach-Object {$_.values[1]} | Measure-Object -Maximum).Maximum/1MB,2)
        }
        $timing=@($events | Where-Object {$_.event -eq 'native.group.timing' -and $_.values.Count -ge 12})
        $report.metrics.groups=@($timing | Group-Object {$_.values[0]} | ForEach-Object {
            @{index=[int]$_.Name; samples=$_.Count; meanFps=[math]::Round(($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Average).Average,2); minSampleFps=($_.Group | ForEach-Object {$_.values[1]} | Measure-Object -Minimum).Minimum; repeatedFrames=($_.Group | ForEach-Object {$_.values[11]} | Measure-Object -Sum).Sum}
        })
        $report.metrics.stopRequested=$stopRequested
        $faults=@($events | Where-Object {$_.event -match '(?:\.failure|\.failed|^rtmp\.)$' -or $_.event -eq 'rtmp.connected'})
        if ($faults.Count) { $report.status='fail'; $report.reason='Native failure or unexpected publishing event recorded.' }
        elseif ($completedWindow -and $stopRequested -and $events.event -contains 'session.end' -and $events.event -contains 'native.group.first' -and $events.event -contains 'native.audio.first' -and $timing.Count -gt 0) {
            $report.status='pass'; $report.reason='Local native pipeline stayed ready for requested interval and recorded clean session end. Media quality and phone receipt require separate validation.'
        } else {
            $report.status='inconclusive'; $report.reason='Missing complete session evidence. Verify relay, foreground approved app, native diagnostics and stop state manually.'
        }
    }
    try { $report.androidAfter=Android-State } catch {}
    $report.finishedUtc=[DateTime]::UtcNow.ToString('o')
    $out=Split-Path -Parent ([IO.Path]::GetFullPath($ReportPath))
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    $report | ConvertTo-Json -Depth 8
}
if ($Run -and $report.status -ne 'pass') { exit 1 }

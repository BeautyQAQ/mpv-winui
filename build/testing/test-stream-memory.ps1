#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $AppPath,
    [string] $ReportDirectory,
    [ValidateRange(1, 60)][int] $IntervalSeconds = 30,
    [ValidateRange(0.1, 240)][double] $PlayingMinutes = 35,
    [ValidateRange(0.1, 120)][double] $StoppedMinutes = 3,
    [ValidateRange(1, 120)][double] $UserActionTimeoutMinutes = 10,
    [ValidateRange(1, 3)][int] $Cycles = 1,
    [ValidateRange(0, 600)][int] $InitialIdleSeconds = 0,
    [switch] $Automate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$mediaSource = $null
if ($Automate) {
    if (-not [Console]::IsInputRedirected) { throw '自动模式需要通过重定向标准输入提供片源。' }
    $sourceReader = [IO.StreamReader]::new([Console]::OpenStandardInput(), [Text.UTF8Encoding]::new($false), $true, 1024, $true)
    try { $mediaSource = $sourceReader.ReadLine() }
    finally { $sourceReader.Dispose() }
    $sourceUri = $null
    if (-not [uri]::TryCreate($mediaSource, [UriKind]::Absolute, [ref] $sourceUri) -or
        $sourceUri.Scheme -notin 'http', 'https' -or [string]::IsNullOrWhiteSpace($sourceUri.Host)) {
        throw '自动模式的标准输入首行必须是有效的网络视频直链。'
    }
    $sourceUri = $null
}

$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$AppPath = (Resolve-Path -LiteralPath $AppPath).Path
if ([IO.Path]::GetFileName($AppPath) -ine 'MpvShell.App.exe' -or -not (Test-Path -LiteralPath $AppPath -PathType Leaf)) {
    throw '请指定带内存诊断功能的 Release MpvShell.App.exe。'
}
$appDirectory = Split-Path -LiteralPath $AppPath
$appDll = [IO.Path]::ChangeExtension($AppPath, '.dll')
$backendDll = Join-Path $appDirectory 'MpvShell.Player.LibMpv.dll'
$nativeDll = Join-Path $appDirectory 'runtimes/win-x64/native/libmpv-2.dll'
$appIdentity = @(foreach ($file in $AppPath, $appDll, $backendDll, $nativeDll) {
    [ordered]@{ path = $file; sha256 = (Get-FileHash -LiteralPath $file).Hash }
})
if (-not $ReportDirectory) {
    $runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $ReportDirectory = Join-Path $repository "artifacts/stream-memory/$runId"
}
$reportRoot = [IO.Path]::GetFullPath($ReportDirectory)
if (Test-Path -LiteralPath $reportRoot) { throw '报告目录已存在，请为本轮指定新目录。' }
$logDirectory = Join-Path $reportRoot 'logs'
[void] [IO.Directory]::CreateDirectory($logDirectory)

$requiredPlayingSeconds = $PlayingMinutes * 60
$requiredStoppedSeconds = $StoppedMinutes * 60
$actionTimeoutSeconds = $UserActionTimeoutMinutes * 60
$maxSampleGapSeconds = 2.5 * $IntervalSeconds + 1
$noSampleTimeoutSeconds = [Math]::Max(15.0, 4.0 * $IntervalSeconds)
$culture = [Globalization.CultureInfo]::InvariantCulture
$phases = @('idle', 'loading', 'playing', 'paused', 'buffering', 'stopped', 'ended', 'error')
$requiredNumbers = @('ProcessId', 'ElapsedSeconds', 'MediaGeneration', 'MediaVersion', 'ManagedHeapSizeBytes', 'ManagedCommittedBytes',
    'ManagedEstimatedBytes', 'GcIndex', 'PrivateBytes', 'WorkingSetBytes')
$optionalNumbers = @('PositionSeconds', 'CacheTotalBytes', 'CacheForwardBytes')
$metricNames = @('CacheTotalBytes', 'CacheForwardBytes', 'ManagedHeapSizeBytes', 'ManagedCommittedBytes',
    'ManagedEstimatedBytes', 'GcIndex', 'PrivateBytes', 'WorkingSetBytes')
$columns = @('TimestampUtc', 'ProcessId', 'ElapsedSeconds', 'Phase', 'MediaGeneration', 'MediaVersion', 'PositionSeconds',
    'CacheStatus', 'CacheTotalBytes', 'CacheForwardBytes', 'ManagedHeapSizeBytes', 'ManagedCommittedBytes',
    'ManagedEstimatedBytes', 'GcIndex', 'PrivateBytes', 'WorkingSetBytes', 'Cycle')

function Read-ProbeSample([string] $Payload, [string] $Timestamp, [int] $ExpectedProcessId) {
    try {
        $fields = ConvertFrom-Json -InputObject $Payload -AsHashtable
        $time = [DateTimeOffset]::ParseExact($Timestamp, 'O', $culture)
    } catch {
        throw '内存诊断日志的时间或 JSON 格式无效。'
    }
    if ($fields -isnot [Collections.IDictionary] -or $fields['ProcessId'] -ne $ExpectedProcessId -or
        $fields['Phase'] -cnotin $phases -or $fields['CacheStatus'] -cnotin @('available', 'unavailable', 'error')) {
        throw '内存诊断记录的进程、阶段或缓存状态无效。'
    }
    foreach ($key in $requiredNumbers + $optionalNumbers) {
        if (-not $fields.Contains($key)) { throw "内存诊断记录缺少 $key。" }
        $value = $fields[$key]
        if ($null -eq $value -and $key -in $optionalNumbers) { continue }
        if (($value -isnot [long] -and $value -isnot [double]) -or
            -not [double]::IsFinite([double] $value) -or ($key -ne 'PositionSeconds' -and $value -lt 0)) {
            throw "内存诊断记录的 $key 数值无效。"
        }
    }
    if ($fields['CacheStatus'] -eq 'available') {
        if ($null -eq $fields['CacheTotalBytes'] -or $null -eq $fields['CacheForwardBytes']) {
            throw '缓存可用时应提供总缓存和前向缓存字节数。'
        }
    } elseif ($null -ne $fields['CacheTotalBytes'] -or $null -ne $fields['CacheForwardBytes']) {
        throw '缓存不可用时应留空缓存字节数。'
    }
    $sample = [ordered]@{ TimestampUtc = $time.ToUniversalTime().ToString('O') }
    foreach ($key in $columns | Select-Object -Skip 1) { $sample[$key] = $fields[$key] }
    $sample['Cycle'] = $fields['MediaGeneration']
    [pscustomobject] $sample
}

function New-Cycle($Number) {
    [ordered]@{
        number = $Number
        complete = $false
        mediaGeneration = $null
        mediaVersion = $null
        playableSeconds = 0.0
        advancingIntervals = 0
        playing = [Collections.Generic.List[object]]::new()
        stopped = [Collections.Generic.List[object]]::new()
    }
}

function Update-Measurement($Measurement, $Sample) {
    $previous = $Measurement.lastSample
    if ($null -ne $previous -and $Sample.ElapsedSeconds -le $previous.ElapsedSeconds) {
        throw '内存诊断采样时间重复或倒退。'
    }
    $Measurement.lastSample = $Sample
    $Measurement.phaseCounts[$Sample.Phase]++

    if ($Measurement.stage -in 'starting', 'initial-idle') {
        if ($Sample.Phase -ne 'idle' -or $Sample.MediaGeneration -ne 0) {
            throw '空闲观察期间播放器已经加载媒体，请用空白窗口重新运行。'
        }
        $Measurement.idle.Add($Sample)
        $idleSpan = $Sample.ElapsedSeconds - $Measurement.idle[0].ElapsedSeconds
        $Measurement.stage = if ($idleSpan -ge $InitialIdleSeconds) { 'waiting-for-playback' } else { 'initial-idle' }
        return
    }
    if ($Sample.Phase -in 'ended', 'error') {
        throw "播放器在记录完停止后观察之前进入 $($Sample.Phase) 阶段。"
    }
    $cycle = $Measurement.cycles[-1]
    if ($Measurement.stage -eq 'waiting-for-playback') {
        if ($Sample.MediaGeneration -eq $cycle.number - 1) {
            if ($cycle.number -eq 1 -and $Sample.Phase -eq 'idle') { $Measurement.idle.Add($Sample); return }
            if ($cycle.number -gt 1 -and $Sample.Phase -eq 'stopped' -and
                $Sample.MediaVersion -eq $Measurement.cycles[-2].mediaVersion) { return }
            throw '开始下一轮前，播放器必须保持空闲或已确认停止。'
        }
        if ($Sample.MediaGeneration -ne $cycle.number) { throw '连续实验要求每轮只打开一次媒体。' }
        if ($Sample.Phase -eq 'stopped') { throw '可确认的播放时长尚未达标，已提前停止。' }
        if ($Sample.Phase -eq 'playing' -and $null -ne $Sample.PositionSeconds) {
            if ($cycle.number -gt 1 -and $Sample.MediaVersion -le $Measurement.cycles[-2].mediaVersion) {
                throw '下一轮播放未获取新的底层播放条目。'
            }
            $cycle.mediaGeneration = $Sample.MediaGeneration
            $cycle.mediaVersion = $Sample.MediaVersion
            $cycle.playing.Add($Sample)
            $Measurement.stage = 'playing'
        }
        return
    }
    if ($Sample.MediaGeneration -ne $cycle.mediaGeneration) {
        throw '检测到媒体切换，本轮要求同一份媒体。'
    }
    if ($Sample.MediaVersion -ne $cycle.mediaVersion) {
        throw '播放器已切换至另一个底层播放条目，本轮要求同一个网络直链媒体条目。'
    }
    if ($Measurement.stage -eq 'stopped-observation') {
        if ($Sample.Phase -ne 'stopped') { throw '停止后观察期间播放器离开了停止状态。' }
        $cycle.stopped.Add($Sample)
        $gap = $Sample.ElapsedSeconds - $previous.ElapsedSeconds
        if ($gap -gt $maxSampleGapSeconds) { throw '停止后观察的采样出现长时间中断。' }
        if (($Sample.ElapsedSeconds - $cycle.stopped[0].ElapsedSeconds) -ge $requiredStoppedSeconds) {
            $cycle.complete = $true
            if ($cycle.number -eq $Cycles) {
                $Measurement.stage = 'complete'
            } else {
                $Measurement.cycles.Add((New-Cycle ($cycle.number + 1)))
                $Measurement.stage = 'waiting-for-playback'
            }
        }
        return
    }
    if ($Sample.Phase -eq 'stopped') {
        if ($Measurement.stage -ne 'waiting-for-stop') { throw '可确认的播放时长尚未达标，已提前停止。' }
        $cycle.stopped.Add($Sample)
        $Measurement.stage = 'stopped-observation'
        return
    }
    if ($Sample.Phase -in 'idle', 'loading') {
        throw "播放观察期间进入 $($Sample.Phase) 阶段，未确认手动停止。"
    }
    if ($Sample.Phase -ne 'playing' -or $null -eq $Sample.PositionSeconds) { return }
    $cycle.playing.Add($Sample)
    if ($previous.Phase -eq 'playing' -and $null -ne $previous.PositionSeconds) {
        $gap = $Sample.ElapsedSeconds - $previous.ElapsedSeconds
        $advance = $Sample.PositionSeconds - $previous.PositionSeconds
        if ($advance -lt -0.1 -or $advance -gt (1.2 * $gap + 1)) {
            throw '媒体位置与正常 1 倍速播放不符，可能发生了跳转或倍速变化。'
        }
        if ($advance -gt 0 -and $gap -le $maxSampleGapSeconds) {
            $cycle.playableSeconds += [Math]::Min($gap, $advance)
            $cycle.advancingIntervals++
        }
    }
    if ($Measurement.stage -eq 'playing' -and $cycle.playableSeconds -ge $requiredPlayingSeconds) {
        $Measurement.stage = 'waiting-for-stop'
    }
}

function Get-WindowSummary($Samples) {
    if ($Samples.Count -eq 0) { return $null }
    $first = $Samples[0]
    $last = $Samples[-1]
    $metrics = [ordered]@{}
    foreach ($key in $metricNames) {
        $values = @($Samples | ForEach-Object { $_.$key } | Where-Object { $null -ne $_ } | Sort-Object)
        $middle = [int] [Math]::Floor($values.Count / 2)
        $median = if ($values.Count % 2 -eq 1) { $values[$middle] }
            elseif ($values.Count -gt 0) { ($values[$middle - 1] + $values[$middle]) / 2 }
            else { $null }
        $metrics[$key] = [ordered]@{
            first = $first.$key
            last = $last.$key
            delta = if ($Samples.Count -gt 1 -and $null -ne $first.$key -and $null -ne $last.$key) { $last.$key - $first.$key } else { $null }
            minimum = if ($values.Count -gt 0) { $values[0] } else { $null }
            maximum = if ($values.Count -gt 0) { $values[-1] } else { $null }
            median = $median
            validSamples = $values.Count
        }
    }
    [ordered]@{
        samples = $Samples.Count
        start = $first
        end = $last
        spanSeconds = $last.ElapsedSeconds - $first.ElapsedSeconds
        metrics = $metrics
    }
}

function Get-MedianDelta($From, $To) {
    if ($null -eq $From -or $null -eq $To) { return $null }
    $changes = [ordered]@{}
    foreach ($key in $metricNames) {
        $first = $From.metrics[$key].median
        $last = $To.metrics[$key].median
        $changes[$key] = if ($null -ne $first -and $null -ne $last) { $last - $first } else { $null }
    }
    $changes
}

function Get-CycleSummary($Cycle, $InitialIdle, $PreviousStoppedTail) {
    $playing = Get-WindowSummary $Cycle.playing
    $postWarmupPlaying = if ($null -ne $playing) {
        $postWarmupStart = $playing.start.ElapsedSeconds + 15 * 60
        Get-WindowSummary @($Cycle.playing | Where-Object ElapsedSeconds -ge $postWarmupStart)
    } else { $null }
    $stopped = Get-WindowSummary $Cycle.stopped
    $stoppedTail = if ($Cycle.complete) {
        $tailStart = $stopped.end.ElapsedSeconds - 60
        Get-WindowSummary @($Cycle.stopped | Where-Object ElapsedSeconds -ge $tailStart)
    } else { $null }
    $beforeStopToEnd = if ($null -ne $playing -and $null -ne $stopped) {
        Get-WindowSummary @($playing.end, $stopped.end)
    } else { $null }
    $cacheSamplesPlaying = @($Cycle.playing | Where-Object CacheStatus -eq 'available').Count
    $cacheCoverage = if ($Cycle.playing.Count -eq 0) { 'no-playing-samples' }
        elseif ($cacheSamplesPlaying -eq 0) { 'unavailable' }
        elseif ($cacheSamplesPlaying -lt $Cycle.playing.Count) { 'partial' }
        else { 'complete' }
    [ordered]@{
        cycle = $Cycle.number
        status = if ($Cycle.complete) { 'complete' } else { 'partial' }
        mediaGeneration = $Cycle.mediaGeneration
        mediaVersion = $Cycle.mediaVersion
        observedPlayableSeconds = $Cycle.playableSeconds
        advancingIntervals = $Cycle.advancingIntervals
        playingCacheByteCoverage = [ordered]@{
            status = $cacheCoverage
            availableSamples = $cacheSamplesPlaying
            playingSamples = $Cycle.playing.Count
        }
        playing = $playing
        postWarmupPlaying = $postWarmupPlaying
        stopped = $stopped
        stoppedTail = $stoppedTail
        beforeStopToEndOfStopped = $beforeStopToEnd
        stoppedTailMedianDeltaFromPreviousCycle = Get-MedianDelta $PreviousStoppedTail $stoppedTail
        stoppedTailMedianDeltaFromInitialIdle = Get-MedianDelta $InitialIdle $stoppedTail
    }
}

function Write-MemoryStatus([string] $State, [string] $Issue) {
    $cycle = $measurement.cycles[-1]
    $action = if ($State -ne 'running') {
        if ($null -ne $processId -and $null -eq $processExitCode) { 'close' } else { 'none' }
    } elseif ($measurement.stage -eq 'waiting-for-playback') { 'open' }
    elseif ($measurement.stage -eq 'waiting-for-stop') { 'stop' }
    else { 'wait' }
    $measurement.statusRevision++
    $status = [ordered]@{
        revision = $measurement.statusRevision
        state = $State
        issue = $Issue
        stage = $measurement.stage
        action = $action
        actionId = "$($cycle.number)-$action"
        mode = if ($Automate) { 'automatic' } else { 'manual' }
        cycle = $cycle.number
        requestedCycles = $Cycles
        completedCycles = @($measurement.cycles | Where-Object complete).Count
        processId = $processId
        processStartedAtUtc = $processStartUtc
        processExitCode = $processExitCode
        sampleCount = $samples
        lastSample = $measurement.lastSample
        observedPlayableSeconds = $cycle.playableSeconds
        requestedPlayableSeconds = $requiredPlayingSeconds
        observedStoppedSeconds = if ($cycle.stopped.Count -gt 0) {
            $cycle.stopped[-1].ElapsedSeconds - $cycle.stopped[0].ElapsedSeconds
        } else { 0 }
        requestedStoppedSeconds = $requiredStoppedSeconds
        updatedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    }
    $temporaryPath = $statusPath + '.tmp'
    [IO.File]::WriteAllText($temporaryPath, ($status | ConvertTo-Json -Depth 5))
    $replaceTimer = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try { [IO.File]::Move($temporaryPath, $statusPath, $true); break }
        catch [IO.IOException], [UnauthorizedAccessException] {
            # Windows can report access denied when a reader temporarily blocks replacement.
            $remaining = 2000 - $replaceTimer.ElapsedMilliseconds
            if ($remaining -le 0) { throw }
            Start-Sleep -Milliseconds ([Math]::Min(50, $remaining))
        }
    }
}

function Send-ControlLine([Diagnostics.Process] $Player, [string] $Line) {
    try {
        $Player.StandardInput.WriteLine($Line)
        $Player.StandardInput.Flush()
    } catch { throw '无法向当前诊断进程发送操作。' }
}

$measurement = [ordered]@{
    stage = 'starting'
    lastSample = $null
    statusRevision = 0
    cycles = [Collections.Generic.List[object]]::new()
    idle = [Collections.Generic.List[object]]::new()
    phaseCounts = [ordered]@{}
    cacheCounts = [ordered]@{ available = 0; unavailable = 0; error = 0 }
}
$measurement.cycles.Add((New-Cycle 1))
foreach ($phase in $phases) { $measurement.phaseCounts[$phase] = 0 }
$outcome = 'partial'
$failure = '观察在完成前中断。'
$process = $null
$processId = $null
$processStartUtc = $null
$processExitCode = $null
$releaseVerified = $false
$automatedCloseRequested = $false
$sourceSent = $false
$sessionPath = $null
$reader = $null
$remainder = ''
$samples = 0
$csvPath = Join-Path $reportRoot 'memory-samples.csv'
$csvStream = [IO.File]::Open($csvPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
$csv = [IO.StreamWriter]::new($csvStream, [Text.UTF8Encoding]::new($false))
$csv.WriteLine('"' + ($columns -join '","') + '"')
$csv.Flush()
$resultPath = Join-Path $reportRoot 'memory-summary.json'
$statusPath = Join-Path $reportRoot 'memory-status.json'
$startedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
$clock = [Diagnostics.Stopwatch]::StartNew()
$stageStartedAt = 0.0
$lastRecordAt = 0.0
$probePattern = '^\[(?<time>[^\]]+)\] \[thread \d+\] \[memory-probe\] (?<payload>\{.*\})$'
$startupPattern = '\[app\] MpvShell 启动；版本 [^；]+；构建 (?<configuration>[^；]+)；进程 (?<id>\d+)。$'
$controlErrorPattern = '\[stream-memory-control\] (?<status>input-not-redirected|invalid-source|mute-failed|open-failed|stop-failed|input-closed|unexpected-command|control-failed)$'

try {
    $start = [Diagnostics.ProcessStartInfo]::new($AppPath)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $appDirectory
    $start.Environment['MPVSHELL_MEMORY_PROBE_INTERVAL_SECONDS'] = $IntervalSeconds.ToString($culture)
    $start.Environment['MPVSHELL_LOG_DIRECTORY'] = $logDirectory
    $start.Environment['MPVSHELL_LOG_LEVEL'] = 'error'
    if ($Automate) {
        $start.RedirectStandardInput = $true
        $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
        $start.Environment['MPVSHELL_MEMORY_PROBE_STDIN'] = '1'
    } else {
        [void] $start.Environment.Remove('MPVSHELL_MEMORY_PROBE_STDIN')
    }
    $process = [Diagnostics.Process]::Start($start)
    $processId = $process.Id
    $processStartUtc = $process.StartTime.ToUniversalTime().ToString('O')
    Write-MemoryStatus 'running' ''
    Write-Host "已启动播放器（PID $processId），请等待诊断就绪提示。"

    while ($measurement.stage -ne 'complete') {
        if ($null -eq $reader) {
            $files = @(Get-ChildItem -LiteralPath $logDirectory -File -Filter "session-*-$processId.log")
            if ($files.Count -gt 1) { throw '找到多份匹配本次播放器进程的日志。' }
            if ($files.Count -eq 1) {
                $sessionPath = $files[0].FullName
                $stream = [IO.File]::Open($sessionPath, [IO.FileMode]::Open, [IO.FileAccess]::Read,
                    [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                $reader = [IO.StreamReader]::new($stream)
            }
        }
        if ($null -ne $reader) {
            $data = $reader.ReadToEnd()
            if ($data.Length -gt 0) {
                $lines = ($remainder + $data).Split("`n")
                $remainder = $lines[-1]
                for ($i = 0; $i -lt $lines.Count - 1 -and $measurement.stage -ne 'complete'; $i++) {
                    $line = $lines[$i].TrimEnd("`r")
                    if ($line -match $startupPattern) {
                        if ($Matches['configuration'] -cne 'Release' -or [int] $Matches['id'] -ne $processId) {
                            throw '启动日志未确认本次进程是 Release 构建。'
                        }
                        $releaseVerified = $true
                    }
                    if ($Automate -and $line -match $controlErrorPattern) {
                        throw "自动操作未完成（$($Matches['status'])）。"
                    }
                    if ($line -notmatch $probePattern) { continue }
                    if (-not $releaseVerified) { throw '内存诊断样本之前未找到 Release 启动记录。' }
                    $sample = Read-ProbeSample $Matches['payload'] $Matches['time'] $processId
                    $serialized = @($sample | ConvertTo-Csv)
                    $csv.WriteLine($serialized[1])
                    $csv.Flush()
                    $samples++
                    $measurement.cacheCounts[$sample.CacheStatus]++
                    $lastRecordAt = $clock.Elapsed.TotalSeconds
                    $previousStage = $measurement.stage
                    Update-Measurement $measurement $sample
                    Write-MemoryStatus 'running' ''
                    if ($previousStage -ne $measurement.stage) {
                        $stageStartedAt = $lastRecordAt
                        $cycleNumber = $measurement.cycles[-1].number
                        switch ($measurement.stage) {
                            'initial-idle' { Write-Host "诊断已就绪，先观察空闲状态 $InitialIdleSeconds 秒。" }
                            'waiting-for-playback' {
                                if ($Automate) {
                                    if (-not $sourceSent) {
                                        Send-ControlLine $process $mediaSource
                                        $mediaSource = $null
                                        $sourceSent = $true
                                    }
                                    Send-ControlLine $process 'open'
                                    Write-Host "已请求打开第 $cycleNumber/$Cycles 轮媒体。"
                                } else {
                                    Write-Host "第 $cycleNumber/$Cycles 轮已就绪。请在播放器中打开同一网络视频直链，以 1 倍速从头播放。"
                                }
                            }
                            'playing' { Write-Host "第 $cycleNumber/$Cycles 轮开始观察播放，目标 $PlayingMinutes 分钟。" }
                            'waiting-for-stop' {
                                if ($Automate) {
                                    Send-ControlLine $process 'stop'
                                    Write-Host "第 $cycleNumber/$Cycles 轮播放观察已达标，已请求停止。"
                                } else {
                                    Write-Host "第 $cycleNumber/$Cycles 轮播放观察已达标。请点击播放器底栏的「停止」，然后保持窗口打开 $StoppedMinutes 分钟。"
                                }
                            }
                            'stopped-observation' { Write-Host '已确认停止，正在观察停止后的内存。' }
                        }
                    }
                }
            }
        }
        if ($measurement.stage -eq 'complete') { break }
        if ($process.HasExited) { throw '播放器在观察完成前退出。' }
        $now = $clock.Elapsed.TotalSeconds
        if ($measurement.stage -eq 'starting') {
            if ($now -gt $noSampleTimeoutSeconds) { throw '未收到有效内存诊断记录，请检查是否为启用诊断的 Release 构建。' }
        } elseif ($now - $lastRecordAt -gt $noSampleTimeoutSeconds) {
            throw '诊断日志停止产生样本。'
        }
        $stageLimit = switch ($measurement.stage) {
            'initial-idle' { $InitialIdleSeconds + $noSampleTimeoutSeconds }
            'waiting-for-playback' { $actionTimeoutSeconds }
            'playing' { $requiredPlayingSeconds + $actionTimeoutSeconds }
            'waiting-for-stop' { $actionTimeoutSeconds }
            'stopped-observation' { $requiredStoppedSeconds + $noSampleTimeoutSeconds }
        }
        if ($null -ne $stageLimit -and ($now - $stageStartedAt) -gt $stageLimit) {
            throw "阶段 $($measurement.stage) 未能在预定时间内完成。"
        }
        Start-Sleep -Milliseconds 500
    }
    $outcome = 'complete'
    $failure = $null
} catch {
    $failure = $_.Exception.Message
} finally {
    $mediaSource = $null
    if ($null -ne $reader) { $reader.Dispose() }
    $csv.Dispose()
    if ($null -ne $process) {
        if ($Automate) {
            try { $process.StandardInput.Close() }
            catch [IO.IOException] { }
            if ($outcome -eq 'complete' -and -not $process.HasExited) {
                $automatedCloseRequested = $true
                try {
                    $process.Refresh()
                    if (-not $process.CloseMainWindow() -or -not $process.WaitForExit(20000)) {
                        $outcome = 'partial'
                        $failure = '同一进程的观测已完成，但播放器未确认正常关闭。'
                    }
                } catch {
                    $outcome = 'partial'
                    $failure = '同一进程的观测已完成，但无法确认播放器正常关闭。'
                }
            }
        }
        if ($process.HasExited) { $processExitCode = $process.ExitCode }
        $process.Dispose()
    }
    if ($outcome -eq 'complete' -and $null -ne $processExitCode -and $processExitCode -ne 0) {
        $outcome = 'partial'
        $failure = "播放器以非零退出码 $processExitCode 退出。"
    }
    $idle = Get-WindowSummary $measurement.idle
    $previousTail = $null
    $cycleSummaries = @(foreach ($cycle in $measurement.cycles) {
        $summary = Get-CycleSummary $cycle $idle $previousTail
        $previousTail = $summary.stoppedTail
        $summary
    })
    $totalPlayableSeconds = ($cycleSummaries | ForEach-Object { $_.observedPlayableSeconds } | Measure-Object -Sum).Sum
    $totalAdvancingIntervals = ($cycleSummaries | ForEach-Object { $_.advancingIntervals } | Measure-Object -Sum).Sum
    $singleCycle = if ($Cycles -eq 1) { $cycleSummaries[0] } else { $null }
    $result = [ordered]@{
        status = $outcome
        issue = $failure
        finalStage = $measurement.stage
        startedAtUtc = $startedAtUtc
        finishedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
        app = $appIdentity
        processId = $processId
        processStartedAtUtc = $processStartUtc
        processExitCode = $processExitCode
        automated = $Automate.IsPresent
        automatedCloseRequested = $automatedCloseRequested
        releaseVerified = $releaseVerified
        logPath = $sessionPath
        requestedCycles = $Cycles
        completedCycles = @($measurement.cycles | Where-Object complete).Count
        mediaGeneration = if ($null -ne $singleCycle) { $singleCycle.mediaGeneration } else { $null }
        mediaVersion = if ($null -ne $singleCycle) { $singleCycle.mediaVersion } else { $null }
        sampleIntervalSeconds = $IntervalSeconds
        maximumCountedSampleGapSeconds = $maxSampleGapSeconds
        requestedInitialIdleSeconds = $InitialIdleSeconds
        requestedPlayableSeconds = $requiredPlayingSeconds
        requestedTotalPlayableSeconds = $requiredPlayingSeconds * $Cycles
        observedPlayableSeconds = $totalPlayableSeconds
        advancingIntervals = $totalAdvancingIntervals
        requestedStoppedSeconds = $requiredStoppedSeconds
        sampleCount = $samples
        phaseCounts = $measurement.phaseCounts
        cacheStatusCounts = $measurement.cacheCounts
        initialIdle = $idle
        cycles = $cycleSummaries
        playingCacheByteCoverage = if ($null -ne $singleCycle) { $singleCycle.playingCacheByteCoverage } else { $null }
        playing = if ($null -ne $singleCycle) { $singleCycle.playing } else { $null }
        postWarmupPlaying = if ($null -ne $singleCycle) { $singleCycle.postWarmupPlaying } else { $null }
        stopped = if ($null -ne $singleCycle) { $singleCycle.stopped } else { $null }
        beforeStopToEndOfStopped = if ($null -ne $singleCycle) { $singleCycle.beforeStopToEndOfStopped } else { $null }
        scope = '播放覆盖按相邻播放样本间隔与视频推进量两者较小值累计。停播末段中位数取各轮最后一分钟样本。手动模式的同一片源由操作者确认。'
    }
    $pendingResultPath = $resultPath + '.tmp'
    [IO.File]::WriteAllText($pendingResultPath, ($result | ConvertTo-Json -Depth 8))
    [IO.File]::Move($pendingResultPath, $resultPath)
    Write-Host "报告：$resultPath"
    if ($outcome -eq 'complete' -and @($cycleSummaries | Where-Object { $_.playingCacheByteCoverage.status -eq 'unavailable' }).Count -gt 0) {
        Write-Host '部分或全部轮次未取得播放缓存字节数。请按报告中的覆盖情况解释这些轮次。'
    }
    if ($null -ne $processId -and $null -eq $processExitCode) { Write-Host '现在可以正常关闭播放器。' }
    Write-MemoryStatus $outcome $failure
}
if ($outcome -ne 'complete') { throw $failure }

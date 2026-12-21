#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Library,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory,ParameterSetName='Interactive')][securestring]$Token,
    [Parameter(Mandatory,ParameterSetName='Scheduled')][switch]$UseSavedToken,
    [switch]$Run
)

$ErrorActionPreference = 'Stop'
$base = 'http://127.0.0.1:18766/api/robot-task'
$log = Join-Path $OutputDirectory 'events.jsonl'
$results = Join-Path $OutputDirectory 'results.csv'
$stopFile = Join-Path $OutputDirectory 'STOP'
$terminal = 'Completed','Cancelled','Failed','Rejected','TimedOut'

function Invoke-LocalRobot([string]$Path, $Payload) {
    $request = @{
        Uri = "$base/$Path"
        Headers = $headers
        MaximumRedirection = 0
        TimeoutSec = 15
        NoProxy = $true
    }
    if ($null -ne $Payload) {
        $request.Method = 'Post'
        $request.ContentType = 'application/json'
        $request.Body = ConvertTo-Json $Payload -Depth 6 -Compress
    }
    Invoke-RestMethod @request
}

function Write-QueueEvent($Map, $Event, $Detail) {
    [ordered]@{ time = [DateTimeOffset]::Now; map = $Map; event = $Event; detail = $Detail } |
        ConvertTo-Json -Depth 6 -Compress | Add-Content -LiteralPath $log
}

function Confirm-GameHome([bool]$RecoverBattle) {
    for ($i = 0; $i -lt 45; $i++) {
        if (Test-Path -LiteralPath $stopFile) { throw 'STOP' }
        $game = Invoke-LocalRobot game
        if ($game.isFresh -and !$game.popupId -and [DateTimeOffset]$game.validUntil -gt [DateTimeOffset]::Now) {
            if ($game.pageId -eq 'home') { return }
            $button = switch ($game.pageId) {
                'victory_stats' { 'next' }
                'victory' { 'home' }
                'defeat' { 'home' }
                'battle' { if ($RecoverBattle) { 'pause' } }
                'pause' { if ($RecoverBattle) { 'home' } }
            }
            if ($button -and ($game.controls | Where-Object { $_.id -eq $button -and $_.canClick })) {
                $null = Invoke-LocalRobot actions/click_control/execute @{
                    parameters = @{ pageId = $game.pageId; popupId = ''; controlId = $button }
                }
            }
        }
        Start-Sleep -Seconds 1
    }
    throw "Home not confirmed ($($game.pageId) / $($game.popupId))"
}

function Watch-Stage($Map, $Id) {
    $path = "operations/$Id"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $reason = ''
    $round = $null
    $last = ''
    $done = $false
    try {
        while ($true) {
            $op = Invoke-LocalRobot $path
            if ($op.data.currentRound -gt 0) { $round = $op.data.currentRound }
            $done = $op.status -in $terminal
            if ($done) {
                $status = if ($reason) { $reason }
                    elseif ($op.status -eq 'Completed' -and $op.data.completedStageCount -eq 1) { 'Won' }
                    elseif ($op.status -eq 'Completed') { 'Unconfirmed' }
                    else { $op.status }
                return [pscustomobject]@{
                    Map = $Map; Outcome = $status; Round = $round; Ended = [DateTimeOffset]::Now.ToString('o')
                    Operation = $Id; Message = $op.message
                }
            }
            $state = "$($op.data.uiState)/$($op.data.phase)/$round"
            if ($state -ne $last) {
                Write-QueueEvent $Map Progress $state
                $last = $state
            }
            # loopstage counts wins. Stop on the first defeat before it can retry.
            if (!$reason) {
                if (Test-Path -LiteralPath $stopFile) { $reason = 'Stopped' }
                elseif ($timer.Elapsed.TotalMinutes -ge 40) { $reason = 'Timeout' }
                elseif ($op.data.uiState -eq 'Defeat') { $reason = 'Defeat' }
                else {
                    $g = Invoke-LocalRobot game
                    if ($g.isFresh -and $g.pageId -eq 'defeat' -and [DateTimeOffset]$g.validUntil -gt [DateTimeOffset]::Now) {
                        $reason = 'Defeat'
                    }
                }
                if ($reason) {
                    Write-QueueEvent $Map Cancel $reason
                    try {
                        $null = Invoke-LocalRobot "$path/cancel" @{}
                    }
                    catch [Microsoft.PowerShell.Commands.HttpResponseException] {
                        # Completion can race with cancellation. Still verify the terminal state.
                        if ($_.Exception.Response.StatusCode -ne 409) { throw }
                    }
                    $cancelAt = $timer.Elapsed
                }
            }
            elseif (($timer.Elapsed - $cancelAt).TotalSeconds -gt 60) { throw 'Cancellation not confirmed' }
            Start-Sleep -Milliseconds 500
        }
    }
    finally {
        if (!$done -and !$reason) {
            Write-QueueEvent $Map Interrupted $Id
            $null = Invoke-LocalRobot "$path/cancel" @{}
        }
    }
}

$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
$map = ''
try {
    if ($UseSavedToken) {
        $keyFile = Join-Path $OutputDirectory 'robot.dpapi'
        $Token = Get-Content -LiteralPath $keyFile -Raw | ConvertTo-SecureString
        if ($Run) { Remove-Item -LiteralPath $keyFile }
    }
    $headers = @{ Authorization = 'Bearer ' + [Net.NetworkCredential]::new('', $Token).Password }
    if ((Invoke-LocalRobot status).runState -ne 'Listening') { throw 'Robot not idle' }
    if (!(Invoke-LocalRobot tasks/loopstage).fields.maxRuns) { throw 'maxRuns unavailable' }
    $actions = (Invoke-LocalRobot actions).actions | Where-Object isImplemented
    foreach ($key in 'run_auto_task','click_control') {
        if ($key -notin $actions.key) { throw "Missing action $key" }
    }
    $settings = Get-Content "$env:LOCALAPPDATA/BetterBTD/appsettings.json" -Raw | ConvertFrom-Json
    if ($settings.ScriptExperienceModeName -notin 'Collect','Apply') { throw 'Experience disabled' }
    $bindings = Get-Content (Join-Path $Library 'Bindings/collection.json') -Raw | ConvertFrom-Json -AsHashtable
    $queue = foreach ($entry in $bindings.Bindings.GetEnumerator()) {
        if ($entry.Key -notlike 'collection/double-cash/*' -or !$entry.Value) { continue }
        $map = $entry.Key.Split('/')[-1]
        $id = $entry.Value
        if ($id -notmatch '^[a-f0-9]{32}$') { throw "Invalid script ID for $map" }
        $scriptInfo = Invoke-LocalRobot "scripts/$id"
        $file = Get-Content (Join-Path $Library "Assets/$id.btd") -Raw | ConvertFrom-Json
        if (!$scriptInfo.available -or $scriptInfo.map -ne $map -or $scriptInfo.stepCount -ne $file.instructions.Count) {
            throw "Script mismatch for $map"
        }
        $options = @{scriptId=$id; maxRuns=1; runMode='Standard'}
        $check = Invoke-LocalRobot tasks/loopstage/validate $options
        if (!$check.valid -or ($check.warnings | Where-Object { $_ -ne 'OverwriteSave' })) { throw "Preflight failed for $map" }
        [pscustomobject]@{Map=$map; ScriptId=$id; Steps=[string]$scriptInfo.stepCount}
    }
    if ($queue.Count -ne 13 -or ($queue.ScriptId | Sort-Object -Unique).Count -ne 13) { throw 'Expected 13 distinct scripts' }
    $plan = Join-Path $OutputDirectory 'queue.csv'
    if (!$Run) {
        $queue | Export-Csv -LiteralPath $plan
        $queue
        return
    }
    if (Compare-Object (Import-Csv -LiteralPath $plan) $queue -Property Map,ScriptId,Steps -SyncWindow 0) { throw 'Queue changed' }
    New-Item -Path (Join-Path $OutputDirectory 'started') -ItemType File -ErrorAction Stop | Out-Null
    Write-QueueEvent '' Started $settings.ScriptExperienceModeName
    $recover = $false
    foreach ($item in $queue) {
        $map = $item.Map
        Confirm-GameHome $recover
        if ((Invoke-LocalRobot status).runState -ne 'Listening') { throw 'Robot busy' }
        $op = Invoke-LocalRobot actions/run_auto_task/start @{
            parameters = @{taskKey='loopstage'; options=@{scriptId=$item.ScriptId; maxRuns=1; runMode='Standard'}}
        }
        if (!$op.operationId) { throw "No operation ID for $map" }
        Write-QueueEvent $map Started $op.operationId
        $result = Watch-Stage $map $op.operationId
        $result | Export-Csv -LiteralPath $results -Append
        Write-QueueEvent $map Finished $result
        if ($result.Outcome -in 'Stopped','Cancelled') { throw 'Queue cancelled' }
        $recover = $result.Outcome -ne 'Won'
    }
    Confirm-GameHome $recover
    Write-QueueEvent '' Finished $queue.Count
}
catch {
    Write-QueueEvent $map Aborted $_.Exception.Message
    throw
}

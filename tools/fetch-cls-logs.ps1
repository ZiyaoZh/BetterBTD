[CmdletBinding()]
param(
    [string]$TopicId = "a2b6c78a-4352-4c85-aaf3-79bcc569f717",
    [string]$Region = "ap-guangzhou",
    [double]$Hours = 24,
    [string]$StartTime = "",
    [string]$EndTime = "",
    [string]$Query = "",
    [int]$MaxLogs = 200,
    [int]$PageSize = 50,
    [ValidateSet("desc", "asc")]
    [string]$Sort = "desc",
    [string]$OutputDir = "",
    [string]$ConfigPath = "",
    [string]$SecretId = $env:TENCENTCLOUD_SECRET_ID,
    [string]$SecretKey = $env:TENCENTCLOUD_SECRET_KEY,
    [string]$Token = $env:TENCENTCLOUD_TOKEN,
    [switch]$OpenReport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Net.Http

function Get-Sha256Hex {
    param([byte[]]$Bytes)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($Bytes)
        return ([System.BitConverter]::ToString($hash)).Replace("-", "").ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Get-HmacSha256Bytes {
    param(
        [byte[]]$Key,
        [byte[]]$Data
    )
    $hmac = New-Object System.Security.Cryptography.HMACSHA256(,$Key)
    try {
        return $hmac.ComputeHash($Data)
    }
    finally {
        $hmac.Dispose()
    }
}

function Build-Tc3AuthorizationHeader {
    param(
        [string]$SecretId,
        [string]$SecretKey,
        [string]$Service,
        [string]$HostName,
        [string]$Action,
        [string]$PayloadJson,
        [long]$TimestampUtc
    )

    $utf8 = [System.Text.Encoding]::UTF8
    $dateUtc = [DateTimeOffset]::FromUnixTimeSeconds($TimestampUtc).UtcDateTime.ToString("yyyy-MM-dd", [System.Globalization.CultureInfo]::InvariantCulture)
    $actionLower = $Action.ToLowerInvariant()
    $contentType = "application/json; charset=utf-8"

    $canonicalHeaders = "content-type:$contentType`nhost:$HostName`nx-tc-action:$actionLower`n"
    $signedHeaders = "content-type;host;x-tc-action"
    $hashedPayload = Get-Sha256Hex -Bytes ($utf8.GetBytes($PayloadJson))
    $canonicalRequest = "POST`n/`n`n$canonicalHeaders`n$signedHeaders`n$hashedPayload"

    $credentialScope = "$dateUtc/$Service/tc3_request"
    $hashedCanonicalRequest = Get-Sha256Hex -Bytes ($utf8.GetBytes($canonicalRequest))
    $stringToSign = "TC3-HMAC-SHA256`n$TimestampUtc`n$credentialScope`n$hashedCanonicalRequest"

    $secretDate = Get-HmacSha256Bytes -Key ($utf8.GetBytes("TC3$SecretKey")) -Data ($utf8.GetBytes($dateUtc))
    $secretService = Get-HmacSha256Bytes -Key $secretDate -Data ($utf8.GetBytes($Service))
    $secretSigning = Get-HmacSha256Bytes -Key $secretService -Data ($utf8.GetBytes("tc3_request"))
    $signatureBytes = Get-HmacSha256Bytes -Key $secretSigning -Data ($utf8.GetBytes($stringToSign))
    $signature = ([System.BitConverter]::ToString($signatureBytes)).Replace("-", "").ToLowerInvariant()

    return "TC3-HMAC-SHA256 Credential=$SecretId/$credentialScope, SignedHeaders=$signedHeaders, Signature=$signature"
}

function Invoke-ClsSearchLogPage {
    param(
        [System.Net.Http.HttpClient]$HttpClient,
        [string]$SecretId,
        [string]$SecretKey,
        [string]$Token,
        [string]$Region,
        [string]$TopicId,
        [long]$FromMs,
        [long]$ToMs,
        [string]$Query,
        [int]$Limit,
        [string]$Sort,
        [string]$Context
    )

    $service = "cls"
    $hostName = "cls.tencentcloudapi.com"
    $action = "SearchLog"
    $version = "2020-10-16"

    $bodyObj = [ordered]@{
        TopicId    = $TopicId
        From       = $FromMs
        To         = $ToMs
        Query      = $Query
        Limit      = $Limit
        Sort       = $Sort
        SyntaxRule = 1
    }
    if (-not [string]::IsNullOrWhiteSpace($Context)) {
        $bodyObj["Context"] = $Context
    }

    $payloadJson = ($bodyObj | ConvertTo-Json -Depth 10 -Compress)
    $timestampUtc = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $authorization = Build-Tc3AuthorizationHeader `
        -SecretId $SecretId `
        -SecretKey $SecretKey `
        -Service $service `
        -HostName $hostName `
        -Action $action `
        -PayloadJson $payloadJson `
        -TimestampUtc $timestampUtc

    $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "https://$hostName/")
    try {
        $request.Content = New-Object System.Net.Http.StringContent($payloadJson, [System.Text.Encoding]::UTF8, "application/json")
        $request.Content.Headers.ContentType.CharSet = "utf-8"
        $request.Headers.TryAddWithoutValidation("Authorization", $authorization) | Out-Null
        $request.Headers.TryAddWithoutValidation("X-TC-Action", $action) | Out-Null
        $request.Headers.TryAddWithoutValidation("X-TC-Version", $version) | Out-Null
        $request.Headers.TryAddWithoutValidation("X-TC-Region", $Region) | Out-Null
        $request.Headers.TryAddWithoutValidation("X-TC-Timestamp", $timestampUtc.ToString([System.Globalization.CultureInfo]::InvariantCulture)) | Out-Null
        if (-not [string]::IsNullOrWhiteSpace($Token)) {
            $request.Headers.TryAddWithoutValidation("X-TC-Token", $Token) | Out-Null
        }

        $response = $HttpClient.SendAsync($request).GetAwaiter().GetResult()
        try {
            $responseText = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            if (-not $response.IsSuccessStatusCode) {
                throw "CLS API HTTP $([int]$response.StatusCode): $responseText"
            }

            $parsed = $responseText | ConvertFrom-Json
            if ($parsed.Response.PSObject.Properties["Error"] -and $null -ne $parsed.Response.Error) {
                $errCode = $parsed.Response.Error.Code
                $errMsg = $parsed.Response.Error.Message
                throw "CLS SearchLog API Error [$errCode]: $errMsg"
            }

            return $parsed.Response
        }
        finally {
            $response.Dispose()
        }
    }
    finally {
        $request.Dispose()
    }
}

function ConvertTo-SafeFileSegment {
    param([string]$Value, [string]$Fallback = "item")
    if ([string]::IsNullOrWhiteSpace($Value)) {
        return $Fallback
    }
    $sanitized = [regex]::Replace($Value.Trim(), '[^A-Za-z0-9._-]+', '_')
    $sanitized = $sanitized.Trim('_')
    if ([string]::IsNullOrWhiteSpace($sanitized)) {
        return $Fallback
    }
    if ($sanitized.Length -gt 48) {
        return $sanitized.Substring(0, 48)
    }
    return $sanitized
}

function Get-FieldValue {
    param([object]$Obj, [string]$Name)
    if ($null -eq $Obj) {
        return ""
    }
    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -eq $prop -or $null -eq $prop.Value) {
        return ""
    }
    return [string]$prop.Value
}

function Escape-Html {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) {
        return ""
    }
    return [System.Net.WebUtility]::HtmlEncode($Text)
}

function Resolve-ImageExtension {
    param([string]$Mime, [string]$Base64)
    if ($Mime -match 'jpeg|jpg') { return "jpg" }
    if ($Mime -match 'png') { return "png" }
    if ($Mime -match 'webp') { return "webp" }
    if ($Base64.StartsWith("/9j/")) { return "jpg" }
    if ($Base64.StartsWith("iVBOR")) { return "png" }
    return "webp"
}

function Export-ClsResults {
    param(
        [array]$Results,
        [string]$DestinationDir,
        [string]$TopicId,
        [string]$Region,
        [DateTimeOffset]$FromTime,
        [DateTimeOffset]$ToTime,
        [string]$Query
    )

    New-Item -ItemType Directory -Path $DestinationDir -Force | Out-Null
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $cardsHtml = New-Object System.Text.StringBuilder
    $exportedCount = 0

    for ($i = 0; $i -lt $Results.Count; $i++) {
        $rawResult = $Results[$i]
        $logJsonText = Get-FieldValue -Obj $rawResult -Name "LogJson"
        if ([string]::IsNullOrWhiteSpace($logJsonText)) {
            continue
        }

        $record = $null
        try {
            $record = $logJsonText | ConvertFrom-Json
        }
        catch {
            Write-Warning "Skipping entry #$($i + 1): unable to parse LogJson."
            continue
        }

        $exportedCount++
        $source = Get-FieldValue -Obj $record -Name "error_source"
        $taskKind = Get-FieldValue -Obj $record -Name "task_kind"
        $commandType = Get-FieldValue -Obj $record -Name "command_type"
        $exceptionType = Get-FieldValue -Obj $record -Name "exception_type"
        $appVersion = Get-FieldValue -Obj $record -Name "app_version"
        $message = Get-FieldValue -Obj $record -Name "message"
        $logText = Get-FieldValue -Obj $record -Name "log_text"
        $obsBase64 = Get-FieldValue -Obj $record -Name "observation_base64"
        $obsMime = Get-FieldValue -Obj $record -Name "observation_mime"
        $obsWidth = Get-FieldValue -Obj $record -Name "observation_width"
        $obsHeight = Get-FieldValue -Obj $record -Name "observation_height"
        $occurredAtUtc = Get-FieldValue -Obj $record -Name "occurred_at_utc"

        $timestampDisplay = $occurredAtUtc
        $folderTime = "unknown_time"
        if (-not [string]::IsNullOrWhiteSpace($occurredAtUtc)) {
            try {
                $dto = [DateTimeOffset]::Parse($occurredAtUtc, [System.Globalization.CultureInfo]::InvariantCulture).ToLocalTime()
                $timestampDisplay = $dto.ToString("yyyy-MM-dd HH:mm:ss zzz", [System.Globalization.CultureInfo]::InvariantCulture)
                $folderTime = $dto.ToString("yyyyMMdd_HHmmss", [System.Globalization.CultureInfo]::InvariantCulture)
            }
            catch { }
        }
        elseif ($rawResult.PSObject.Properties["Time"] -and $null -ne $rawResult.Time) {
            try {
                $dto = [DateTimeOffset]::FromUnixTimeMilliseconds([long]$rawResult.Time).ToLocalTime()
                $timestampDisplay = $dto.ToString("yyyy-MM-dd HH:mm:ss zzz", [System.Globalization.CultureInfo]::InvariantCulture)
                $folderTime = $dto.ToString("yyyyMMdd_HHmmss", [System.Globalization.CultureInfo]::InvariantCulture)
            }
            catch { }
        }

        $label = if (-not [string]::IsNullOrWhiteSpace($taskKind)) { $taskKind }
            elseif (-not [string]::IsNullOrWhiteSpace($commandType)) { $commandType }
            elseif (-not [string]::IsNullOrWhiteSpace($exceptionType)) { $exceptionType }
            else { "entry" }

        $folderName = "{0:D3}_{1}_{2}_{3}" -f $exportedCount, $folderTime, (ConvertTo-SafeFileSegment $source "log"), (ConvertTo-SafeFileSegment $label "entry")
        $entryDir = Join-Path $DestinationDir $folderName
        New-Item -ItemType Directory -Path $entryDir -Force | Out-Null

        if (-not [string]::IsNullOrWhiteSpace($logText)) {
            [System.IO.File]::WriteAllText((Join-Path $entryDir "error.log"), $logText, $utf8NoBom)
        }

        $imageRelPath = ""
        if (-not [string]::IsNullOrWhiteSpace($obsBase64)) {
            try {
                $cleanedBase64 = [regex]::Replace($obsBase64, '\s+', '')
                $ext = Resolve-ImageExtension -Mime $obsMime -Base64 $cleanedBase64
                $imageFileName = "observation.$ext"
                $imageBytes = [Convert]::FromBase64String($cleanedBase64)
                [System.IO.File]::WriteAllBytes((Join-Path $entryDir $imageFileName), $imageBytes)
                $imageRelPath = "$folderName/$imageFileName"
            }
            catch {
                Write-Warning "Entry #$exportedCount has invalid observation_base64: $($_.Exception.Message)"
            }
        }

        $meta = [ordered]@{}
        foreach ($prop in $record.PSObject.Properties) {
            if ($prop.Name -ne "observation_base64" -and $prop.Name -ne "log_text") {
                $meta[$prop.Name] = $prop.Value
            }
        }
        [System.IO.File]::WriteAllText((Join-Path $entryDir "meta.json"), ($meta | ConvertTo-Json -Depth 10), $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $entryDir "raw.json"), ($rawResult | ConvertTo-Json -Depth 10), $utf8NoBom)

        $badgeSource = if ([string]::IsNullOrWhiteSpace($source)) { "unknown" } else { $source }
        $dimText = if ($obsWidth -and $obsHeight) { "${obsWidth}x${obsHeight}" } else { "" }
        $imgBlock = if (-not [string]::IsNullOrWhiteSpace($imageRelPath)) {
            "<a href=`"$(Escape-Html $imageRelPath)`" target=`"_blank`"><img class=`"thumb`" src=`"$(Escape-Html $imageRelPath)`" alt=`"observation`" loading=`"lazy`" /></a>"
        } else {
            "<div class=`"no-img`">无 observation 截图</div>"
        }

        $metaPills = New-Object System.Text.StringBuilder
        foreach ($key in @("app_version", "task_kind", "phase", "checkpoint", "ui_state", "command_type", "exception_type", "capture_mode", "ui_language")) {
            $val = Get-FieldValue -Obj $record -Name $key
            if (-not [string]::IsNullOrWhiteSpace($val)) {
                [void]$metaPills.Append("<span class=`"pill`"><b>$(Escape-Html $key)</b>: $(Escape-Html $val)</span>")
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($dimText)) {
            [void]$metaPills.Append("<span class=`"pill`"><b>frame</b>: $(Escape-Html $dimText)</span>")
        }

        $logLink = if (-not [string]::IsNullOrWhiteSpace($logText)) {
            "<a href=`"$(Escape-Html "$folderName/error.log")`" target=`"_blank`">error.log</a>"
        } else { "" }

        [void]$cardsHtml.AppendLine(@"
    <article class="card" data-source="$(Escape-Html $badgeSource)">
      <div class="card-head">
        <div>
          <span class="badge $(Escape-Html $badgeSource)">$(Escape-Html $badgeSource)</span>
          <span class="title">#$exportedCount · $(Escape-Html $label)</span>
          <span class="time">$(Escape-Html $timestampDisplay)</span>
        </div>
        <div class="links">
          $logLink
          <a href="$(Escape-Html "$folderName/meta.json")" target="_blank">meta.json</a>
        </div>
      </div>
      <div class="message">$(Escape-Html $message)</div>
      <div class="pills">$($metaPills.ToString())</div>
      <div class="body-grid">
        <div class="img-box">$imgBlock</div>
        <details open>
          <summary>错误文本 (log_text)</summary>
          <pre>$(Escape-Html $logText)</pre>
        </details>
      </div>
    </article>
"@)
    }

    $queryDisplay = if ([string]::IsNullOrWhiteSpace($Query)) { "(全部)" } else { $Query }
    $reportHtml = @"
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>BetterBTD CLS 错误日志总览 ($exportedCount 条)</title>
  <style>
    :root { color-scheme: dark; --bg: #121418; --card: #1b1f27; --border: #2c3340; --text: #e6ebf5; --muted: #9aa4b5; --accent: #4c8dff; }
    * { box-sizing: border-box; }
    body { margin: 0; padding: 24px; background: var(--bg); color: var(--text); font-family: system-ui, -apple-system, "Segoe UI", sans-serif; line-height: 1.5; }
    header { margin-bottom: 18px; }
    h1 { margin: 0 0 6px; font-size: 20px; }
    .summary { color: var(--muted); font-size: 13px; }
    .filters { display: flex; gap: 8px; margin: 14px 0 20px; flex-wrap: wrap; }
    .filters button { padding: 6px 12px; border-radius: 6px; border: 1px solid var(--border); background: var(--card); color: var(--text); cursor: pointer; }
    .filters button.active { background: var(--accent); border-color: var(--accent); color: #fff; }
    .card { background: var(--card); border: 1px solid var(--border); border-radius: 10px; padding: 14px 16px; margin-bottom: 16px; }
    .card-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; margin-bottom: 8px; }
    .badge { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 12px; font-weight: 600; background: #2d3748; margin-right: 8px; }
    .badge.auto_task_failure { background: #742a2a; color: #fed7d7; }
    .badge.script_failure { background: #744210; color: #fefcbf; }
    .badge.unhandled_exception { background: #553c9a; color: #e9d8fd; }
    .title { font-weight: 600; margin-right: 10px; }
    .time { color: var(--muted); font-size: 12px; }
    .links a { color: #7bb3ff; text-decoration: none; font-size: 12px; margin-left: 10px; }
    .message { font-size: 14px; margin-bottom: 8px; word-break: break-word; }
    .pills { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 12px; }
    .pill { font-size: 12px; background: #13171f; border: 1px solid var(--border); border-radius: 5px; padding: 2px 8px; color: #cbd5e1; }
    .body-grid { display: grid; grid-template-columns: minmax(260px, 420px) 1fr; gap: 14px; align-items: start; }
    @media (max-width: 900px) { .body-grid { grid-template-columns: 1fr; } }
    .thumb { width: 100%; height: auto; border-radius: 6px; border: 1px solid var(--border); display: block; }
    .no-img { padding: 24px; text-align: center; color: var(--muted); background: #101318; border: 1px dashed var(--border); border-radius: 6px; font-size: 13px; }
    details summary { cursor: pointer; font-size: 13px; color: var(--muted); margin-bottom: 6px; }
    pre { margin: 0; background: #101318; border: 1px solid var(--border); border-radius: 6px; padding: 10px; max-height: 360px; overflow: auto; white-space: pre-wrap; word-break: break-word; font-family: ui-monospace, SFMono-Regular, Consolas, monospace; font-size: 12px; }
    .hidden { display: none; }
  </style>
</head>
<body>
  <header>
    <h1>BetterBTD 腾讯云 CLS 错误日志总览</h1>
    <div class="summary">
      Topic: <code>$(Escape-Html $TopicId)</code> · Region: <code>$(Escape-Html $Region)</code> ·
      时间范围: $(Escape-Html ($FromTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))) ~ $(Escape-Html ($ToTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))) ·
      Query: <code>$(Escape-Html $queryDisplay)</code> · 共 <b>$exportedCount</b> 条
    </div>
    <div class="filters">
      <button type="button" class="active" data-filter="all">全部 ($exportedCount)</button>
      <button type="button" data-filter="auto_task_failure">自动任务失败</button>
      <button type="button" data-filter="script_failure">脚本失败</button>
      <button type="button" data-filter="unhandled_exception">未捕获异常</button>
    </div>
  </header>
  <main>
$($cardsHtml.ToString())
  </main>
  <script>
    const buttons = document.querySelectorAll('.filters button');
    const cards = document.querySelectorAll('article.card');
    buttons.forEach(btn => btn.addEventListener('click', () => {
      buttons.forEach(b => b.classList.remove('active'));
      btn.classList.add('active');
      const filter = btn.dataset.filter;
      cards.forEach(card => {
        const match = filter === 'all' || card.dataset.source === filter;
        card.classList.toggle('hidden', !match);
      });
    }));
  </script>
</body>
</html>
"@

    $reportPath = Join-Path $DestinationDir "index.html"
    [System.IO.File]::WriteAllText($reportPath, $reportHtml, $utf8NoBom)
    return [pscustomobject]@{
        ExportedCount = $exportedCount
        OutputDir     = $DestinationDir
        ReportPath    = $reportPath
    }
}

if ($MyInvocation.InvocationName -eq '.') {
    # Dot-sourced for testing helper functions without executing network calls.
    return
}

$resolvedConfigPath = if (-not [string]::IsNullOrWhiteSpace($ConfigPath)) {
    $ConfigPath
} else {
    Join-Path $PSScriptRoot "cls-fetch.local.json"
}

if (Test-Path -LiteralPath $resolvedConfigPath -PathType Leaf) {
    $localConfig = Get-Content -LiteralPath $resolvedConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace($SecretId)) { $SecretId = Get-FieldValue -Obj $localConfig -Name "SecretId" }
    if ([string]::IsNullOrWhiteSpace($SecretKey)) { $SecretKey = Get-FieldValue -Obj $localConfig -Name "SecretKey" }
    if ([string]::IsNullOrWhiteSpace($Token)) { $Token = Get-FieldValue -Obj $localConfig -Name "Token" }
    if (-not $PSBoundParameters.ContainsKey("TopicId")) {
        $cfgTopic = Get-FieldValue -Obj $localConfig -Name "TopicId"
        if (-not [string]::IsNullOrWhiteSpace($cfgTopic)) { $TopicId = $cfgTopic }
    }
    if (-not $PSBoundParameters.ContainsKey("Region")) {
        $cfgRegion = Get-FieldValue -Obj $localConfig -Name "Region"
        if (-not [string]::IsNullOrWhiteSpace($cfgRegion)) { $Region = $cfgRegion }
    }
}

if ([string]::IsNullOrWhiteSpace($SecretId) -or [string]::IsNullOrWhiteSpace($SecretKey)) {
    throw @"
Missing Tencent Cloud read-only credentials.
Set environment variables or create gitignored tools\cls-fetch.local.json (recommended: CAM sub-account with only cls:SearchLog permission):
  `$env:TENCENTCLOUD_SECRET_ID  = "<your-secret-id>"
  `$env:TENCENTCLOUD_SECRET_KEY = "<your-secret-key>"
Then re-run:
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\fetch-cls-logs.ps1 -Hours 24
"@
}

$toTime = if ([string]::IsNullOrWhiteSpace($EndTime)) { [DateTimeOffset]::UtcNow } else { [DateTimeOffset]::Parse($EndTime) }
$fromTime = if ([string]::IsNullOrWhiteSpace($StartTime)) { $toTime.AddHours(-[Math]::Abs($Hours)) } else { [DateTimeOffset]::Parse($StartTime) }
if ($fromTime -ge $toTime) {
    throw "StartTime ($fromTime) must be earlier than EndTime ($toTime)."
}

$effectiveMaxLogs = [Math]::Max(1, $MaxLogs)
$effectivePageSize = [Math]::Min(1000, [Math]::Max(1, $PageSize))

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $repoRoot = Split-Path $PSScriptRoot -Parent
    $OutputDir = Join-Path $repoRoot ("artifacts\cls-logs\" + (Get-Date -Format "yyyyMMdd_HHmmss"))
}

$allResults = New-Object System.Collections.Generic.List[object]
$context = ""
$httpClient = New-Object System.Net.Http.HttpClient
$httpClient.Timeout = [TimeSpan]::FromSeconds(20)

try {
    Write-Host "Querying CLS [$Region / $TopicId] from $($fromTime.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss')) to $($toTime.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss'))..."
    while ($allResults.Count -lt $effectiveMaxLogs) {
        $remaining = $effectiveMaxLogs - $allResults.Count
        $limit = [Math]::Min($effectivePageSize, $remaining)
        $page = Invoke-ClsSearchLogPage `
            -HttpClient $httpClient `
            -SecretId $SecretId `
            -SecretKey $SecretKey `
            -Token $Token `
            -Region $Region `
            -TopicId $TopicId `
            -FromMs $fromTime.ToUnixTimeMilliseconds() `
            -ToMs $toTime.ToUnixTimeMilliseconds() `
            -Query $Query `
            -Limit $limit `
            -Sort $Sort `
            -Context $context

        $pageResults = @()
        if ($page.PSObject.Properties["Results"] -and $null -ne $page.Results) {
            $pageResults = @($page.Results)
        }

        foreach ($item in $pageResults) {
            $allResults.Add($item)
            if ($allResults.Count -ge $effectiveMaxLogs) {
                break
            }
        }

        $listOver = $true
        if ($page.PSObject.Properties["ListOver"] -and $null -ne $page.ListOver) {
            $listOver = [bool]$page.ListOver
        }

        $nextContext = ""
        if ($page.PSObject.Properties["Context"] -and $null -ne $page.Context) {
            $nextContext = [string]$page.Context
        }

        if ($listOver -or [string]::IsNullOrWhiteSpace($nextContext) -or $pageResults.Count -eq 0) {
            break
        }

        $context = $nextContext
    }
}
finally {
    $httpClient.Dispose()
}

$summary = Export-ClsResults `
    -Results ($allResults.ToArray()) `
    -DestinationDir $OutputDir `
    -TopicId $TopicId `
    -Region $Region `
    -FromTime $fromTime `
    -ToTime $toTime `
    -Query $Query

Write-Host "Fetched and unpacked $($summary.ExportedCount) log(s) to: $($summary.OutputDir)"
Write-Host "Summary report: $($summary.ReportPath)"

if ($OpenReport -and (Test-Path -LiteralPath $summary.ReportPath)) {
    Start-Process $summary.ReportPath
}

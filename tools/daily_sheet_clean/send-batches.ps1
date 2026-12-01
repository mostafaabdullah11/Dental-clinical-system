<#
  Owner decision O45 — sends the batches written by `legacy_migration.py emit` to POST /api/manager/finance/legacy-history as the
  Manager (login + CSRF like the web app, the batch's deterministic Idempotency-Key, so a re-run replays and imports nothing twice).
  Prints counts only; writes send-result-<UTC>.json next to the batches. Windows PowerShell 5.1.
    .\send-batches.ps1 -Api https://localhost:5082 -User import.manager -PasswordFile <file> -BatchDir <...\history-clean\batches-confirmed>
#>
param(
  [Parameter(Mandatory)] [string] $Api,
  [Parameter(Mandatory)] [string] $User,
  [Parameter(Mandatory)] [string] $PasswordFile,
  [Parameter(Mandatory)] [string] $BatchDir,
  # Local staging only: accept the ASP.NET development certificate. Refused for any host other than localhost.
  [switch] $TrustLocalhostCertificate
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$Api = $Api.TrimEnd('/')
if ($TrustLocalhostCertificate) {
  if (([Uri]$Api).Host -ne 'localhost') { throw '-TrustLocalhostCertificate is accepted only for https://localhost' }
  Add-Type -TypeDefinition @'
using System.Net; using System.Net.Security; using System.Security.Cryptography.X509Certificates;
public static class LocalhostOnlyTrust {
  public static bool Check(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors) {
    if (errors == SslPolicyErrors.None) return true;
    var request = sender as HttpWebRequest;
    return request != null && request.RequestUri.Host == "localhost";
  }
  public static RemoteCertificateValidationCallback Callback { get { return Check; } }
}
'@
  [Net.ServicePointManager]::ServerCertificateValidationCallback = [LocalhostOnlyTrust]::Callback
}
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Get-Csrf { (Invoke-RestMethod -Uri "$Api/api/auth/csrf" -WebSession $session -UseBasicParsing).token }
function Send-Json($path, $json, $headers) {
  $bytes = [Text.Encoding]::UTF8.GetBytes($json)
  try {
    $r = Invoke-WebRequest -Uri "$Api$path" -Method Post -Body $bytes -ContentType 'application/json; charset=utf-8' -Headers $headers -WebSession $session -UseBasicParsing
    return @{ status = [int]$r.StatusCode; body = ($r.Content | ConvertFrom-Json) }
  } catch [System.Net.WebException] {
    $resp = $_.Exception.Response
    $text = if ($resp) { (New-Object IO.StreamReader($resp.GetResponseStream())).ReadToEnd() } else { '' }
    $code = try { ($text | ConvertFrom-Json).code } catch { $null }
    return @{ status = if ($resp) { [int]$resp.StatusCode } else { 0 }; body = @{ code = $code } }
  }
}
$password = (Get-Content -LiteralPath $PasswordFile -TotalCount 1).Trim()
$login = Send-Json '/api/auth/login' (@{ userName = $User; password = $password } | ConvertTo-Json -Compress) @{ 'X-CSRF-TOKEN' = (Get-Csrf) }
Remove-Variable password
if ($login.status -ne 200) { throw "login failed ($($login.status))" }

$csrf = Get-Csrf   # one token per session: /api/auth/* is rate limited (10 / minute / IP)
$totals = [ordered]@{ entriesImported = 0; entriesAlreadyPresent = 0; openingBalancesImported = 0; openingBalancesAlreadyPresent = 0; replayed = 0 }
$results = @()
foreach ($file in Get-ChildItem -LiteralPath $BatchDir -Filter 'batch-*.json' | Sort-Object Name) {
  $json = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)   # sent byte-for-byte as emitted (no re-serialisation)
  $key = ([IO.File]::ReadAllText([IO.Path]::ChangeExtension($file.FullName, '.key'))).Trim()
  $r = Send-Json '/api/manager/finance/legacy-history' $json @{ 'X-CSRF-TOKEN' = $csrf; 'Idempotency-Key' = $key }
  if ($r.status -eq 400 -and $r.body.code -eq 'csrf_invalid') {
    $csrf = Get-Csrf
    $r = Send-Json '/api/manager/finance/legacy-history' $json @{ 'X-CSRF-TOKEN' = $csrf; 'Idempotency-Key' = $key }
  }
  $results += [ordered]@{ batch = $file.Name; key = $key; status = $r.status; code = $r.body.code }
  if ($r.status -ne 200) { Write-Output "$($file.Name): HTTP $($r.status) $($r.body.code) - stopped (re-run continues safely)"; break }
  foreach ($k in @('entriesImported', 'entriesAlreadyPresent', 'openingBalancesImported', 'openingBalancesAlreadyPresent')) { $totals[$k] += [int]$r.body.$k }
  if ($r.body.replayed) { $totals.replayed += 1 }
  Start-Sleep -Milliseconds 700
}
$out = Join-Path $BatchDir ("send-result-{0}.json" -f (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ'))
[IO.File]::WriteAllText($out, (@{ api = $Api; totals = $totals; batches = $results } | ConvertTo-Json -Depth 4), [Text.Encoding]::UTF8)
$totals.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }
"batches sent: $($results.Count); failed: $(@($results | Where-Object { $_.status -ne 200 }).Count)"

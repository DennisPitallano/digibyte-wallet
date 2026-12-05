#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs NodeApi next to an existing DigiByte Core full node on Windows, so the Railway
    node-proxy can use this machine as a node for nodeapi.dgbwallet.app.

.DESCRIPTION
    Run from the extracted nodeapi-win-x64 package (this script sits next to DigiByte.NodeApi.exe),
    in an elevated Windows PowerShell. It:
      1. reads rpcuser/rpcpassword from the node's digibyte.conf and checks RPC answers on 127.0.0.1
      2. copies NodeApi to -InstallDir and writes its settings (secrets readable by SYSTEM and
         Administrators only)
      3. registers a scheduled task that starts NodeApi at boot as SYSTEM and restarts it on failure
      4. allows TCP 5260 from the tailnet (100.64.0.0/10) only
      5. starts it and prints the health check and this machine's Tailscale address

    Re-running it updates the program files and keeps the existing settings and data.
    The node's RPC never leaves this machine: NodeApi talks to it on 127.0.0.1.

    Runbook: docs/HOME_NODE.md ("Adding another node").

.PARAMETER ConfPath
    The node's digibyte.conf. Default: %APPDATA%\DigiByte\digibyte.conf of the user running this.

.PARAMETER RpcPort
    The node's mainnet RPC port. Default 14022.

.PARAMETER InstallDir
    Where NodeApi is installed. Default C:\DigiByteNodeApi.

.PARAMETER WalletOrigins
    Comma-separated wallet origins allowed by CORS on write routes.
#>
param(
    [string]$ConfPath = (Join-Path $env:APPDATA 'DigiByte\digibyte.conf'),
    [int]$RpcPort = 14022,
    [string]$InstallDir = 'C:\DigiByteNodeApi',
    [string]$WalletOrigins = 'https://dgbwallet.app,https://pay.dgbwallet.app',
    [int]$ApiPort = 5260
)

$ErrorActionPreference = 'Stop'
$TaskName = 'DigiByte NodeApi'
$Source = $PSScriptRoot

function Write-Step([string]$Text) { Write-Host "==> $Text" -ForegroundColor Cyan }

# --- 1. Node RPC settings -------------------------------------------------------------------
Write-Step "Reading RPC settings from $ConfPath"
if (-not (Test-Path $ConfPath)) {
    throw "digibyte.conf not found at $ConfPath. Pass -ConfPath with the node's config file."
}
$conf = @{}
foreach ($line in Get-Content $ConfPath) {
    $t = $line.Trim()
    if ($t -eq '' -or $t.StartsWith('#') -or $t.StartsWith('[')) { continue }
    $kv = $t -split '=', 2
    if ($kv.Count -eq 2 -and -not $conf.ContainsKey($kv[0].Trim())) { $conf[$kv[0].Trim()] = $kv[1].Trim() }
}
if (-not $conf['rpcuser'] -or -not $conf['rpcpassword']) {
    throw "digibyte.conf has no rpcuser/rpcpassword. Add both (a long random password), keep rpcbind=127.0.0.1 and rpcallowip=127.0.0.1, restart the node, then run this again."
}
if ($conf['server'] -ne '1') { Write-Warning "digibyte.conf does not set server=1; RPC may be off." }
if ($conf['rpcallowip'] -match '0\.0\.0\.0' -or $conf['rpcbind'] -match '0\.0\.0\.0') {
    Write-Warning "digibyte.conf allows RPC from other machines (rpcbind/rpcallowip 0.0.0.0). NodeApi only needs 127.0.0.1; consider restricting it."
}
if ($conf['prune'] -and $conf['prune'] -ne '0') { Write-Warning "The node is pruned (prune=$($conf['prune'])). DigiDollar history and old transaction lookups need prune=0 and txindex=1." }
if ($conf['txindex'] -ne '1') { Write-Warning "digibyte.conf does not set txindex=1. Full transaction lookups need it." }

$pair = "$($conf['rpcuser']):$($conf['rpcpassword'])"
$auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($pair))
$body = '{"jsonrpc":"1.0","id":"install","method":"getblockchaininfo","params":[]}'
try {
    $info = (Invoke-RestMethod -Uri "http://127.0.0.1:$RpcPort/" -Method Post -Body $body -ContentType 'text/plain' -Headers @{ Authorization = $auth } -TimeoutSec 15).result
} catch {
    throw "The node's RPC did not answer on 127.0.0.1:$RpcPort with those credentials: $($_.Exception.Message)"
}
Write-Host ("    chain={0} blocks={1} headers={2} pruned={3}" -f $info.chain, $info.blocks, $info.headers, $info.pruned)
if ($info.chain -ne 'main') { throw "The node is on '$($info.chain)', not mainnet." }
if ($info.initialblockdownload) { Write-Warning "The node is still syncing. The proxy only sends wallet traffic to it once NodeApi reports status ok." }

# --- 2. Program files and settings ----------------------------------------------------------
$exe = Join-Path $Source 'DigiByte.NodeApi.exe'
if (-not (Test-Path $exe)) { throw "DigiByte.NodeApi.exe not found next to this script. Run it from the extracted package." }

Write-Step "Installing to $InstallDir"
if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Get-Process -Name 'DigiByte.NodeApi' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}
$appDir = Join-Path $InstallDir 'app'
$dataDir = Join-Path $InstallDir 'data'
New-Item -ItemType Directory -Force -Path $appDir, $dataDir | Out-Null
Get-ChildItem -Path $Source -Exclude 'Install-NodeApi.ps1' | Copy-Item -Destination $appDir -Recurse -Force

$envFile = Join-Path $InstallDir 'nodeapi.env'
$writeKey = $null
if (Test-Path $envFile) {
    $existing = Get-Content $envFile | Where-Object { $_ -like 'NODEAPI_WRITE_KEY=*' }
    if ($existing) { $writeKey = ($existing -split '=', 2)[1] }
}
if (-not $writeKey) {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $writeKey = ([Convert]::ToBase64String($bytes)) -replace '[+/=]', ''
}

$settings = [ordered]@{
    ASPNETCORE_ENVIRONMENT        = 'Production'
    PORT                          = "$ApiPort"
    DIGIBYTE_HOST                 = '127.0.0.1'
    DigiByteNode__MainnetPort     = "$RpcPort"
    DIGIBYTE_RPC_USER             = $conf['rpcuser']
    DIGIBYTE_RPC_PASSWORD         = $conf['rpcpassword']
    DIGIBYTE_TESTNET              = 'false'
    DigiByteNode__FaucetEnabled   = 'false'
    DIGIDOLLAR_ENABLED            = 'true'
    # A single space, not empty: Windows drops empty variables, and NodeApi would then fall back
    # to its default node wallet. Blank means no node wallet, so the fee-reserve monitor stays idle.
    DIGIDOLLAR_WALLET             = ' '
    DIGIDOLLAR_INDEX_DB           = (Join-Path $dataDir 'dd-index.db')
    NODEAPI_METRICS_DB            = (Join-Path $dataDir 'metrics.db')
    NODEAPI_WRITE_KEY             = $writeKey
    NODEAPI_WALLET_ORIGINS        = $WalletOrigins
    DGB_RECOMMENDED_VERSION       = '9.26.7'
}
$settings.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" } | Set-Content -Path $envFile -Encoding ASCII

# Settings hold the RPC password and write key: SYSTEM and Administrators only.
& icacls.exe $envFile /inheritance:r /grant:r '*S-1-5-18:F' '*S-1-5-32-544:F' | Out-Null

$runner = Join-Path $InstallDir 'run-nodeapi.ps1'
@"
# Started by the '$TaskName' scheduled task. Loads nodeapi.env and runs NodeApi in the foreground.
`$ErrorActionPreference = 'Stop'
foreach (`$line in Get-Content '$envFile') {
    `$kv = `$line -split '=', 2
    if (`$kv.Count -eq 2) { [Environment]::SetEnvironmentVariable(`$kv[0], `$kv[1], 'Process') }
}
Set-Location '$appDir'
& '$(Join-Path $appDir 'DigiByte.NodeApi.exe')' *>> '$(Join-Path $dataDir 'nodeapi.log')'
exit `$LASTEXITCODE
"@ | Set-Content -Path $runner -Encoding ASCII

# --- 3. Scheduled task: at boot, as SYSTEM, restart on failure ------------------------------
Write-Step "Registering scheduled task '$TaskName'"
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$runner`""
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$taskSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -StartWhenAvailable
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings -Force | Out-Null

# --- 4. Firewall: tailnet only --------------------------------------------------------------
Write-Step "Allowing TCP $ApiPort from the tailnet (100.64.0.0/10) only"
Get-NetFirewallRule -DisplayName 'DigiByte NodeApi (tailnet)' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'DigiByte NodeApi (tailnet)' -Direction Inbound -Protocol TCP -LocalPort $ApiPort `
    -RemoteAddress '100.64.0.0/10' -Action Allow -Profile Any | Out-Null

# --- 5. Start and check ---------------------------------------------------------------------
Write-Step "Starting NodeApi"
Start-ScheduledTask -TaskName $TaskName
$health = $null
for ($i = 0; $i -lt 30 -and -not $health; $i++) {
    Start-Sleep -Seconds 2
    try { $health = Invoke-RestMethod -Uri "http://127.0.0.1:$ApiPort/api/health" -TimeoutSec 5 } catch { }
}
if (-not $health) {
    throw "NodeApi did not answer on port $ApiPort within 60 s. See $(Join-Path $dataDir 'nodeapi.log')."
}
Write-Host ("    status={0} network={1} blocks={2} peers={3} txindex={4}" -f $health.status, $health.network, $health.blocks, $health.peers, $health.txindex) -ForegroundColor Green

$tsExe = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
$tsIp = $null
if (Test-Path $tsExe) { $tsIp = (& $tsExe ip -4 2>$null | Select-Object -First 1) }
Write-Host ''
if ($tsIp) {
    Write-Host "Done. This node's tailnet address for the proxy: $($tsIp):$ApiPort" -ForegroundColor Green
    Write-Host "Next: add $tsIp to the Tailscale access rule, and put '$($tsIp):$ApiPort' in the proxy's UPSTREAM (docs/HOME_NODE.md)."
} else {
    Write-Warning "Tailscale is not installed or not signed in on this machine. Install it, sign in, run 'tailscale ip -4', then follow docs/HOME_NODE.md."
}

#Requires -RunAsAdministrator
<#
.SYNOPSIS
    One script that turns a Windows machine running a DigiByte Core full node into a node for
    nodeapi.dgbwallet.app (the Railway node-proxy).

.DESCRIPTION
    Run from the extracted nodeapi-win-x64 package (this script sits next to DigiByte.NodeApi.exe),
    in an elevated PowerShell:

        powershell -ExecutionPolicy Bypass -File .\Setup-HomeNode.ps1

    It does, in order:
      1. Node config: finds digibyte.conf, backs it up, and adds what is missing: server=1,
         txindex=1, rpcuser/rpcpassword (generated), rpcbind/rpcallowip=127.0.0.1. It never turns
         pruning off by itself (that needs a full re-download); it stops and explains instead.
         If it changed anything, it waits while you restart DigiByte Core.
      2. Checks the node's RPC on 127.0.0.1 (mainnet, not pruned).
      3. Tailscale: installs it with winget if missing, signs in (a browser opens), and turns on
         "Run unattended" so it works before anyone logs in.
      4. NodeApi: installs it to C:\DigiByteNodeApi, settings readable by SYSTEM and Administrators
         only, a scheduled task that starts it at boot as SYSTEM and restarts it on failure, and a
         firewall rule for TCP 5260 from the tailnet (100.64.0.0/10) only.
      5. Prints the lines to paste into the Tailscale access rule and the Railway UPSTREAM variable.

    Safe to run again: it keeps existing settings, data and RPC credentials, and updates the program.
    Runbook: docs/HOME_NODE.md ("Adding another node").

.PARAMETER ConfPath
    The node's digibyte.conf, if it is not found automatically.

.PARAMETER RpcPort
    The node's mainnet RPC port. Default 14022.

.PARAMETER InstallDir
    Where NodeApi is installed. Default C:\DigiByteNodeApi.

.PARAMETER SkipTailscale
    Do not install or sign in to Tailscale (for re-runs when it is already set up).
#>
param(
    [string]$ConfPath,
    [int]$RpcPort = 14022,
    [string]$InstallDir = 'C:\DigiByteNodeApi',
    [string]$WalletOrigins = 'https://dgbwallet.app,https://pay.dgbwallet.app',
    [int]$ApiPort = 5260,
    [switch]$SkipTailscale
)

$ErrorActionPreference = 'Stop'
$TaskName = 'DigiByte NodeApi'
$Source = $PSScriptRoot
$ExistingProxyNode = '100.64.145.94'   # the first home node, already in the access rule

function Write-Step([string]$Text) { Write-Host ''; Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "    $Text" -ForegroundColor Green }
function New-Secret {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return ([Convert]::ToBase64String($bytes)) -replace '[+/=]', ''
}

# Reads the global (top) part of digibyte.conf into a hashtable; settings under [main]/[test]
# sections are read too, top-level values win.
function Read-NodeConf([string]$Path) {
    $values = @{}
    foreach ($line in Get-Content $Path) {
        $t = $line.Trim()
        if ($t -eq '' -or $t.StartsWith('#') -or $t.StartsWith('[')) { continue }
        $kv = $t -split '=', 2
        if ($kv.Count -eq 2 -and -not $values.ContainsKey($kv[0].Trim())) { $values[$kv[0].Trim()] = $kv[1].Trim() }
    }
    return $values
}

# tailscale.exe writes to stderr when not signed in; in Windows PowerShell 5.1 that becomes a
# terminating error under $ErrorActionPreference = 'Stop', so run it with errors relaxed.
function Invoke-Tailscale {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $script:tsExe @args 2>$null } catch { } finally { $ErrorActionPreference = $prev }
}

function Invoke-NodeRpc([string]$User, [string]$Password, [string]$Method) {
    $auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($User):$($Password)"))
    $body = '{"jsonrpc":"1.0","id":"setup","method":"' + $Method + '","params":[]}'
    return (Invoke-RestMethod -Uri "http://127.0.0.1:$RpcPort/" -Method Post -Body $body -ContentType 'text/plain' `
        -Headers @{ Authorization = $auth } -TimeoutSec 15).result
}

if (-not (Test-Path (Join-Path $Source 'DigiByte.NodeApi.exe'))) {
    throw "DigiByte.NodeApi.exe not found next to this script. Extract the whole nodeapi-win-x64 package and run the script from that folder."
}

# --- 1. Node config ---------------------------------------------------------------------------
Write-Step "Step 1/5: DigiByte Core config"
if (-not $ConfPath) {
    # This window runs as Administrator, which may be a different account from the one running
    # the node, so look in every user profile.
    $found = @(Get-ChildItem 'C:\Users\*\AppData\Roaming\DigiByte\digibyte.conf' -ErrorAction SilentlyContinue)
    if ($found.Count -eq 1) {
        $ConfPath = $found[0].FullName
    } elseif ($found.Count -gt 1) {
        Write-Host "    Found more than one digibyte.conf:"
        for ($i = 0; $i -lt $found.Count; $i++) { Write-Host "      [$($i + 1)] $($found[$i].FullName)" }
        $pick = Read-Host "    Which one belongs to the full node? Number"
        $ConfPath = $found[[int]$pick - 1].FullName
    } else {
        $dataDirs = @(Get-ChildItem 'C:\Users\*\AppData\Roaming\DigiByte' -Directory -ErrorAction SilentlyContinue)
        if ($dataDirs.Count -eq 1) {
            $ConfPath = Join-Path $dataDirs[0].FullName 'digibyte.conf'
            Write-Host "    No digibyte.conf yet; it will be created in $($dataDirs[0].FullName)"
        } else {
            throw "Could not find the node's data folder. Run again with -ConfPath 'X:\path\to\digibyte.conf'."
        }
    }
}
Write-Host "    Config: $ConfPath"
if (-not (Test-Path $ConfPath)) { New-Item -ItemType File -Path $ConfPath -Force | Out-Null }

$conf = Read-NodeConf $ConfPath
if ($conf['prune'] -and $conf['prune'] -ne '0') {
    throw @"
digibyte.conf has prune=$($conf['prune']). A full node for the wallet needs prune=0 and txindex=1.
This script does not change that by itself: if the node has already deleted old blocks, turning
pruning off means downloading the whole chain again (-reindex), which takes a long time.
To proceed: remove the prune line, add txindex=1, restart DigiByte Core with -reindex, wait for
it to sync, then run this script again.
"@
}

$wanted = [ordered]@{
    server      = '1'
    txindex     = '1'
    rpcuser     = $(if ($conf['rpcuser']) { $conf['rpcuser'] } else { 'dgbnode' })
    rpcpassword = $(if ($conf['rpcpassword']) { $conf['rpcpassword'] } else { New-Secret })
    rpcbind     = '127.0.0.1'
    rpcallowip  = '127.0.0.1'
}
$missing = [ordered]@{}
foreach ($k in $wanted.Keys) {
    if (-not $conf.ContainsKey($k)) { $missing[$k] = $wanted[$k] }
}
foreach ($k in 'server', 'txindex') {
    if ($conf.ContainsKey($k) -and $conf[$k] -ne '1') { throw "digibyte.conf has $k=$($conf[$k]); set it to 1 (or remove the line) and run again." }
}
if ($conf['rpcallowip'] -match '0\.0\.0\.0' -or $conf['rpcbind'] -match '0\.0\.0\.0') {
    Write-Warning "digibyte.conf allows RPC from other machines (rpcbind/rpcallowip 0.0.0.0). NodeApi only needs 127.0.0.1; consider removing those lines."
}

$confChanged = $false
if ($missing.Count -gt 0) {
    $backup = "$ConfPath.bak-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
    Copy-Item $ConfPath $backup
    $lines = @(Get-Content $ConfPath)
    $insertAt = 0
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim().StartsWith('[')) { break }; $insertAt = $i + 1 }
    $add = @('# Added by Setup-HomeNode.ps1 (nodeapi.dgbwallet.app)') + @($missing.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" })
    $before = if ($insertAt -gt 0) { $lines[0..($insertAt - 1)] } else { @() }
    $after = if ($insertAt -lt $lines.Count) { $lines[$insertAt..($lines.Count - 1)] } else { @() }
    @($before) + $add + @($after) | Set-Content -Path $ConfPath -Encoding ASCII
    $confChanged = $true
    Write-Ok "Added: $(($missing.Keys | ForEach-Object { if ($_ -eq 'rpcpassword') { 'rpcpassword (generated)' } else { "$_=$($missing[$_])" } }) -join ', ')"
    Write-Host "    Backup: $backup"
    if ($missing.Contains('txindex')) {
        Write-Warning "txindex was off. After the restart the node builds the transaction index in the background (can take hours). The proxy only sends wallet traffic once the node reports status ok."
    }
} else {
    Write-Ok "Already has everything needed."
}
$conf = Read-NodeConf $ConfPath

# --- 2. Node RPC ------------------------------------------------------------------------------
Write-Step "Step 2/5: Checking the node's RPC on 127.0.0.1:$RpcPort"
if ($confChanged) {
    Write-Host "    digibyte.conf changed, so DigiByte Core must restart to use it." -ForegroundColor Yellow
    Write-Host "    Close DigiByte Core normally (File > Exit, or 'digibyte-cli stop'), wait until it has fully exited, then start it again."
    [void](Read-Host "    Press Enter once DigiByte Core is running again")
}
$info = $null
for ($attempt = 1; -not $info; $attempt++) {
    try {
        $info = Invoke-NodeRpc $conf['rpcuser'] $conf['rpcpassword'] 'getblockchaininfo'
    } catch {
        if ($attempt -ge 20) { throw "The node's RPC still does not answer on 127.0.0.1:$RpcPort with the credentials in digibyte.conf: $($_.Exception.Message)" }
        if ($attempt -eq 1) { Write-Host "    Waiting for the node's RPC (it answers once the node has loaded)..." }
        Start-Sleep -Seconds 15
    }
}
Write-Host ("    chain={0} blocks={1} headers={2} pruned={3}" -f $info.chain, $info.blocks, $info.headers, $info.pruned)
if ($info.chain -ne 'main') { throw "The node is on '$($info.chain)', not mainnet." }
if ($info.pruned) { throw "The node reports pruned=true. It needs to be a full node (see step 1)." }
if ($info.initialblockdownload) { Write-Warning "The node is still syncing. The proxy only sends wallet traffic to it once NodeApi reports status ok." }
Write-Ok "RPC works."

# --- 3. Tailscale -----------------------------------------------------------------------------
Write-Step "Step 3/5: Tailscale"
$tsExe = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
$tsIp = $null
if ($SkipTailscale) {
    Write-Host "    Skipped (-SkipTailscale)."
} else {
    if (-not (Test-Path $tsExe)) {
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
            throw "Tailscale is not installed and winget is not available. Install Tailscale from https://tailscale.com/download/windows, then run this script again."
        }
        Write-Host "    Installing Tailscale with winget..."
        & winget install --id Tailscale.Tailscale --exact --source winget --silent --accept-package-agreements --accept-source-agreements
        for ($i = 0; $i -lt 30 -and -not (Test-Path $tsExe); $i++) { Start-Sleep -Seconds 2 }
        if (-not (Test-Path $tsExe)) { throw "Tailscale did not install. Install it from https://tailscale.com/download/windows and run again." }
    }
    $tsIp = (Invoke-Tailscale ip -4 | Select-Object -First 1)
    if (-not $tsIp) {
        Write-Host "    Signing in to Tailscale: a browser window opens. Use the SAME account as your other node." -ForegroundColor Yellow
        Invoke-Tailscale up --unattended
        for ($i = 0; $i -lt 60 -and -not $tsIp; $i++) { Start-Sleep -Seconds 3; $tsIp = (Invoke-Tailscale ip -4 | Select-Object -First 1) }
        if (-not $tsIp) { throw "Tailscale is not signed in. Sign in from the Tailscale tray icon, then run this script again." }
    } else {
        # Already signed in: make sure it keeps running before anyone logs in to Windows.
        Invoke-Tailscale set --unattended
    }
    Write-Ok "Tailscale address: $tsIp (Run unattended on)"
}

# --- 4. NodeApi -------------------------------------------------------------------------------
Write-Step "Step 4/5: Installing NodeApi to $InstallDir"
if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Get-Process -Name 'DigiByte.NodeApi' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}
$appDir = Join-Path $InstallDir 'app'
$dataDir = Join-Path $InstallDir 'data'
New-Item -ItemType Directory -Force -Path $appDir, $dataDir | Out-Null
Get-ChildItem -Path $Source -Exclude '*.ps1' | Copy-Item -Destination $appDir -Recurse -Force

$envFile = Join-Path $InstallDir 'nodeapi.env'
$writeKey = $null
if (Test-Path $envFile) {
    $existing = Get-Content $envFile | Where-Object { $_ -like 'NODEAPI_WRITE_KEY=*' }
    if ($existing) { $writeKey = ($existing -split '=', 2)[1] }
}
if (-not $writeKey) { $writeKey = New-Secret }

$settings = [ordered]@{
    ASPNETCORE_ENVIRONMENT      = 'Production'
    PORT                        = "$ApiPort"
    DIGIBYTE_HOST               = '127.0.0.1'
    DigiByteNode__MainnetPort   = "$RpcPort"
    DIGIBYTE_RPC_USER           = $conf['rpcuser']
    DIGIBYTE_RPC_PASSWORD       = $conf['rpcpassword']
    DIGIBYTE_TESTNET            = 'false'
    DigiByteNode__FaucetEnabled = 'false'
    DIGIDOLLAR_ENABLED          = 'true'
    # A single space, not empty: Windows drops empty variables, and NodeApi would then fall back
    # to its default node wallet. Blank means no node wallet, so the fee-reserve monitor stays idle.
    DIGIDOLLAR_WALLET           = ' '
    DIGIDOLLAR_INDEX_DB         = (Join-Path $dataDir 'dd-index.db')
    NODEAPI_METRICS_DB          = (Join-Path $dataDir 'metrics.db')
    NODEAPI_WRITE_KEY           = $writeKey
    NODEAPI_WALLET_ORIGINS      = $WalletOrigins
    DGB_RECOMMENDED_VERSION     = '9.26.7'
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

$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$runner`""
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$taskSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -StartWhenAvailable
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings -Force | Out-Null

Get-NetFirewallRule -DisplayName 'DigiByte NodeApi (tailnet)' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'DigiByte NodeApi (tailnet)' -Direction Inbound -Protocol TCP -LocalPort $ApiPort `
    -RemoteAddress '100.64.0.0/10' -Action Allow -Profile Any | Out-Null

Start-ScheduledTask -TaskName $TaskName
$health = $null
for ($i = 0; $i -lt 30 -and -not $health; $i++) {
    Start-Sleep -Seconds 2
    try { $health = Invoke-RestMethod -Uri "http://127.0.0.1:$ApiPort/api/health" -TimeoutSec 5 } catch { }
}
if (-not $health) { throw "NodeApi did not answer on port $ApiPort within 60 s. See $(Join-Path $dataDir 'nodeapi.log')." }
Write-Ok ("NodeApi running: status={0} network={1} blocks={2} peers={3} txindex={4}" -f $health.status, $health.network, $health.blocks, $health.peers, $health.txindex)
Write-Host "    Starts at boot (scheduled task '$TaskName'); log: $(Join-Path $dataDir 'nodeapi.log')"

# --- 5. What to paste elsewhere ---------------------------------------------------------------
Write-Step "Step 5/5: Finish in the Tailscale admin console and Railway"
if ($tsIp) {
    Write-Host @"

  a) Tailscale admin console > Access controls > JSON editor: change the node-proxy rule to

       {"src": ["tag:node-proxy"], "dst": ["$ExistingProxyNode", "$tsIp"], "ip": ["tcp:$ApiPort"]},

     then Save.

  b) Railway > node-proxy > Variables: set UPSTREAM to (this node first, it is synced):

       $($tsIp):$ApiPort $($ExistingProxyNode):$ApiPort

     then redeploy. The deploy log should show: probe $($tsIp):$($ApiPort): "status":"ok"

"@ -ForegroundColor White
    Write-Host "Done." -ForegroundColor Green
} else {
    Write-Host "  Tailscale was skipped. Get this machine's address with 'tailscale ip -4', add it to the node-proxy access rule, and add '<address>:$ApiPort' to UPSTREAM (docs/HOME_NODE.md)."
}

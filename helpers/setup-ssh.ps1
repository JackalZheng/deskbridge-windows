<#
.SYNOPSIS
  One-time SSH setup for DeskBridge (run elevated; DeskBridge's Setup window does that for you).

.DESCRIPTION
  Idempotent. Safe to run again.
    1. Installs the OpenSSH Server Windows capability if it is missing
       (sshd.exe and the sshd service are checked first; the slower
       Features on Demand query runs only when those are missing).
    2. Sets the sshd service to Automatic and starts it if it is not
       already running. It is not restarted if it is already running.
    3. Creates or updates the firewall rule 'DeskBridge sshd (Tailscale only)':
       TCP 22 inbound from 100.64.0.0/10 only. The rule is verified before
       the default OpenSSH-Server-In-TCP rule is disabled (and only if that
       default rule allows connections from Any address). Other rules that
       open TCP 22 are listed and warned about, not disabled automatically.
    4. Adds ONE public key (from -PublicKey, -PublicKeyFile, the clipboard,
       or a prompt) to administrators_authorized_keys (target user is an
       administrator; the file is restricted to Administrators and SYSTEM)
       or to ~\.ssh\authorized_keys. A key that is already there is not
       added twice. An existing file is backed up before it is changed.
       The summary shows the key fingerprint, never the key itself.
  It prints a summary at the end.

.PARAMETER PublicKey
  One public key line: ssh-ed25519 / ssh-rsa / ecdsa-sha2-* followed by the key data.
  If omitted, a -PublicKeyFile, the clipboard (interactive runs), or a prompt is used.

.PARAMETER PublicKeyFile
  Read the public key from this file (one key; comment lines starting with # are ignored).

.PARAMETER Clipboard
  Read the public key from the clipboard. Interactive runs also try the clipboard
  automatically when no -PublicKey or -PublicKeyFile was given.

.PARAMETER TargetUser
  The Windows user who will be logged in to over SSH (DOMAIN\name). Defaults to the
  current user. DeskBridge passes the signed-in user, which matters when the
  elevation prompt was answered with a different administrator account.

.PARAMETER DryRun
  Show what would change and change nothing. Does not need elevation. (-WhatIf is an alias.)

.PARAMETER KeysOnly
  Only add the key; skip the OpenSSH install, the service and the firewall.

.PARAMETER AuthorizedKeysPath
  Write the key to this file instead of the default location (tests).

.PARAMETER NoPrompt
  Never ask anything and do not wait for Enter at the end. Does not read the
  clipboard unless -Clipboard is also passed.
#>
[CmdletBinding()]
param(
    [string]$PublicKey,
    [string]$PublicKeyFile,
    [switch]$Clipboard,
    [string]$TargetUser,
    [Alias('WhatIf')][switch]$DryRun,
    [switch]$KeysOnly,
    [string]$AuthorizedKeysPath,
    [switch]$NoPrompt
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$RuleName = 'DeskBridge sshd (Tailscale only)'
$DefaultRuleName = 'OpenSSH-Server-In-TCP'
$TailnetRange = '100.64.0.0/10'
$AdminsSid = 'S-1-5-32-544'
$SystemSid = 'S-1-5-18'
$OpenSshDir = Join-Path $env:WINDIR 'System32\OpenSSH'
$SshdPath = Join-Path $OpenSshDir 'sshd.exe'
$SshKeygenPath = Join-Path $OpenSshDir 'ssh-keygen.exe'
$KeyTypes = @('ssh-ed25519', 'ssh-rsa', 'ecdsa-sha2-nistp256', 'ecdsa-sha2-nistp384',
              'ecdsa-sha2-nistp521', 'sk-ssh-ed25519@openssh.com', 'sk-ecdsa-sha2-nistp256@openssh.com')

$Summary = New-Object System.Collections.Generic.List[string]

function Add-Summary([string]$Text) { $script:Summary.Add($Text) }
function Write-Step([string]$Text) { Write-Host "[*] $Text" }

# Runs a change, or only says what it would do when -DryRun is set.
function Invoke-Change([string]$Description, [scriptblock]$Action) {
    if ($DryRun) {
        Write-Host "[dry-run] would: $Description"
        return
    }
    Write-Step $Description
    & $Action
}

function Get-Phrase([string]$Done, [string]$Would) {
    if ($DryRun) { return $Would }
    return $Done
}

function Test-Elevated {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-OpenSshInstallHelp([string]$Reason) {
    return @"
$Reason

No firewall or service changes were made. Install OpenSSH Server another way, then run this script again:
  winget install Microsoft.OpenSSH.Preview
  or Settings -> System -> Optional features -> Add a feature -> OpenSSH Server
  or: Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0
"@
}

# Returns $null when the line is a plausible public key, otherwise the reason it is not.
function Test-PublicKeyLine([string]$Line) {
    if ([string]::IsNullOrWhiteSpace($Line)) { return 'it is empty' }
    $text = $Line.Trim()
    if ($text -match 'PRIVATE KEY') {
        return 'that is a private key; use the public key (one line starting with ssh-ed25519, ssh-rsa or ecdsa-sha2-*)'
    }
    if ($text -match '-----BEGIN') {
        return 'that looks like a PEM block, not a single-line public key'
    }
    if ($text -match '[\r\n]') { return 'it must be a single line' }
    $parts = $text -split '\s+', 3
    if ($parts.Count -lt 2) { return 'expected "<type> <key data> [comment]"' }
    if ($KeyTypes -notcontains $parts[0]) {
        return "unsupported key type '$($parts[0])' (use ssh-ed25519, ssh-rsa or ecdsa-sha2-*)"
    }
    if ($parts[1] -notmatch '^[A-Za-z0-9+/]+={0,3}$') { return 'the key data is not valid base64' }
    try { $blob = [Convert]::FromBase64String($parts[1]) } catch { return 'the key data is not valid base64' }
    if ($blob.Length -lt 8) { return 'the key data is too short' }
    $length = ([int]$blob[0] -shl 24) -bor ([int]$blob[1] -shl 16) -bor ([int]$blob[2] -shl 8) -bor [int]$blob[3]
    if ($length -le 0 -or $length -gt ($blob.Length - 4)) { return 'the key data is malformed' }
    $inner = [Text.Encoding]::ASCII.GetString($blob, 4, $length)
    if ($inner -ne $parts[0]) { return "the key data is a '$inner' key but the line says '$($parts[0])'" }
    if ($parts.Count -eq 3 -and $parts[2] -match '[^\x20-\x7E]') { return 'the comment may only contain printable ASCII' }
    return $null
}

function Get-PublicKeyFromText([string]$Text, [string]$Source) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    if ($Text -match 'PRIVATE KEY') {
        throw "That does not look like an SSH public key: that is a private key from ${Source}; use the public key (one line starting with ssh-ed25519, ssh-rsa or ecdsa-sha2-*)."
    }
    if ($Text -match '-----BEGIN') {
        throw "That does not look like an SSH public key: $Source looks like a PEM block, not a single-line public key."
    }
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($row in ($Text -split "`r?`n")) {
        $line = $row.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith('#')) { continue }
        $found.Add($line)
    }
    if ($found.Count -eq 0) { return $null }
    if ($found.Count -gt 1) {
        throw "That does not look like an SSH public key: $Source contains more than one key line; pass a single public key."
    }
    $problem = Test-PublicKeyLine $found[0]
    if ($problem) { throw "That does not look like an SSH public key: $problem." }
    return $found[0]
}

function Get-ClipboardText {
    try {
        $clip = Get-Clipboard -Raw -ErrorAction Stop
        if ($null -ne $clip) { return [string]$clip }
    } catch { }
    return $null
}

function Get-KeyFingerprint([string]$Line) {
    if (-not (Test-Path -LiteralPath $SshKeygenPath)) { return $null }
    $temp = [IO.Path]::GetTempFileName()
    try {
        $encoding = New-Object System.Text.UTF8Encoding($false)
        [IO.File]::WriteAllText($temp, $Line.Trim() + "`n", $encoding)
        $output = & $SshKeygenPath -lf $temp 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { return $null }
        $fp = ($output -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
        if ($fp) { return $fp.Trim() }
        return $null
    } catch {
        return $null
    } finally {
        Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue
    }
}

function Format-FingerprintSuffix([string]$Line) {
    $fp = Get-KeyFingerprint $Line
    if ($fp) { return " (fingerprint $fp)" }
    return ''
}

function Test-LocalPortCoversSsh($LocalPort, [switch]$EmptyMeansAny) {
    if ($null -eq $LocalPort) { return [bool]$EmptyMeansAny }
    $anyItem = $false
    foreach ($item in @($LocalPort)) {
        $text = [string]$item
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        $anyItem = $true
        foreach ($part in ($text -split ',')) {
            $part = $part.Trim()
            if ($part -eq 'Any' -or $part -eq '*' -or $part -eq '22') { return $true }
            $range = $part -split '-', 2
            if ($range.Count -eq 2) {
                $lo = 0
                $hi = 0
                if ([int]::TryParse($range[0], [ref]$lo) -and [int]::TryParse($range[1], [ref]$hi)) {
                    if ($lo -gt $hi) { $tmp = $lo; $lo = $hi; $hi = $tmp }
                    if ($lo -le 22 -and $hi -ge 22) { return $true }
                }
            }
        }
    }
    if (-not $anyItem) { return [bool]$EmptyMeansAny }
    return $false
}

function Convert-SubnetMaskToPrefix([string]$Mask) {
    $parts = $Mask -split '\.'
    if ($parts.Count -ne 4) { return $null }
    $bits = 0
    $seenZero = $false
    foreach ($p in $parts) {
        $n = 0
        if (-not [int]::TryParse($p, [ref]$n) -or $n -lt 0 -or $n -gt 255) { return $null }
        $binary = [Convert]::ToString($n, 2).PadLeft(8, '0')
        if ($binary -notmatch '^1*0*$') { return $null }
        $ones = @($binary.ToCharArray() | Where-Object { $_ -eq '1' }).Count
        if ($seenZero -and $ones -gt 0) { return $null }
        if ($ones -lt 8) { $seenZero = $true }
        $bits += $ones
    }
    return $bits
}

function Normalize-AddressToken([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $Text }
    $t = $Text.Trim()
    if ($t -eq '*' -or $t -eq 'Any') { return 'Any' }
    if ($t -eq $TailnetRange) { return $TailnetRange }
    if ($t -match '^(\d+\.\d+\.\d+\.\d+)/(\d+\.\d+\.\d+\.\d+)$') {
        $prefix = Convert-SubnetMaskToPrefix $Matches[2]
        if ($null -ne $prefix) {
            $cidr = "$($Matches[1])/$prefix"
            if ($cidr -eq $TailnetRange) { return $TailnetRange }
            return $cidr
        }
    }
    return $t
}

function Get-RemoteScope($RemoteAddress) {
    $addrs = @()
    foreach ($item in @($RemoteAddress)) {
        foreach ($part in ([string]$item -split ',')) {
            $text = Normalize-AddressToken $part
            if (-not [string]::IsNullOrWhiteSpace($text)) { $addrs += $text }
        }
    }
    if ($addrs.Count -eq 0 -or ($addrs -contains 'Any')) { return 'Any' }
    $onlyTailscale = $true
    foreach ($a in $addrs) {
        if ($a -ne $TailnetRange) { $onlyTailscale = $false }
    }
    if ($onlyTailscale) { return $TailnetRange }
    return (($addrs | Select-Object -Unique) -join ', ')
}

function Test-RuleAppliesToSshd([string]$ApplicationName, [string]$ServiceName, [string]$PackageId, [string]$DisplayName, [string]$Grouping) {
    if (-not [string]::IsNullOrWhiteSpace($PackageId)) { return $false }
    if ($DisplayName -and $DisplayName.StartsWith('@{')) { return $false }
    if (-not [string]::IsNullOrWhiteSpace($ServiceName) -and $ServiceName -notmatch '(?i)sshd') { return $false }
    if (-not [string]::IsNullOrWhiteSpace($ApplicationName) -and $ApplicationName -ne '*') {
        if ($ApplicationName -notmatch '(?i)sshd\.exe' -and $ApplicationName -notmatch '(?i)OpenSSH') { return $false }
    }
    # UWP / Store rules often have an empty program but a product grouping.
    if (-not [string]::IsNullOrWhiteSpace($Grouping) -and $Grouping -notmatch '(?i)sshd|OpenSSH') { return $false }
    return $true
}

function Get-TailnetAddress {
    try {
        $found = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop | Where-Object {
            $octets = $_.IPAddress -split '\.'
            $octets[0] -eq '100' -and [int]$octets[1] -ge 64 -and [int]$octets[1] -le 127
        }
        return @($found | ForEach-Object { $_.IPAddress })
    } catch {
        return @()
    }
}

function Resolve-Target {
    if ($TargetUser) { $name = $TargetUser } else { $name = [Security.Principal.WindowsIdentity]::GetCurrent().Name }
    $account = New-Object Security.Principal.NTAccount($name)
    $sid = $account.Translate([Security.Principal.SecurityIdentifier])
    return [pscustomobject]@{ Name = $name; Sid = $sid }
}

function Test-TargetIsAdmin($Sid) {
    # Ask the local Administrators group directly: this also works from a non-elevated
    # (filtered) token, so -DryRun reports the same answer as the real run.
    try {
        $members = Get-LocalGroupMember -SID $AdminsSid -ErrorAction Stop
        if ($members | Where-Object { $_.SID -and $_.SID.Value -eq $Sid.Value }) { return $true }
        return $false
    } catch {
        $current = [Security.Principal.WindowsIdentity]::GetCurrent()
        if ($Sid.Value -eq $current.User.Value) {
            return [bool]($current.Groups | Where-Object { $_.Value -eq $AdminsSid })
        }
        return $false
    }
}

function Get-ProfilePath($Sid) {
    $key = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$($Sid.Value)"
    $path = (Get-ItemProperty -Path $key -ErrorAction Stop).ProfileImagePath
    return [Environment]::ExpandEnvironmentVariables($path)
}

function Set-KeyFileAcl([string]$Path, [string[]]$GrantSids) {
    $icaclsArgs = @($Path, '/inheritance:r')
    foreach ($sid in $GrantSids) { $icaclsArgs += '/grant'; $icaclsArgs += "*${sid}:F" }
    & icacls.exe @icaclsArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls failed on $Path (exit code $LASTEXITCODE)" }
}

function Get-FileNewline([string]$Text) {
    if ($Text -match "`r`n") { return "`r`n" }
    if ($Text -match "`n") { return "`n" }
    return "`r`n"
}

function Add-KeyToFile([string]$Path, [string]$Line, [string[]]$GrantSids) {
    $parts = $Line.Trim() -split '\s+', 3
    $identity = "$($parts[0]) $($parts[1])"
    $fpText = Format-FingerprintSuffix $Line
    $existing = ''
    if (Test-Path -LiteralPath $Path) {
        try {
            $existing = [IO.File]::ReadAllText($Path)
        } catch {
            if ($DryRun) {
                Write-Host "[dry-run] would: back up $Path if needed, append the key if it is not already there, and restrict permissions"
                Add-Summary "Key: would be added to $Path$fpText unless it is already present (the existing file could not be read without administrator rights)"
                return
            }
            throw "Could not read ${Path}: $($_.Exception.Message)"
        }
    }
    $present = $false
    foreach ($row in ($existing -split "`r?`n")) {
        $p = $row.Trim() -split '\s+', 3
        if ($p.Count -ge 2 -and "$($p[0]) $($p[1])" -eq $identity) { $present = $true; break }
    }
    if ($present) {
        Add-Summary "Key: already in $Path (not added twice)$fpText"
    } else {
        if ($existing.Length -gt 0) {
            $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
            $backup = "$Path.bak-$stamp"
            Invoke-Change "back up $Path to $backup" {
                Copy-Item -LiteralPath $Path -Destination $backup -Force
            }
            Add-Summary ("Key: " + (Get-Phrase 'backed up' 'would back up') + " the existing file to $backup")
        }
        $newline = Get-FileNewline $existing
        Invoke-Change "append the key to $Path" {
            $dir = Split-Path -Parent $Path
            if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
            $prefix = ''
            if ($existing.Length -gt 0 -and -not $existing.EndsWith("`n")) { $prefix = $newline }
            $encoding = New-Object System.Text.UTF8Encoding($false)
            [IO.File]::AppendAllText($Path, $prefix + $Line.Trim() + $newline, $encoding)
        }
        Add-Summary ("Key: " + (Get-Phrase 'added to' 'would be added to') + " $Path$fpText")
    }
    Invoke-Change "restrict the permissions of $Path" { Set-KeyFileAcl $Path $GrantSids }
}

function Test-SshdInstalled {
    if (Test-Path -LiteralPath $SshdPath) { return $true }
    return [bool](Get-Service -Name sshd -ErrorAction SilentlyContinue)
}

function Install-OpenSshServer {
    Write-Host 'Checking Windows optional features for OpenSSH Server (this can take a moment)...'
    $capability = $null
    try {
        $capability = Get-WindowsCapability -Online -Name 'OpenSSH.Server*' -ErrorAction Stop | Select-Object -First 1
    } catch {
        throw (Get-OpenSshInstallHelp "Could not query optional features: $($_.Exception.Message)")
    }
    if ($capability -and [string]$capability.State -eq 'Installed') {
        Add-Summary 'OpenSSH Server: Windows reports the capability is installed'
        return
    }
    $capabilityName = 'OpenSSH.Server~~~~0.0.1.0'
    if ($capability -and $capability.Name) { $capabilityName = $capability.Name }
    if ($DryRun) {
        Write-Host "[dry-run] would: install the OpenSSH.Server Windows capability '$capabilityName' (needs internet access)"
        Add-Summary 'OpenSSH Server: would be installed'
        return
    }
    Write-Host "Installing $capabilityName from Windows Features on Demand. This may take a few minutes and needs internet access..."
    try {
        Add-WindowsCapability -Online -Name $capabilityName -ErrorAction Stop | Out-Null
    } catch {
        throw (Get-OpenSshInstallHelp "Windows Update / Features on Demand could not install OpenSSH Server: $($_.Exception.Message)")
    }
    if (-not (Test-SshdInstalled)) {
        throw (Get-OpenSshInstallHelp 'The OpenSSH Server capability was installed, but sshd.exe and the sshd service were still not found.')
    }
    Add-Summary 'OpenSSH Server: installed'
}

function Get-FirewallRuleByDisplayName([string]$Name) {
    return Get-NetFirewallRule -DisplayName $Name -ErrorAction SilentlyContinue | Select-Object -First 1
}

function Test-DeskBridgeFirewallRule($Rule) {
    if (-not $Rule) { return $false }
    if ($Rule.Enabled -ne 'True' -or $Rule.Direction -ne 'Inbound' -or $Rule.Action -ne 'Allow') { return $false }
    $port = $Rule | Get-NetFirewallPortFilter -ErrorAction SilentlyContinue
    if (-not $port -or $port.Protocol -ne 'TCP') { return $false }
    $ports = @($port.LocalPort | ForEach-Object { [string]$_ })
    if ($ports -notcontains '22') { return $false }
    $addr = @()
    $filter = $Rule | Get-NetFirewallAddressFilter -ErrorAction SilentlyContinue
    if ($filter -and $null -ne $filter.RemoteAddress) {
        $addr = @($filter.RemoteAddress | ForEach-Object { Normalize-AddressToken ([string]$_) })
    }
    return ($addr.Count -eq 1 -and $addr[0] -eq $TailnetRange)
}

function Set-DeskBridgeFirewallRule {
    $existing = Get-FirewallRuleByDisplayName $RuleName
    if (Test-DeskBridgeFirewallRule $existing) {
        Add-Summary "Firewall: rule '$RuleName' already in place (TCP 22 from $TailnetRange only)"
        return $true
    }
    if ($DryRun) {
        if ($existing) {
            Write-Host "[dry-run] would: update the firewall rule '$RuleName' in place (TCP 22 inbound, only from $TailnetRange)"
            Add-Summary "Firewall: rule '$RuleName' would be updated in place (TCP 22 from $TailnetRange only)"
        } else {
            Write-Host "[dry-run] would: create the firewall rule '$RuleName' (TCP 22 inbound, only from $TailnetRange)"
            Add-Summary "Firewall: rule '$RuleName' would be created (TCP 22 from $TailnetRange only)"
        }
        return $false
    }
    try {
        if ($existing) {
            Write-Step "Update the firewall rule '$RuleName' in place (TCP 22 inbound, only from $TailnetRange)"
            Set-NetFirewallRule -InputObject $existing -Enabled True -Direction Inbound -Action Allow -Profile Any
            $existing | Set-NetFirewallPortFilter -Protocol TCP -LocalPort 22
            $existing | Set-NetFirewallAddressFilter -RemoteAddress $TailnetRange
        } else {
            Write-Step "Create the firewall rule '$RuleName' (TCP 22 inbound, only from $TailnetRange)"
            New-NetFirewallRule -DisplayName $RuleName -Direction Inbound -Action Allow -Protocol TCP `
                -LocalPort 22 -RemoteAddress $TailnetRange -Profile Any -Enabled True `
                -Description 'Created by DeskBridge setup-ssh.ps1' | Out-Null
        }
    } catch {
        throw "Could not create or update the firewall rule '${RuleName}': $($_.Exception.Message). The default OpenSSH rule was left unchanged."
    }
    $verified = Test-DeskBridgeFirewallRule (Get-FirewallRuleByDisplayName $RuleName)
    if (-not $verified) {
        throw "The firewall rule '$RuleName' was not verified as TCP 22 inbound from $TailnetRange only. The default OpenSSH rule was left unchanged."
    }
    Add-Summary "Firewall: rule '$RuleName' in place (TCP 22 from $TailnetRange only)"
    return $true
}

function Get-OtherTcp22RulesFromCom {
    $NET_FW_IP_PROTOCOL_TCP = 6
    $NET_FW_IP_PROTOCOL_ANY = 256
    $NET_FW_RULE_DIR_IN = 1
    $NET_FW_ACTION_ALLOW = 1
    $fw = New-Object -ComObject HNetCfg.FwPolicy2
    $rows = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($rule in @($fw.Rules)) {
        if (-not $rule.Enabled) { continue }
        if ($rule.Direction -ne $NET_FW_RULE_DIR_IN) { continue }
        if ($rule.Action -ne $NET_FW_ACTION_ALLOW) { continue }
        $proto = $rule.Protocol
        if ($proto -ne $NET_FW_IP_PROTOCOL_TCP -and $proto -ne $NET_FW_IP_PROTOCOL_ANY) { continue }
        $emptyMeansAny = $true
        if (-not (Test-LocalPortCoversSsh $rule.LocalPorts -EmptyMeansAny:$emptyMeansAny)) { continue }
        $display = [string]$rule.Name
        if ($display -eq $RuleName) { continue }
        if ($display -eq $DefaultRuleName -or [string]$rule.Grouping -eq $DefaultRuleName) { continue }
        $app = [string]$rule.ApplicationName
        $svc = [string]$rule.serviceName
        $pkg = [string]$rule.LocalAppPackageId
        $group = [string]$rule.Grouping
        if (-not (Test-RuleAppliesToSshd $app $svc $pkg $display $group)) { continue }
        $remote = Get-RemoteScope ([string]$rule.RemoteAddresses)
        $ports = [string]$rule.LocalPorts
        if ([string]::IsNullOrWhiteSpace($ports) -or $ports -eq '*') { $ports = 'Any' }
        $key = "$display|$ports|$remote"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $rows.Add([pscustomobject]@{
            Name            = $display
            Ports           = $ports
            RemoteAddresses = $remote
            Scope           = $remote
        })
    }
    if ($rows.Count -eq 0) { return @() }
    return @($rows.ToArray())
}

function Get-OtherTcp22RulesFromNetFirewallBulk {
    $portFilters = @()
    $addrFilters = @()
    $appFilters = @()
    try {
        $portFilters = @(Get-NetFirewallPortFilter -PolicyStore ActiveStore -ErrorAction Stop)
    } catch {
        $portFilters = @(Get-NetFirewallPortFilter -All -ErrorAction Stop)
    }
    try {
        $addrFilters = @(Get-NetFirewallAddressFilter -PolicyStore ActiveStore -ErrorAction Stop)
    } catch {
        $addrFilters = @(Get-NetFirewallAddressFilter -All -ErrorAction Stop)
    }
    try {
        $appFilters = @(Get-NetFirewallApplicationFilter -PolicyStore ActiveStore -ErrorAction SilentlyContinue)
    } catch { }
    if ($appFilters.Count -eq 0) {
        try { $appFilters = @(Get-NetFirewallApplicationFilter -All -ErrorAction SilentlyContinue) } catch { }
    }
    $addrById = @{}
    foreach ($addr in $addrFilters) {
        if ($addr.InstanceID) { $addrById[[string]$addr.InstanceID] = $addr }
    }
    $appById = @{}
    foreach ($app in $appFilters) {
        if ($app.InstanceID) { $appById[[string]$app.InstanceID] = $app }
    }
    $rows = New-Object System.Collections.Generic.List[object]
    $tcp22 = @($portFilters | Where-Object {
        ($_.Protocol -eq 'TCP' -or $_.Protocol -eq 'Any') -and (Test-LocalPortCoversSsh $_.LocalPort -EmptyMeansAny:$true)
    })
    foreach ($filter in $tcp22) {
        $rule = $null
        try { $rule = Get-NetFirewallRule -AssociatedNetFirewallPortFilter $filter -ErrorAction SilentlyContinue | Select-Object -First 1 } catch { }
        if (-not $rule) { continue }
        if ($rule.Enabled -ne 'True') { continue }
        if ($rule.Direction -ne 'Inbound') { continue }
        if ($rule.Action -ne 'Allow') { continue }
        if ($rule.DisplayName -eq $RuleName) { continue }
        if ($rule.Name -eq $DefaultRuleName) { continue }
        $appName = ''
        $pkg = ''
        if ($filter.InstanceID -and $appById.ContainsKey([string]$filter.InstanceID)) {
            $appFilter = $appById[[string]$filter.InstanceID]
            if ($appFilter.Program) { $appName = [string]$appFilter.Program }
            if ($appFilter.PackageFamilyName) { $pkg = [string]$appFilter.PackageFamilyName }
        }
        if (-not (Test-RuleAppliesToSshd $appName '' $pkg $rule.DisplayName ([string]$rule.Group))) { continue }
        $remote = @()
        $addr = $null
        if ($filter.InstanceID -and $addrById.ContainsKey([string]$filter.InstanceID)) {
            $addr = $addrById[[string]$filter.InstanceID]
        }
        if (-not $addr) {
            try { $addr = ($rule | Get-NetFirewallAddressFilter -ErrorAction SilentlyContinue) } catch { }
        }
        if ($addr -and $null -ne $addr.RemoteAddress) { $remote = @($addr.RemoteAddress | ForEach-Object { [string]$_ }) }
        if ($remote.Count -eq 0) { $remote = @('Any') }
        $scope = Get-RemoteScope $remote
        $ports = @($filter.LocalPort | ForEach-Object { [string]$_ }) -join ', '
        if ([string]::IsNullOrWhiteSpace($ports)) { $ports = 'Any' }
        $rows.Add([pscustomobject]@{
            Name            = $rule.DisplayName
            Ports           = $ports
            RemoteAddresses = ($remote -join ', ')
            Scope           = $scope
        })
    }
    if ($rows.Count -eq 0) { return @() }
    return @($rows.ToArray())
}

function Get-OtherTcp22Rules {
    $errors = New-Object System.Collections.Generic.List[string]
    try {
        return @(Get-OtherTcp22RulesFromCom)
    } catch {
        $errors.Add("COM: $($_.Exception.Message)")
    }
    try {
        return @(Get-OtherTcp22RulesFromNetFirewallBulk)
    } catch {
        $errors.Add("NetFirewall bulk: $($_.Exception.Message)")
    }
    throw ("Could not list firewall rules (" + ($errors -join '; ') + ")")
}

function Write-OtherTcp22Report {
    Write-Step 'Checking for other rules that open TCP 22'
    try {
        $rows = @(Get-OtherTcp22Rules)
        if ($rows.Count -eq 0) {
            Add-Summary 'Firewall: no other enabled inbound Allow rules open TCP 22 for sshd or all programs'
            return
        }
        Write-Host ''
        Write-Host 'Other enabled inbound Allow rules that open TCP 22 (for sshd or all programs):'
        $table = $rows | Format-Table -AutoSize Name, Ports, RemoteAddresses, Scope | Out-String
        Write-Host $table.TrimEnd()
        Write-Host ''
        foreach ($row in $rows) {
            if ($row.Scope -eq 'Any') {
                Add-Summary "WARNING: firewall rule '$($row.Name)' allows TCP 22 from any address; disable it if you do not need it"
            } elseif ($row.Scope -ne $TailnetRange) {
                Add-Summary "WARNING: firewall rule '$($row.Name)' allows TCP 22 from $($row.RemoteAddresses) (not only $TailnetRange); disable it if you do not need it"
            } else {
                Add-Summary "Firewall: rule '$($row.Name)' also opens TCP 22 from $TailnetRange only"
            }
        }
    } catch {
        Write-Host "Could not check other firewall rules for TCP 22: $($_.Exception.Message)"
        Add-Summary "Could not check other firewall rules for TCP 22: $($_.Exception.Message)"
    }
}

function Invoke-SshdConfigTest {
    if (-not (Test-Path -LiteralPath $SshdPath)) {
        Add-Summary 'sshd config: not checked (sshd.exe was not found)'
        return
    }
    Write-Step 'Checking sshd configuration (sshd -t)'
    $output = ''
    $code = 1
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $SshdPath -t 2>&1 | Out-String
        if (Test-Path variable:LASTEXITCODE) { $code = $LASTEXITCODE } else { $code = 1 }
    } catch {
        $output = $_.Exception.Message
        $code = 1
    } finally {
        $ErrorActionPreference = $prev
    }
    if ($code -eq 0) {
        Add-Summary 'sshd config: sshd -t passed'
        return
    }
    $lines = @($output -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $sshdLines = @($lines | Where-Object {
        $_ -notmatch '\.ps1' -and $_ -notmatch '^At ' -and $_ -notmatch '^\+' -and $_ -notmatch 'ErrorActionPreference'
    })
    $detail = ($sshdLines | Select-Object -First 2) -join '; '
    $detail = $detail -replace '^[A-Za-z0-9._\\: ]+sshd\.exe\s*:\s*', ''
    $detail = $detail -replace '^sshd\.exe\s*:\s*', ''
    if (-not $detail) { $detail = "exit code $code" }
    if ($DryRun -and -not (Test-Elevated)) {
        Add-Summary "sshd config: sshd -t could not be fully checked without administrator rights ($detail)"
    } else {
        Add-Summary "WARNING: sshd -t reported a problem: $detail"
    }
}

function Resolve-PublicKeyInput {
    $sources = @()
    if (-not [string]::IsNullOrWhiteSpace($PublicKey)) { $sources += 'PublicKey' }
    if (-not [string]::IsNullOrWhiteSpace($PublicKeyFile)) { $sources += 'PublicKeyFile' }
    if ($Clipboard) { $sources += 'Clipboard' }
    if ($sources.Count -gt 1) {
        throw "Pass only one key source (you passed $($sources -join ' and '))."
    }

    if (-not [string]::IsNullOrWhiteSpace($PublicKey)) {
        $problem = Test-PublicKeyLine $PublicKey
        if ($problem) { throw "That does not look like an SSH public key: $problem." }
        return $PublicKey.Trim()
    }
    if (-not [string]::IsNullOrWhiteSpace($PublicKeyFile)) {
        if (-not (Test-Path -LiteralPath $PublicKeyFile)) { throw "Public key file not found: $PublicKeyFile" }
        $text = [IO.File]::ReadAllText($PublicKeyFile)
        $fromFile = Get-PublicKeyFromText $text 'the file'
        if (-not $fromFile) { throw "That does not look like an SSH public key: the file is empty or has no key line." }
        return $fromFile
    }
    if ($Clipboard) {
        $fromClip = Get-PublicKeyFromText (Get-ClipboardText) 'the clipboard'
        if (-not $fromClip) { throw "That does not look like an SSH public key: the clipboard is empty or has no public key." }
        return $fromClip
    }
    if (-not $NoPrompt) {
        $clipText = Get-ClipboardText
        if ($clipText -and $clipText -notmatch 'PRIVATE KEY' -and $clipText -notmatch '-----BEGIN') {
            try {
                $fromClip = Get-PublicKeyFromText $clipText 'the clipboard'
                if ($fromClip) {
                    $fpText = Format-FingerprintSuffix $fromClip
                    Write-Host "Using the public key from the clipboard$fpText"
                    return $fromClip
                }
            } catch {
                # Not a usable public key on the clipboard; fall through to the prompt.
            }
        } elseif ($clipText -match 'PRIVATE KEY') {
            Write-Host 'The clipboard looks like a private key; it will not be used. Paste the public key instead.'
        }
        Write-Host ''
        Write-Host 'Paste the public SSH key your Muse gave you (one line: ssh-ed25519 AAAA... or ssh-rsa AAAA...).'
        Write-Host 'Press Enter on an empty line to skip adding a key.'
        $entered = Read-Host 'Public key'
        if ([string]::IsNullOrWhiteSpace($entered)) { return $null }
        $problem = Test-PublicKeyLine $entered
        if ($problem) { throw "That does not look like an SSH public key: $problem." }
        return $entered.Trim()
    }
    return $null
}

function Invoke-Setup {
    if ($DryRun) { Write-Host 'DRY RUN: nothing will be changed.' }
    $needsAdmin = -not $DryRun -and -not ($KeysOnly -and $AuthorizedKeysPath)
    if ($needsAdmin -and -not (Test-Elevated)) {
        throw 'This needs an elevated PowerShell (Run as administrator). DeskBridge''s Setup window starts it that way for you.'
    }

    $target = Resolve-Target
    $targetIsAdmin = Test-TargetIsAdmin $target.Sid
    Write-Host "Target user: $($target.Name) ($(if ($targetIsAdmin) { 'administrator' } else { 'standard user' }))"

    # Resolve and validate the key first, so a typo is caught before anything is changed.
    $script:PublicKey = Resolve-PublicKeyInput
    $haveKey = -not [string]::IsNullOrWhiteSpace($PublicKey)
    if ($haveKey) {
        $fp = Get-KeyFingerprint $PublicKey
        if ($fp) { Write-Host "Public key fingerprint: $fp" }
    }

    if (-not $KeysOnly) {
        Write-Step 'OpenSSH Server'
        if (Test-SshdInstalled) {
            Add-Summary 'OpenSSH Server: already installed'
        } else {
            Install-OpenSshServer
        }
        if (-not (Test-SshdInstalled)) {
            if ($DryRun) {
                Add-Summary 'OpenSSH Server: not installed yet (service and firewall steps would run after install)'
            } else {
                throw (Get-OpenSshInstallHelp 'OpenSSH Server is not installed (sshd.exe and the sshd service were not found).')
            }
        }

        Write-Step 'sshd service'
        $startMode = $null
        $state = $null
        $service = Get-CimInstance Win32_Service -Filter "Name='sshd'" -ErrorAction SilentlyContinue
        if ($service) { $startMode = $service.StartMode; $state = $service.State }
        if ($startMode -eq 'Auto') {
            Add-Summary 'sshd startup type: already Automatic'
        } elseif ($service -or (Test-SshdInstalled) -or $DryRun) {
            Invoke-Change 'set the sshd service to Automatic' { Set-Service -Name sshd -StartupType Automatic }
            Add-Summary ('sshd startup type: ' + (Get-Phrase 'set to Automatic' 'would be set to Automatic'))
        }
        if ($state -eq 'Running') {
            Add-Summary 'sshd service: already running (not restarted)'
        } elseif ($service -or (Test-SshdInstalled) -or $DryRun) {
            Invoke-Change 'start the sshd service' { Start-Service -Name sshd }
            Add-Summary ('sshd service: ' + (Get-Phrase 'started' 'would be started'))
        }

        Write-Step "Firewall rule '$RuleName'"
        $oursOk = $false
        try {
            $oursOk = Set-DeskBridgeFirewallRule
        } catch {
            Add-Summary "Firewall: $($_.Exception.Message)"
            throw
        }

        $defaultRule = Get-NetFirewallRule -Name $DefaultRuleName -ErrorAction SilentlyContinue
        if ($defaultRule) {
            $remote = @(($defaultRule | Get-NetFirewallAddressFilter).RemoteAddress)
            $defaultOpen = ($defaultRule.Enabled -eq 'True' -and ($remote -contains 'Any'))
            if ($defaultOpen) {
                if ($oursOk) {
                    Invoke-Change "disable the default rule '$DefaultRuleName' because it allows TCP 22 from Any address" {
                        $defaultRule | Disable-NetFirewallRule
                    }
                    Add-Summary ("Firewall: " + (Get-Phrase 'disabled' 'would disable') + " the default rule '$DefaultRuleName' because it allowed connections from Any address")
                } elseif ($DryRun) {
                    Write-Host "[dry-run] would: disable the default rule '$DefaultRuleName' because it allows TCP 22 from Any address, after the Tailscale-only rule is in place and verified"
                    Add-Summary "Firewall: would disable the default rule '$DefaultRuleName' after the Tailscale-only rule is in place, because it allowed connections from Any address"
                } else {
                    Add-Summary "Firewall: left the default rule '$DefaultRuleName' enabled because the Tailscale-only rule was not verified"
                }
            } elseif ($defaultRule.Enabled -eq 'True') {
                Add-Summary "Firewall: default rule '$DefaultRuleName' is on but limited to $($remote -join ', ') (left as is)"
            } else {
                Add-Summary "Firewall: default rule '$DefaultRuleName' is already disabled"
            }
        }

        Write-OtherTcp22Report
    }

    Write-Step 'Authorized key'
    if (-not $haveKey) {
        Add-Summary 'Key: none added (run this again with the key when you have it)'
    } else {
        if ($AuthorizedKeysPath) {
            $keyPath = $AuthorizedKeysPath
        } elseif ($targetIsAdmin) {
            $keyPath = Join-Path $env:ProgramData 'ssh\administrators_authorized_keys'
        } else {
            $keyPath = Join-Path (Join-Path (Get-ProfilePath $target.Sid) '.ssh') 'authorized_keys'
        }
        if ($targetIsAdmin) {
            $grant = @($AdminsSid, $SystemSid)
        } else {
            $grant = @($target.Sid.Value, $SystemSid, $AdminsSid)
        }
        Add-KeyToFile $keyPath $PublicKey $grant
    }

    if (-not $KeysOnly) { Invoke-SshdConfigTest }

    $addresses = @(Get-TailnetAddress)
    Write-Host ''
    Write-Host '=== DeskBridge SSH setup summary ==='
    if ($DryRun) { Write-Host '(dry run: nothing was changed)' }
    foreach ($line in $Summary) { Write-Host " - $line" }
    $userName = ($target.Name -split '\\')[-1]
    if ($addresses.Count -gt 0) {
        Write-Host ''
        Write-Host "Your Muse connects with:  ssh $userName@$($addresses[0])"
    } else {
        Write-Host ''
        Write-Host 'No Tailscale address found yet: connect Tailscale first, then your Muse can reach this PC.'
    }
}

$exitCode = 0
$oldProgress = $ProgressPreference
$ProgressPreference = 'SilentlyContinue'
try {
    if ($MyInvocation.InvocationName -ne '.') {
        Invoke-Setup
    }
} catch {
    Write-Host ''
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
} finally {
    $ProgressPreference = $oldProgress
}
if ($MyInvocation.InvocationName -ne '.') {
    if (-not $NoPrompt) { Read-Host 'Press Enter to close' | Out-Null }
    exit $exitCode
}

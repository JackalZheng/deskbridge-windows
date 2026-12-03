<#
.SYNOPSIS
  One-time SSH setup for DeskBridge (run elevated; DeskBridge's Setup window does that for you).

.DESCRIPTION
  Idempotent. Safe to run again.
    1. Installs the OpenSSH Server Windows capability if it is missing.
    2. Sets the sshd service to Automatic and starts it.
    3. Creates or replaces the firewall rule 'DeskBridge sshd (Tailscale only)':
       TCP 22 inbound from 100.64.0.0/10 only. The default OpenSSH-Server-In-TCP
       rule is disabled only if it allows connections from Any address.
    4. Adds ONE public key (asked for, or passed with -PublicKey) to
       administrators_authorized_keys (target user is an administrator; the file
       is restricted to Administrators and SYSTEM) or to ~\.ssh\authorized_keys.
       A key that is already there is not added twice.
  It prints a summary at the end.

.PARAMETER PublicKey
  One public key line: ssh-ed25519 / ssh-rsa / ecdsa-sha2-* followed by the key data.
  If omitted you are asked for it (press Enter to skip adding a key).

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
  Never ask anything and do not wait for Enter at the end.
#>
[CmdletBinding()]
param(
    [string]$PublicKey,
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

# Returns $null when the line is a plausible public key, otherwise the reason it is not.
function Test-PublicKeyLine([string]$Line) {
    if ([string]::IsNullOrWhiteSpace($Line)) { return 'it is empty' }
    $text = $Line.Trim()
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

function Add-KeyToFile([string]$Path, [string]$Line, [string[]]$GrantSids) {
    $parts = $Line.Trim() -split '\s+', 3
    $identity = "$($parts[0]) $($parts[1])"
    $existing = ''
    if (Test-Path -LiteralPath $Path) { $existing = [IO.File]::ReadAllText($Path) }
    $present = $false
    foreach ($row in ($existing -split "`r?`n")) {
        $p = $row.Trim() -split '\s+', 3
        if ($p.Count -ge 2 -and "$($p[0]) $($p[1])" -eq $identity) { $present = $true; break }
    }
    if ($present) {
        Add-Summary "Key: already in $Path (not added twice)"
    } else {
        Invoke-Change "append the key to $Path" {
            $dir = Split-Path -Parent $Path
            if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
            $prefix = ''
            if ($existing.Length -gt 0 -and -not $existing.EndsWith("`n")) { $prefix = "`r`n" }
            $encoding = New-Object System.Text.UTF8Encoding($false)
            [IO.File]::AppendAllText($Path, $prefix + $Line.Trim() + "`r`n", $encoding)
        }
        Add-Summary ("Key: " + (Get-Phrase 'added to' 'would be added to') + " $Path")
    }
    Invoke-Change "restrict the permissions of $Path" { Set-KeyFileAcl $Path $GrantSids }
}

function Test-SshdInstalled {
    if (Test-Path "$env:WINDIR\System32\OpenSSH\sshd.exe") { return $true }
    return [bool](Get-Service -Name sshd -ErrorAction SilentlyContinue)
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

    # Ask for the key first, so a typo is caught before anything is changed.
    if (-not $PublicKey -and -not $NoPrompt) {
        Write-Host ''
        Write-Host 'Paste the public SSH key your Muse gave you (one line: ssh-ed25519 AAAA... or ssh-rsa AAAA...).'
        Write-Host 'Press Enter on an empty line to skip adding a key.'
        $PublicKey = Read-Host 'Public key'
    }
    $haveKey = -not [string]::IsNullOrWhiteSpace($PublicKey)
    if ($haveKey) {
        $problem = Test-PublicKeyLine $PublicKey
        if ($problem) { throw "That does not look like an SSH public key: $problem." }
    }

    if (-not $KeysOnly) {
        Write-Step 'OpenSSH Server'
        if (Test-SshdInstalled) {
            Add-Summary 'OpenSSH Server: already installed'
        } else {
            Invoke-Change 'install the OpenSSH.Server Windows capability (needs internet access)' {
                $capability = Get-WindowsCapability -Online -Name 'OpenSSH.Server*' | Select-Object -First 1
                if ($capability) { $capabilityName = $capability.Name } else { $capabilityName = 'OpenSSH.Server~~~~0.0.1.0' }
                Add-WindowsCapability -Online -Name $capabilityName | Out-Null
            }
            Add-Summary ('OpenSSH Server: ' + (Get-Phrase 'installed' 'would be installed'))
        }

        Write-Step 'sshd service'
        $startMode = $null
        $state = $null
        $service = Get-CimInstance Win32_Service -Filter "Name='sshd'" -ErrorAction SilentlyContinue
        if ($service) { $startMode = $service.StartMode; $state = $service.State }
        if ($startMode -eq 'Auto') {
            Add-Summary 'sshd startup type: already Automatic'
        } else {
            Invoke-Change 'set the sshd service to Automatic' { Set-Service -Name sshd -StartupType Automatic }
            Add-Summary ('sshd startup type: ' + (Get-Phrase 'set to Automatic' 'would be set to Automatic'))
        }
        if ($state -eq 'Running') {
            Add-Summary 'sshd service: already running'
        } else {
            Invoke-Change 'start the sshd service' { Start-Service -Name sshd }
            Add-Summary ('sshd service: ' + (Get-Phrase 'started' 'would be started'))
        }

        Write-Step "Firewall rule '$RuleName'"
        $ourRule = Get-NetFirewallRule -DisplayName $RuleName -ErrorAction SilentlyContinue
        Invoke-Change "create or replace the firewall rule '$RuleName' (TCP 22 inbound, only from $TailnetRange)" {
            if ($ourRule) { $ourRule | Remove-NetFirewallRule }
            New-NetFirewallRule -DisplayName $RuleName -Direction Inbound -Action Allow -Protocol TCP `
                -LocalPort 22 -RemoteAddress $TailnetRange -Profile Any `
                -Description 'Created by DeskBridge setup-ssh.ps1' | Out-Null
        }
        Add-Summary ("Firewall: rule '$RuleName' " + (Get-Phrase 'in place' 'would be created or replaced') + " (TCP 22 from $TailnetRange only)")

        $defaultRule = Get-NetFirewallRule -Name $DefaultRuleName -ErrorAction SilentlyContinue
        if ($defaultRule) {
            $remote = @(($defaultRule | Get-NetFirewallAddressFilter).RemoteAddress)
            if ($defaultRule.Enabled -eq 'True' -and ($remote -contains 'Any')) {
                Invoke-Change "disable the default rule '$DefaultRuleName' because it allows TCP 22 from Any address" {
                    $defaultRule | Disable-NetFirewallRule
                }
                Add-Summary ("Firewall: " + (Get-Phrase 'disabled' 'would disable') + " the default rule '$DefaultRuleName' because it allowed connections from Any address")
            } elseif ($defaultRule.Enabled -eq 'True') {
                Add-Summary "Firewall: default rule '$DefaultRuleName' is on but limited to $($remote -join ', ') (left as is)"
            } else {
                Add-Summary "Firewall: default rule '$DefaultRuleName' is already disabled"
            }
        }

        # Any other enabled rule that opens TCP 22 to everyone defeats the Tailscale-only rule; say so.
        Write-Step 'Checking for other rules that open TCP 22'
        try {
            $open = @()
            $rules = Get-NetFirewallRule -Direction Inbound -Enabled True -Action Allow -ErrorAction Stop
            foreach ($filter in ($rules | Get-NetFirewallPortFilter)) {
                if ($filter.Protocol -ne 'TCP' -or @($filter.LocalPort) -notcontains '22') { continue }
                $rule = $filter | Get-NetFirewallRule
                if ($rule.DisplayName -eq $RuleName -or $rule.Name -eq $DefaultRuleName) { continue }
                $address = @(($rule | Get-NetFirewallAddressFilter).RemoteAddress)
                if ($address -contains 'Any') { $open += $rule.DisplayName }
            }
            foreach ($name in $open) {
                Add-Summary "WARNING: firewall rule '$name' allows TCP 22 from any address; disable it if you do not need it"
            }
        } catch {
            Add-Summary "Could not check other firewall rules for TCP 22: $($_.Exception.Message)"
        }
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
try {
    Invoke-Setup
} catch {
    Write-Host ''
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}
if (-not $NoPrompt) { Read-Host 'Press Enter to close' | Out-Null }
exit $exitCode

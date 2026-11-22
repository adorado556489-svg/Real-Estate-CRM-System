<#
.SYNOPSIS
    Signs application-owned build outputs using a locally installed certificate from CurrentUser\My.
.DESCRIPTION
    Intended for MSBuild post-compile and post-build targets to satisfy Windows Smart App Control /
    Application Control without storing PFX files, PFX passwords, or private keys in the repository.
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $TargetDir,

    [Parameter(Mandatory = $true)]
    [string] $Files,

    [Parameter(Mandatory = $false)]
    [string] $Thumbprint = $env:REALESTATE_CODESIGN_THUMBPRINT
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$normalizedTargetDir = $TargetDir.Trim().TrimEnd('\', '/')
if ([string]::IsNullOrWhiteSpace($normalizedTargetDir) -or -not (Test-Path -LiteralPath $normalizedTargetDir -PathType Container)) {
    throw "Code signing failed: target directory '$TargetDir' does not exist."
}

if ([string]::IsNullOrWhiteSpace($Thumbprint)) {
    throw "Code signing failed: no certificate thumbprint was configured. Set CodeSigningCertificateThumbprint or REALESTATE_CODESIGN_THUMBPRINT."
}

$normalizedThumbprint = ($Thumbprint -replace '\s+', '').ToUpperInvariant()
if ($normalizedThumbprint -notmatch '^[0-9A-F]{40}$') {
    throw "Code signing failed: certificate thumbprint format is invalid."
}

$certPath = "Cert:\CurrentUser\My\$normalizedThumbprint"
if (-not (Test-Path -LiteralPath $certPath)) {
    throw "Code signing failed: certificate '$normalizedThumbprint' was not found in 'Cert:\CurrentUser\My'."
}

$certificate = Get-Item -LiteralPath $certPath -ErrorAction Stop
if (-not $certificate.HasPrivateKey) {
    throw "Code signing failed: certificate '$normalizedThumbprint' ($($certificate.Subject)) does not have an accessible private key."
}

$now = Get-Date
if ($now -lt $certificate.NotBefore -or $now -gt $certificate.NotAfter) {
    throw "Code signing failed: certificate '$normalizedThumbprint' ($($certificate.Subject)) is outside its validity window ($($certificate.NotBefore) to $($certificate.NotAfter))."
}

$requestedFiles = New-Object System.Collections.Generic.List[string]
$seen = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)

foreach ($entry in ($Files -split ';')) {
    $trimmed = $entry.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmed)) {
        continue
    }

    if ($seen.Add($trimmed)) {
        $requestedFiles.Add($trimmed)
    }
}

if ($requestedFiles.Count -eq 0) {
    throw "Code signing failed: no files were specified to sign."
}

$signedCount = 0
$skippedCount = 0

foreach ($fileName in $requestedFiles) {
    $filePath = Join-Path $normalizedTargetDir $fileName
    if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
        throw "Code signing failed: required output file '$filePath' was not found."
    }

    $existingSignature = Get-AuthenticodeSignature -LiteralPath $filePath
    if ($existingSignature.Status -eq [System.Management.Automation.SignatureStatus]::Valid -and
        $null -ne $existingSignature.SignerCertificate -and
        $existingSignature.SignerCertificate.Thumbprint -ieq $normalizedThumbprint) {
        $skippedCount++
        continue
    }

    $result = $null
    $maxAttempts = 3
    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        try {
            $result = Set-AuthenticodeSignature -LiteralPath $filePath -Certificate $certificate -HashAlgorithm SHA256 -ErrorAction Stop
            break
        }
        catch [System.IO.IOException], [System.UnauthorizedAccessException] {
            if ($attempt -eq $maxAttempts) {
                throw "Code signing failed while writing '$filePath': $($_.Exception.Message)"
            }

            Start-Sleep -Milliseconds (150 * $attempt)
        }
    }

    if ($null -eq $result -or
        $result.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or
        $null -eq $result.SignerCertificate -or
        $result.SignerCertificate.Thumbprint -ine $normalizedThumbprint) {
        $statusText = if ($null -eq $result) { "Unknown" } else { "$($result.Status): $($result.StatusMessage)" }
        throw "Code signing failed for '$filePath' ($statusText)."
    }

    $signedCount++
}

Write-Host "[LocalCodeSigning] ${normalizedTargetDir}: signed $signedCount file(s), verified $skippedCount already signed."

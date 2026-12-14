<#
.SYNOPSIS
  Creates throw-away test certificates in .\certs for the sample (nothing proprietary, nothing committed).
.DESCRIPTION
  installo-sample-ca.cer   public certificate only (the private key is discarded)
  installo-sample-user.pfx certificate with a private key, protected by -Password
  Both are self-signed, valid for 30 days, and meant only for a Windows Sandbox or a test VM.
  Works in Windows PowerShell 5.1 and PowerShell 7+.
#>
param(
    [string] $Password = 'InstalloSample1'
)

$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'certs'
New-Item -ItemType Directory -Force -Path $folder | Out-Null

function New-TestCertificate([string] $subject) {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
        $subject, $rsa, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    return $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(30))
}

$ca = New-TestCertificate 'CN=Installo Sample CA (test only)'
[System.IO.File]::WriteAllBytes((Join-Path $folder 'installo-sample-ca.cer'), $ca.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
Write-Host "installo-sample-ca.cer   thumbprint $($ca.Thumbprint)"

$user = New-TestCertificate 'CN=Installo Sample User (test only)'
[System.IO.File]::WriteAllBytes((Join-Path $folder 'installo-sample-user.pfx'), $user.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password))
Write-Host "installo-sample-user.pfx thumbprint $($user.Thumbprint), password: $Password"

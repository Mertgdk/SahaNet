<#
.SYNOPSIS
  SahaNet ajan hizmetini durdurur ve kaldırır. Yönetici olarak çalıştırın.
.PARAMETER RemoveData
  Verilirse C:\ProgramData\SahaNet (yapılandırma, sertifikalar, tampon) de silinir.
#>
param([switch]$RemoveData)

$ErrorActionPreference = 'Stop'
$serviceName = 'SahaNetAgent'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Bu betik yönetici olarak çalıştırılmalı.'
}

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
    Write-Host 'Hizmet kaldırıldı.'
} else {
    Write-Host 'Hizmet zaten kurulu değil.'
}

if ([System.Diagnostics.EventLog]::SourceExists($serviceName)) {
    Remove-EventLog -Source $serviceName
}

$installDir = Join-Path $env:ProgramFiles 'SahaNet\Agent'
if (Test-Path $installDir) { Remove-Item -Recurse -Force $installDir; Write-Host "Silindi: $installDir" }

if ($RemoveData) {
    $dataDir = Join-Path $env:ProgramData 'SahaNet'
    if (Test-Path $dataDir) { Remove-Item -Recurse -Force $dataDir; Write-Host "Silindi: $dataDir" }
} else {
    Write-Host 'Yapılandırma ve tampon C:\ProgramData\SahaNet altında bırakıldı (silmek için -RemoveData).'
}

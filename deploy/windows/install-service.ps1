<#
.SYNOPSIS
  SahaNet ajanını Windows hizmeti olarak kurar ve başlatır. Yönetici olarak çalıştırın.
.PARAMETER PublishDir
  `dotnet publish` çıktısının klasörü (SahaNet.Agent.exe burada olmalı).
.PARAMETER ConfigFile
  Ajan yapılandırması (JSON). C:\ProgramData\SahaNet\sahanet-agent.json yoksa buraya kopyalanır.
.PARAMETER CertDir
  Sertifika klasörü (pfx ve ca.crt). Dosyalar C:\ProgramData\SahaNet\certs altına kopyalanır.
#>
param(
    [Parameter(Mandatory = $true)][string]$PublishDir,
    [Parameter(Mandatory = $true)][string]$ConfigFile,
    [string]$CertDir
)

$ErrorActionPreference = 'Stop'
$serviceName = 'SahaNetAgent'
$installDir = Join-Path $env:ProgramFiles 'SahaNet\Agent'
$dataDir = Join-Path $env:ProgramData 'SahaNet'
$configTarget = Join-Path $dataDir 'sahanet-agent.json'
$certTarget = Join-Path $dataDir 'certs'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Bu betik yönetici olarak çalıştırılmalı (PowerShell''i "Yönetici olarak çalıştır" ile açın).'
}

$exeSource = Join-Path $PublishDir 'SahaNet.Agent.exe'
if (-not (Test-Path $exeSource)) { throw "SahaNet.Agent.exe bulunamadı: $PublishDir (önce dotnet publish çalıştırın)." }
if (-not (Test-Path $ConfigFile)) { throw "Yapılandırma dosyası bulunamadı: $ConfigFile" }

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Write-Host "Mevcut hizmet durduruluyor ve kaldırılıyor..."
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
    Start-Sleep -Seconds 2
}

Write-Host "Dosyalar kopyalanıyor: $installDir"
New-Item -ItemType Directory -Force -Path $installDir, $dataDir, $certTarget | Out-Null
Copy-Item -Path (Join-Path $PublishDir '*') -Destination $installDir -Recurse -Force

if (-not (Test-Path $configTarget)) {
    Copy-Item -Path $ConfigFile -Destination $configTarget
    Write-Host "Yapılandırma kopyalandı: $configTarget"
} else {
    Write-Host "Yapılandırma zaten var, dokunulmadı: $configTarget"
}
if ($CertDir) {
    Copy-Item -Path (Join-Path $CertDir '*') -Destination $certTarget -Recurse -Force
    Write-Host "Sertifikalar kopyalandı: $certTarget"
}

New-Service -Name $serviceName -BinaryPathName "`"$installDir\SahaNet.Agent.exe`"" `
    -DisplayName 'SahaNet Saha Ajanı' -Description 'Saha ağını ölçer ve ölçümleri SahaNet merkezine gönderir.' `
    -StartupType Automatic | Out-Null

# Hizmet işlemine ortam değişkeni: hizmetin kayıt defteri anahtarındaki Environment değeri
$envKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$serviceName"
New-ItemProperty -Path $envKey -Name 'Environment' -PropertyType MultiString -Force `
    -Value @("SAHANET_AGENT_CONFIG=$configTarget") | Out-Null

# Çökerse 5 sn, 10 sn, sonra her seferinde 30 sn sonra yeniden başlat; 1 gün sonra sayaç sıfırlanır
sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
sc.exe failureflag $serviceName 1 | Out-Null

# Olay Günlüğü kaynağı (Uygulama günlüğünde "SahaNetAgent" olarak görünür)
if (-not [System.Diagnostics.EventLog]::SourceExists($serviceName)) {
    New-EventLog -LogName Application -Source $serviceName
}

Start-Service -Name $serviceName
Start-Sleep -Seconds 2
Get-Service -Name $serviceName | Format-Table Name, Status, StartType -AutoSize
Write-Host "Günlükleri görmek için: Get-EventLog -LogName Application -Source $serviceName -Newest 20"

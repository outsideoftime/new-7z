param(
  [switch]$SkipNative,
  [switch]$RequireStoreIdentity,
  [switch]$Trim,
  [ValidateSet('x64','arm64')][string]$Architecture='x64'
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path $PSScriptRoot -Parent
$manifestPath=Join-Path $projectRoot 'src/New7z.App/Package.appxmanifest'
$env:MSBuildEnableWorkloadResolver='false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
Push-Location $projectRoot
$originalManifest=$null
$originalProcessorArchitecture=$env:PROCESSOR_ARCHITECTURE
try
{
  # MSIX resource indexing reads the build host architecture from this variable.
  if(!$env:PROCESSOR_ARCHITECTURE)
  {
    $env:PROCESSOR_ARCHITECTURE=switch([System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture)
    {
      'X64' {'AMD64'}
      'X86' {'x86'}
      'Arm64' {'ARM64'}
    }
  }
  if(!$SkipNative){& "$PSScriptRoot/build-native.ps1" -Architecture $Architecture}
  & "$PSScriptRoot/build-shell.ps1" -Architecture $Architecture
  & "$PSScriptRoot/make-store-assets.ps1"

  $version=(Select-Xml -Path 'Directory.Build.props' -XPath '/Project/PropertyGroup/Version').Node.InnerText.Trim()
  if(!$version){throw 'Version is missing from Directory.Build.props.'}
  $originalManifest=Get-Content -LiteralPath $manifestPath -Raw
  $stamped=[regex]::Replace($originalManifest,'(<Identity[^>]*?Version=")[0-9.]+(")','${1}'+$version+'.0${2}')
  $stamped=$stamped.Replace('ProcessorArchitecture="x64"',('ProcessorArchitecture="'+$Architecture+'"'))
  Set-Content -LiteralPath $manifestPath -Value $stamped -Encoding utf8NoBOM -NoNewline

  if($RequireStoreIdentity)
  {
    if($stamped -match 'Publisher="CN=0{8}-0{4}-0{4}-0{4}-0{12}"')
    {
      throw 'Package.appxmanifest still uses the placeholder Publisher. Copy Name, Publisher and PublisherDisplayName from Partner Center > Product identity before producing a Store upload.'
    }
  }

  $platform=if($Architecture -eq 'arm64'){'ARM64'}else{'x64'}
  $trimRelease=if($Trim.IsPresent){'true'}else{'false'}
  $packageDir=Join-Path (Join-Path $projectRoot 'artifacts/msix') $(if($Trim){"trim-$Architecture"}else{"store-$Architecture"})
  & dotnet publish 'src/New7z.App/New7z.App.csproj' -c Release "-p:Platform=$platform" "-p:New7zArchitecture=$Architecture" -p:StorePackage=true "-p:TrimRelease=$trimRelease" "-p:AppxPackageDir=$packageDir/" --self-contained true
  if($LASTEXITCODE){throw 'MSIX publish failed.'}

  $msix=Get-ChildItem -LiteralPath $packageDir -Filter '*.msix' -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  $upload=Get-ChildItem -LiteralPath $packageDir -Filter '*.msixupload' -Recurse -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  if(!$msix){throw 'No MSIX was produced.'}
  Write-Host "MSIX:   $($msix.FullName)"
  if($upload){Write-Host "Upload: $($upload.FullName)"}
  Write-Host "Version: $version"
}
finally
{
  if($originalManifest -ne $null){Set-Content -LiteralPath $manifestPath -Value $originalManifest -Encoding utf8NoBOM -NoNewline}
  $env:PROCESSOR_ARCHITECTURE=$originalProcessorArchitecture
  Pop-Location
}

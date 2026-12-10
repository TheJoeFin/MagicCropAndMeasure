<#
.SYNOPSIS
Builds MagickCrop's unpackaged downloads and a signed x64/ARM64 MSIX bundle, and uploads them to a draft GitHub release.
.DESCRIPTION
The release carries the four unpackaged downloads plus an MSIX bundle with an App Installer feed
(MagickCrop.appinstaller) and the framework packages the feed installs. Linking users to
https://github.com/<repo>/releases/latest/download/MagickCrop.appinstaller installs the right
architecture and keeps the app updated from the newest stable release.

The MSIX is built from MagickCrop-Package.wapproj with Visual Studio's MSBuild. The Store manifest
(Package.appxmanifest) is given the GitHub identity from the wapproj (GitHubIdentityName and
GitHubIdentityPublisher) for the build and restored afterwards, including when the build fails.
Signing uses the local sign-exe and sign-msix PowerShell profile functions.
.EXAMPLE
.\build.ps1
.EXAMPLE
.\build.ps1 -SkipRelease -SkipSigning
.EXAMPLE
.\build.ps1 -SkipRelease -SkipSigning -SkipUnpackaged
.EXAMPLE
.\build.ps1 -Prerelease -Notes 'Release notes'
.EXAMPLE
.\build.ps1 -VerifyPublished
#>
[CmdletBinding()]
param(
    [string]$Notes,
    [switch]$Prerelease,
    [Alias('Rebuild')]
    [switch]$SkipRelease,
    [switch]$SkipSigning,

    # Uncommitted changes will be built but will not be included in the tag.
    [switch]$AllowDirty,

    # Do not build the MSIX bundle; release only the unpackaged downloads.
    [switch]$SkipMsix,

    # Build only the MSIX bundle (requires -SkipRelease). Handy for checking the packaging.
    [switch]$SkipUnpackaged,

    # Build nothing: after the draft is published, check that the stable latest/download link
    # serves this version's feed and that every address in it downloads.
    [switch]$VerifyPublished
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$RepoRoot = $PSScriptRoot
$Project = 'MagickCrop'
$ProjectPath = Join-Path $RepoRoot 'MagickCrop\MagickCrop.csproj'
$PackageRoot = Join-Path $RepoRoot 'MagickCrop-Package'
$PackageProjectPath = Join-Path $PackageRoot 'MagickCrop-Package.wapproj'
$ManifestPath = Join-Path $PackageRoot 'Package.appxmanifest'
$BuildRoot = Join-Path $RepoRoot 'bld'
$PublishRoot = Join-Path $BuildRoot 'publish'
$ArtifactRoot = Join-Path $BuildRoot 'artifacts'
$MsixRoot = Join-Path $BuildRoot 'msix'

$BuildPathX64 = Join-Path $PublishRoot 'x64'
$BuildPathX64SC = Join-Path $PublishRoot 'x64-self-contained'
$BuildPathArm64 = Join-Path $PublishRoot 'arm64'
$BuildPathArm64SC = Join-Path $PublishRoot 'arm64-self-contained'

$MsixBuilds = @(
    @{ Name = 'x64'; Platform = 'x64'; OutputDir = (Join-Path $MsixRoot 'x64') }
    @{ Name = 'arm64'; Platform = 'ARM64'; OutputDir = (Join-Path $MsixRoot 'arm64') }
)

$FeedName = "$Project.appinstaller"
$BuildUnpackaged = -not $SkipUnpackaged
$BuildMsix = -not $SkipMsix

function Invoke-Git {
    param([Parameter(Mandatory)][string[]]$GitArguments)

    $Output = & git -C $RepoRoot @GitArguments
    if ($LASTEXITCODE -ne 0) {
        throw "git $($GitArguments -join ' ') failed with exit code $LASTEXITCODE."
    }
    return $Output
}

function Assert-CleanWorktree {
    if (-not $AllowDirty) {
        $Status = Invoke-Git -GitArguments @('status', '--porcelain')
        if ($Status) {
            throw "Working tree has uncommitted changes; commit/stash them or pass -AllowDirty.`n$($Status -join "`n")"
        }
    }
}

function Get-GitHubRepository {
    $OriginUrl = Invoke-Git -GitArguments @('remote', 'get-url', 'origin')
    if ($OriginUrl -notmatch 'github\.com[:/](?<repo>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+?)(?:\.git)?/?$') {
        throw "Could not determine the GitHub owner/repository from origin ($OriginUrl)."
    }
    return $Matches['repo']
}

function Invoke-Publish {
    param(
        [Parameter(Mandatory)][string]$Runtime,
        [Parameter(Mandatory)][string]$OutputPath,
        [Parameter(Mandatory)][bool]$SelfContained
    )

    $BuildType = if ($SelfContained) { 'self-contained' } else { 'framework-dependent' }
    Write-Host "Building $Runtime $BuildType..." -ForegroundColor Yellow

    $Arguments = @(
        'publish'
        $ProjectPath
        '--runtime', $Runtime
        '--configuration', 'Release'
        '--verbosity', 'minimal'
        '--output', $OutputPath
        '-p:EnableMsixTooling=true'
        '-p:PublishSingleFile=true'
        '-p:CopyOutputSymbolsToPublishDirectory=false'
        '--nologo'
    )

    if ($SelfContained) {
        $Arguments += @(
            '--self-contained'
            '-p:DebugSymbols=false'
            '-p:DebugType=None'
        )
    }
    else {
        $Arguments += '--no-self-contained'
    }

    if ($Runtime -eq 'win-x64') {
        $Arguments += "-p:PublishReadyToRun=$($SelfContained.ToString().ToLowerInvariant())"
    }

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "The $Runtime $BuildType publish failed with exit code $LASTEXITCODE."
    }
}

# ---------------------------------------------------------------------------------------------
# MSIX helpers
# ---------------------------------------------------------------------------------------------

function Find-MSBuild {
    # The packaging project needs Visual Studio's MSBuild (the DesktopBridge targets); `dotnet build` has none.
    $VsWhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $VsWhere)) {
        throw 'vswhere.exe was not found. Install Visual Studio with the Windows application packaging tools to build the MSIX, or pass -SkipMsix.'
    }
    $MSBuild = & $VsWhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' |
        Select-Object -First 1
    if (-not $MSBuild) {
        throw 'Visual Studio MSBuild was not found. Install Visual Studio with the Windows application packaging tools, or pass -SkipMsix.'
    }
    $DesktopBridge = Join-Path (Split-Path (Split-Path (Split-Path $MSBuild))) 'Microsoft\DesktopBridge\Microsoft.DesktopBridge.props'
    if (-not (Test-Path -LiteralPath $DesktopBridge)) {
        throw "$MSBuild has no DesktopBridge packaging targets. Add the Visual Studio 'Windows application packaging' component, or pass -SkipMsix."
    }
    return $MSBuild
}

function Find-MakeAppx {
    $Found = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]($_.Directory.Parent.Name) } -Descending |
        Select-Object -First 1
    if (-not $Found) {
        throw 'MakeAppx (Windows SDK) was not found.'
    }
    return $Found.FullName
}

function Read-ZipEntryText {
    param(
        [Parameter(Mandatory)][System.IO.Compression.ZipArchive]$Archive,
        [Parameter(Mandatory)][string]$Name
    )

    $Entry = $Archive.GetEntry($Name)
    if (-not $Entry) {
        throw "Missing package entry: $Name."
    }
    $Reader = [System.IO.StreamReader]::new($Entry.Open())
    try { return $Reader.ReadToEnd() } finally { $Reader.Dispose() }
}

function Get-PackageIdentity {
    param([Parameter(Mandatory)][string]$Path)

    $Zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        [xml]$PackageManifest = Read-ZipEntryText -Archive $Zip -Name 'AppxManifest.xml'
    }
    finally {
        $Zip.Dispose()
    }
    $Identity = $PackageManifest.Package.Identity
    [pscustomobject]@{
        Name = $Identity.Name
        Publisher = $Identity.Publisher
        Version = $Identity.Version
        Architecture = $Identity.ProcessorArchitecture
        Source = $Path
        AssetName = "$($Identity.Name)_$($Identity.Version)_$($Identity.ProcessorArchitecture)$([System.IO.Path]::GetExtension($Path))"
    }
}

# The identity the GitHub packages carry. The Store manifest has the Partner Center identity
# (Publisher="CN=<GUID>"), which the local certificate cannot sign, so the wapproj names the identity
# its GitHub releases use: <GitHubIdentityName> and <GitHubIdentityPublisher>.
function Get-ReleaseIdentity {
    param([Parameter(Mandatory)][xml]$Manifest)

    [xml]$Wapproj = Get-Content -LiteralPath $PackageProjectPath -Raw
    $Name = "$(@($Wapproj.Project.PropertyGroup.GitHubIdentityName) | Where-Object { $_ } | Select-Object -First 1)".Trim()
    $Publisher = "$(@($Wapproj.Project.PropertyGroup.GitHubIdentityPublisher) | Where-Object { $_ } | Select-Object -First 1)".Trim()
    if (-not $Name -or -not $Publisher) {
        throw "Set <GitHubIdentityName> and <GitHubIdentityPublisher> in $(Split-Path $PackageProjectPath -Leaf); the publisher must match the sign-msix certificate subject."
    }

    $Identity = $Manifest.Package.Identity
    [pscustomobject]@{
        Name = $Name
        Publisher = $Publisher
        Swapped = ($Name -cne $Identity.GetAttribute('Name') -or $Publisher -cne $Identity.GetAttribute('Publisher'))
    }
}

# A framework-dependent package needs its framework packages on the machine, and App Installer
# installs the ones listed in the feed. The feed is written before the build (every package embeds
# it), so find them up front: the Windows App Runtime in the restored NuGet packages, and the VC++
# runtime in the Windows SDK, which are what the build copies to Dependencies\. Test-ReleaseBundle
# then checks the feed against the PackageDependency elements the build actually wrote.
function Get-FrameworkPackages {
    & dotnet restore $ProjectPath --verbosity quiet | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet restore failed for $ProjectPath."
    }
    $AssetsFile = ((& dotnet msbuild $ProjectPath -nologo -getProperty:ProjectAssetsFile) | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $AssetsFile -or -not (Test-Path -LiteralPath $AssetsFile)) {
        throw "The restore wrote no assets file for $ProjectPath."
    }

    $Assets = Get-Content -LiteralPath $AssetsFile -Raw | ConvertFrom-Json
    $PackageFolders = @($Assets.packageFolders.PSObject.Properties.Name)
    $SdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Microsoft SDKs\Windows Kits\10\ExtensionSDKs'

    foreach ($Build in $MsixBuilds) {
        $Arch = $Build.Name

        # Microsoft.WindowsAppRuntime.2.msix, .1.6.msix or .2-experimentalF.msix; not the .Main, .DDLM or .Singleton packages.
        $Pattern = "^tools/MSIX/win10-$Arch/Microsoft\.WindowsAppRuntime\.\d+(\.\d+)?(-[A-Za-z0-9]+)?\.msix$"
        $Sources = foreach ($Library in $Assets.libraries.PSObject.Properties) {
            foreach ($File in @(@($Library.Value.files) -match $Pattern)) {
                $PackageFolders |
                    ForEach-Object { Join-Path (Join-Path $_ $Library.Value.path) $File } |
                    Where-Object { Test-Path -LiteralPath $_ } |
                    Select-Object -First 1
            }
        }
        $Runtime = @($Sources | ForEach-Object { Get-PackageIdentity -Path $_ }) |
            Sort-Object { [version]$_.Version } -Descending |
            Select-Object -First 1
        if (-not $Runtime) {
            throw "No Windows App Runtime framework package for $Arch was found in the restored packages ($AssetsFile)."
        }
        $Runtime

        foreach ($Vc in "Microsoft.VCLibs\14.0\Appx\Retail\$Arch\Microsoft.VCLibs.$Arch.14.00.appx",
                        "Microsoft.VCLibs.Desktop\14.0\Appx\Retail\$Arch\Microsoft.VCLibs.$Arch.14.00.Desktop.appx") {
            $VcPath = Join-Path $SdkRoot $Vc
            if (-not (Test-Path -LiteralPath $VcPath)) {
                throw "The VC++ runtime framework package was not found: $VcPath. Install the Windows SDK and UWP/C++ components."
            }
            Get-PackageIdentity -Path $VcPath
        }
    }
}

# The App Installer feed. Linking users to .../releases/latest/download/<feed> makes Windows install
# the right architecture from the bundle and keep the app updated from the newest stable release.
# Only the changed blocks are downloaded on update.
function New-AppInstallerFile {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$Tag,
        [Parameter(Mandatory)][string]$MsixVersion,
        [Parameter(Mandatory)][string]$BundleName,
        [Parameter(Mandatory)][object]$Identity,
        [object[]]$FrameworkPackages = @()
    )

    $Namespace = 'http://schemas.microsoft.com/appx/appinstaller/2021'
    $BaseUri = "https://github.com/$Repository/releases"
    $AssetBase = "$BaseUri/download/$([uri]::EscapeDataString($Tag))"

    $Document = New-Object System.Xml.XmlDocument
    [void]$Document.AppendChild($Document.CreateXmlDeclaration('1.0', 'utf-8', $null))
    $Installer = $Document.CreateElement('AppInstaller', $Namespace)
    $Installer.SetAttribute('Version', $MsixVersion)
    $Installer.SetAttribute('Uri', "$BaseUri/latest/download/$FeedName")
    [void]$Document.AppendChild($Installer)

    $Bundle = $Document.CreateElement('MainBundle', $Namespace)
    $Bundle.SetAttribute('Name', $Identity.Name)
    $Bundle.SetAttribute('Publisher', $Identity.Publisher)
    $Bundle.SetAttribute('Version', $MsixVersion)
    $Bundle.SetAttribute('Uri', "$AssetBase/$([uri]::EscapeDataString($BundleName))")
    [void]$Installer.AppendChild($Bundle)

    if ($FrameworkPackages.Count -gt 0) {
        $Dependencies = $Document.CreateElement('Dependencies', $Namespace)
        foreach ($Framework in $FrameworkPackages) {
            $Package = $Document.CreateElement('Package', $Namespace)
            $Package.SetAttribute('Name', $Framework.Name)
            $Package.SetAttribute('Publisher', $Framework.Publisher)
            $Package.SetAttribute('Version', $Framework.Version)
            $Package.SetAttribute('ProcessorArchitecture', $Framework.Architecture)
            $Package.SetAttribute('Uri', "$AssetBase/$([uri]::EscapeDataString($Framework.AssetName))")
            [void]$Dependencies.AppendChild($Package)
        }
        [void]$Installer.AppendChild($Dependencies)
    }

    # Check on launch (silently, never blocking) and in the background roughly every eight hours.
    $Settings = $Document.CreateElement('UpdateSettings', $Namespace)
    $OnLaunch = $Document.CreateElement('OnLaunch', $Namespace)
    $OnLaunch.SetAttribute('HoursBetweenUpdateChecks', '0')
    $OnLaunch.SetAttribute('ShowPrompt', 'false')
    $OnLaunch.SetAttribute('UpdateBlocksActivation', 'false')
    [void]$Settings.AppendChild($OnLaunch)
    [void]$Settings.AppendChild($Document.CreateElement('AutomaticBackgroundTask', $Namespace))
    [void]$Installer.AppendChild($Settings)

    $Document.Save($Path)
}

# Points the package at the Update.appinstaller packaged beside it (uap13:AutoUpdate), so even a
# package installed by double-clicking the bundle keeps updating. Edits the manifest in place; the
# caller restores the original bytes afterwards.
function Add-AutoUpdateReference {
    param([Parameter(Mandatory)][string]$Path)

    $Namespace = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/13'
    $Document = New-Object System.Xml.XmlDocument
    $Document.PreserveWhitespace = $true
    $Document.Load($Path)
    $Root = $Document.DocumentElement
    $Properties = $Root.Properties
    if ($Properties.GetElementsByTagName('AutoUpdate', $Namespace).Count -gt 0) {
        return
    }

    $Root.SetAttribute('xmlns:uap13', $Namespace)
    $Root.SetAttribute('IgnorableNamespaces', "$($Root.GetAttribute('IgnorableNamespaces')) uap13".Trim())
    $AutoUpdate = $Document.CreateElement('uap13', 'AutoUpdate', $Namespace)
    $AppInstaller = $Document.CreateElement('uap13', 'AppInstaller', $Namespace)
    $AppInstaller.SetAttribute('File', 'Update.appinstaller')
    [void]$AutoUpdate.AppendChild($AppInstaller)
    [void]$Properties.AppendChild($AutoUpdate)
    $Document.Save($Path)
}

# Gives the release packages the GitHub identity from Get-ReleaseIdentity. Edits the manifest in
# place; the caller restores the original bytes afterwards, so the committed manifest keeps the
# Store identity.
function Set-ReleaseIdentity {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][object]$Identity
    )

    $Document = New-Object System.Xml.XmlDocument
    $Document.PreserveWhitespace = $true
    $Document.Load($Path)
    $Root = $Document.DocumentElement
    $Root['Identity'].SetAttribute('Name', $Identity.Name)
    $Root['Identity'].SetAttribute('Publisher', $Identity.Publisher)
    $Document.Save($Path)
}

function Invoke-MsixBuild {
    param(
        [Parameter(Mandatory)][hashtable]$Build,
        [Parameter(Mandatory)][string]$MSBuild,
        [Parameter(Mandatory)][string]$FeedPath
    )

    if (Test-Path -LiteralPath $Build.OutputDir) {
        Remove-Item -LiteralPath $Build.OutputDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $Build.OutputDir -Force | Out-Null

    $Arguments = @(
        $PackageProjectPath
        '-restore'
        '-nologo'
        '-verbosity:minimal'
        '-nowarn:NU1701,NU1510'
        '-p:Configuration=Release'
        "-p:Platform=$($Build.Platform)"
        '-p:UapAppxPackageBuildMode=SideloadOnly'
        '-p:AppxBundle=Never'
        '-p:AppxPackageSigningEnabled=false'
        "-p:AppxPackageDir=$(Join-Path $Build.OutputDir '')"
        # Packages the feed as Update.appinstaller (see the Content item in the wapproj).
        "-p:ReleaseAppInstallerPath=$FeedPath"
    )

    Write-Host "Building MSIX for $($Build.Name)..." -ForegroundColor Yellow
    & $MSBuild @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "The $($Build.Name) MSIX build failed with exit code $LASTEXITCODE."
    }
}

# Proves the release does what the user experience depends on, before anything is uploaded: one
# bundle carrying both architectures (Windows installs the matching one), each package embedding the
# same feed and a block map (updates download only the changed blocks), and the feed naming the
# bundle and the framework packages it needs.
function Test-ReleaseBundle {
    param(
        [Parameter(Mandatory)][string]$BundlePath,
        [Parameter(Mandatory)][string]$FeedPath,
        [object[]]$FrameworkPackages = @()
    )

    [xml]$Feed = Get-Content -LiteralPath $FeedPath -Raw
    $Main = $Feed.AppInstaller.MainBundle
    if (-not $Main -or $Feed.AppInstaller.MainPackage) {
        throw 'The feed must describe a MainBundle.'
    }
    if ($Main.Version -cne $Feed.AppInstaller.Version) {
        throw 'The feed and bundle versions must match.'
    }
    if ([uri]::UnescapeDataString(([uri]$Main.Uri).Segments[-1]) -cne [System.IO.Path]::GetFileName($BundlePath)) {
        throw 'The feed URI must name the published bundle.'
    }
    $FeedText = [System.IO.File]::ReadAllText($FeedPath)
    $DependencyNodes = @($Feed.AppInstaller.Dependencies.Package)

    $Zip = [System.IO.Compression.ZipFile]::OpenRead($BundlePath)
    try {
        [xml]$BundleManifest = Read-ZipEntryText -Archive $Zip -Name 'AppxMetadata/AppxBundleManifest.xml'
        foreach ($Attribute in 'Name', 'Publisher', 'Version') {
            if ($BundleManifest.Bundle.Identity.GetAttribute($Attribute) -cne $Main.GetAttribute($Attribute)) {
                throw "Bundle identity does not match the feed ($Attribute)."
            }
        }

        $Architectures = @()
        $ApplicationPackages = @($BundleManifest.Bundle.Packages.Package | Where-Object Type -eq 'application')
        foreach ($Entry in $ApplicationPackages) {
            $Architecture = $Entry.Architecture
            if ($Architecture -notin 'x64', 'arm64' -or $Architecture -in $Architectures) {
                throw "Unexpected or duplicate application architecture: $Architecture."
            }
            $Architectures += $Architecture

            $Inner = $Zip.GetEntry($Entry.FileName)
            if (-not $Inner) {
                throw "Missing bundled package: $($Entry.FileName)."
            }
            $Stream = New-Object System.IO.MemoryStream
            try {
                $Source = $Inner.Open()
                try { $Source.CopyTo($Stream) } finally { $Source.Dispose() }
                $Stream.Position = 0
                $Package = New-Object System.IO.Compression.ZipArchive($Stream, [System.IO.Compression.ZipArchiveMode]::Read, $true)
                try {
                    [xml]$Manifest = Read-ZipEntryText -Archive $Package -Name 'AppxManifest.xml'
                    foreach ($Attribute in 'Name', 'Publisher', 'Version') {
                        if ($Manifest.Package.Identity.GetAttribute($Attribute) -cne $Main.GetAttribute($Attribute)) {
                            throw "$Architecture package identity does not match the feed ($Attribute)."
                        }
                    }
                    if ($Manifest.Package.Identity.ProcessorArchitecture -cne $Architecture) {
                        throw "$Architecture package declares architecture $($Manifest.Package.Identity.ProcessorArchitecture)."
                    }
                    if ((Read-ZipEntryText -Archive $Package -Name 'Update.appinstaller') -cne $FeedText) {
                        throw "The Update.appinstaller embedded in the $Architecture package differs from the published feed."
                    }
                    $Namespaces = New-Object System.Xml.XmlNamespaceManager($Manifest.NameTable)
                    $Namespaces.AddNamespace('p', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
                    $Namespaces.AddNamespace('uap13', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/13')
                    $Reference = $Manifest.SelectSingleNode('/p:Package/p:Properties/uap13:AutoUpdate/uap13:AppInstaller', $Namespaces)
                    if (-not $Reference -or $Reference.GetAttribute('File') -cne 'Update.appinstaller') {
                        throw "The $Architecture manifest must reference the embedded Update.appinstaller."
                    }
                    if (-not $Package.GetEntry('AppxBlockMap.xml')) {
                        throw "The $Architecture package has no block map, so updates could not be differential."
                    }
                    # The packaged app must carry its own .NET runtime; the manifest has no way to depend on one.
                    foreach ($RuntimeFile in 'MagickCrop/MagickCrop.exe', 'MagickCrop/hostfxr.dll', 'MagickCrop/coreclr.dll') {
                        if (-not $Package.GetEntry($RuntimeFile)) {
                            throw "The $Architecture package is missing $RuntimeFile; the packaged app must be self-contained."
                        }
                    }
                    # A machine without a framework the package declares could not install it.
                    foreach ($Dependency in $Manifest.SelectNodes('/p:Package/p:Dependencies/p:PackageDependency', $Namespaces)) {
                        $Listed = $DependencyNodes |
                            Where-Object { $_.Name -ceq $Dependency.Name -and $_.Publisher -ceq $Dependency.Publisher -and $_.ProcessorArchitecture -ceq $Architecture } |
                            Select-Object -First 1
                        if (-not $Listed -or [version]$Listed.Version -lt [version]$Dependency.MinVersion) {
                            throw "The $Architecture package depends on $($Dependency.Name) $($Dependency.MinVersion) or later, which the feed does not provide."
                        }
                    }
                }
                finally { $Package.Dispose() }
            }
            finally { $Stream.Dispose() }
        }
        foreach ($Required in 'x64', 'arm64') {
            if ($Required -notin $Architectures) {
                throw "The bundle is missing the $Required application package."
            }
        }
    }
    finally {
        $Zip.Dispose()
    }

    foreach ($Framework in $FrameworkPackages) {
        $Node = $DependencyNodes | Where-Object { $_.Name -ceq $Framework.Name -and $_.ProcessorArchitecture -ceq $Framework.Architecture }
        if (-not $Node -or $Node.Version -cne $Framework.Version -or $Node.Publisher -cne $Framework.Publisher) {
            throw "The feed does not list $($Framework.Name) $($Framework.Version) for $($Framework.Architecture)."
        }
        if ([uri]::UnescapeDataString(([uri]$Node.Uri).Segments[-1]) -cne $Framework.AssetName) {
            throw "The feed URI for $($Framework.Name) $($Framework.Architecture) does not match its release asset."
        }
    }
    Write-Host "  Verified bundle ($($Architectures -join ', ')), embedded feed, block maps and dependencies."
}

# Installed copies only update to a package with the identity they were installed with, so every
# release must keep the identity of the published one. Compares the build's identity with the feed
# the stable link serves; a 404 means no published release has a feed yet.
function Assert-PublishedIdentity {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][object]$Identity
    )

    $FeedUri = "https://github.com/$Repository/releases/latest/download/$FeedName"
    $Download = Join-Path ([System.IO.Path]::GetTempPath()) "$([guid]::NewGuid()).appinstaller"
    $Feed = New-Object System.Xml.XmlDocument
    try {
        try {
            Invoke-WebRequest -Uri $FeedUri -OutFile $Download -UseBasicParsing
        }
        catch {
            if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) {
                Write-Host '  No published release has an App Installer feed yet.'
                return
            }
            throw "Could not read the published feed $FeedUri to compare identities ($($_.Exception.Message))."
        }
        $Feed.Load($Download)
    }
    finally {
        Remove-Item -LiteralPath $Download -Force -ErrorAction SilentlyContinue
    }

    $Published = $Feed.AppInstaller.MainBundle
    if ($Published.GetAttribute('Name') -cne $Identity.Name -or $Published.GetAttribute('Publisher') -cne $Identity.Publisher) {
        throw "The published release is $($Published.GetAttribute('Name')) ($($Published.GetAttribute('Publisher'))), but this build would be $($Identity.Name) ($($Identity.Publisher)), which installed copies can't update to. Set GitHubIdentityName and GitHubIdentityPublisher in $(Split-Path $PackageProjectPath -Leaf) to the published identity."
    }
    Write-Host "  The published release has the same identity ($($Identity.Name))."
}

# Publishing the draft is manual, so check the live release afterwards: the stable link must serve
# this version's feed (not an older release, a pre-release or an unpublished draft), and every
# address in that feed must download. A tag changed while publishing shows up here as a failure.
function Test-PublishedRelease {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$MsixVersion,
        [Parameter(Mandatory)][string]$Tag
    )

    $FeedUri = "https://github.com/$Repository/releases/latest/download/$FeedName"
    $Download = Join-Path ([System.IO.Path]::GetTempPath()) "$([guid]::NewGuid()).appinstaller"
    $Feed = New-Object System.Xml.XmlDocument
    try {
        try {
            Invoke-WebRequest -Uri $FeedUri -OutFile $Download -UseBasicParsing
        }
        catch {
            throw "The stable link $FeedUri does not download ($($_.Exception.Message)). Is the release published, and not as a pre-release?"
        }
        $Feed.Load($Download)
    }
    finally {
        Remove-Item -LiteralPath $Download -Force -ErrorAction SilentlyContinue
    }

    $Served = $Feed.AppInstaller.Version
    if ($Served -cne $MsixVersion) {
        throw "The latest release serves version $Served, not $MsixVersion. Publish the $Tag draft as the latest release (not a pre-release)."
    }

    $Uris = @($Feed.AppInstaller.Uri, $Feed.AppInstaller.MainBundle.Uri) +
        @($Feed.AppInstaller.Dependencies.Package | ForEach-Object { $_.Uri }) |
        Where-Object { $_ }
    $Failed = @()
    foreach ($Uri in $Uris) {
        try {
            $Response = Invoke-WebRequest -Uri $Uri -Method Head -UseBasicParsing
            Write-Host "  $($Response.StatusCode) $Uri"
        }
        catch {
            Write-Host "  FAILED $Uri ($($_.Exception.Message))" -ForegroundColor Red
            $Failed += $Uri
        }
    }
    if ($Failed) {
        throw "$($Failed.Count) address(es) in the published feed do not download. Releases are immutable, so fix it with a new release under a higher version."
    }
    Write-Host "Verified the published release: $FeedUri serves $MsixVersion and every address in it downloads." -ForegroundColor Green
}

# ---------------------------------------------------------------------------------------------
# Preflight
# ---------------------------------------------------------------------------------------------

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'Building MagickCrop requires Windows.'
}

if ($SkipMsix -and $SkipUnpackaged) {
    throw '-SkipMsix and -SkipUnpackaged together leave nothing to build.'
}
if ($SkipUnpackaged -and -not $VerifyPublished -and -not $SkipRelease) {
    throw 'A GitHub release needs the unpackaged downloads. Omit -SkipUnpackaged or use -SkipRelease.'
}
if (-not $VerifyPublished -and -not $SkipRelease -and $SkipSigning) {
    throw 'A GitHub release cannot be created without signing. Omit -SkipSigning or use -SkipRelease.'
}

$RequiredTools = @('dotnet')
if ($VerifyPublished) {
    $RequiredTools += 'git'
}
else {
    if (-not $SkipSigning) {
        if ($BuildUnpackaged) { $RequiredTools += 'sign-exe' }
        if ($BuildMsix) { $RequiredTools += 'sign-msix' }
    }
    if (-not $SkipRelease) {
        $RequiredTools += 'git', 'gh'
    }
    elseif ($BuildMsix) {
        # The feed addresses name the GitHub repository, read from the origin remote.
        $RequiredTools += 'git'
    }
}
foreach ($Tool in $RequiredTools) {
    if (-not (Get-Command $Tool -ErrorAction SilentlyContinue)) {
        if ($Tool -in 'sign-exe', 'sign-msix') {
            throw "$Tool is required for signed artifacts. Load your signing profile or pass -SkipRelease -SkipSigning for a local build."
        }
        throw "$Tool is required but was not found on PATH."
    }
}

foreach ($RequiredFile in $ProjectPath, $PackageProjectPath, $ManifestPath) {
    if (-not (Test-Path -LiteralPath $RequiredFile -PathType Leaf)) {
        throw "Required file not found: $RequiredFile"
    }
}

$VersionOutput = & dotnet msbuild $ProjectPath -nologo -property:Configuration=Release -getProperty:Version
if ($LASTEXITCODE -ne 0) {
    throw 'Could not read the app version from MagickCrop.csproj.'
}
$Version = ($VersionOutput | Out-String).Trim()
if ($Version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$') {
    throw "Invalid app version returned by MSBuild: '$Version'."
}
$Tag = "v$Version"
$BundleName = "${Project}_$Version.msixbundle"

# The MSIX version comes from Package.appxmanifest (four numeric parts), the tag from the csproj;
# keep them in step so the exe and the package can't drift.
$ManifestText = [System.IO.File]::ReadAllText($ManifestPath)
$ManifestXml = [xml]$ManifestText
$MsixVersion = $ManifestXml.Package.Identity.GetAttribute('Version')
if ($BuildMsix -or $VerifyPublished) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$' -or $MsixVersion -cne "$Version.0") {
        throw "Package.appxmanifest Identity Version ($MsixVersion) must be the csproj Version ($Version) followed by .0. Bump both together."
    }
}

if ($VerifyPublished) {
    $Repository = Get-GitHubRepository
    Write-Host "Checking the published release of $Project $MsixVersion ($Repository)..." -ForegroundColor Cyan
    Test-PublishedRelease -Repository $Repository -MsixVersion $MsixVersion -Tag $Tag
    return
}

$ReleaseIdentity = $null
$MSBuild = $null
$MakeAppx = $null
if ($BuildMsix) {
    $ReleaseIdentity = Get-ReleaseIdentity -Manifest $ManifestXml
    $MSBuild = Find-MSBuild
    $MakeAppx = Find-MakeAppx
    Write-Host "MSIX: $($ReleaseIdentity.Name) ($($ReleaseIdentity.Publisher)), version $MsixVersion" -ForegroundColor DarkGray
    if ($ReleaseIdentity.Swapped) {
        Write-Host "Packaging as the GitHub identity; Package.appxmanifest keeps $($ManifestXml.Package.Identity.GetAttribute('Name')) for the Store." -ForegroundColor DarkGray
    }
}

Write-Host "Building MagickCrop $Version..." -ForegroundColor Green

if ($BuildMsix -or -not $SkipRelease) {
    $Repository = Get-GitHubRepository
}

if (-not $SkipRelease) {
    & gh auth status
    if ($LASTEXITCODE -ne 0) {
        throw 'gh is not authenticated. Run "gh auth login" first.'
    }

    $Commit = Invoke-Git -GitArguments @('rev-parse', '--verify', 'HEAD')
    Assert-CleanWorktree

    Invoke-Git -GitArguments @('fetch', 'origin', '--quiet') | Out-Null
    $RemoteBranches = Invoke-Git -GitArguments @('branch', '--remotes', '--contains', $Commit, '--list', 'origin/*')
    if (-not $RemoteBranches) {
        throw 'HEAD has not been pushed to a branch on origin. Push before releasing.'
    }

    $LocalTag = Invoke-Git -GitArguments @('tag', '--list', $Tag)
    $RemoteTag = Invoke-Git -GitArguments @('ls-remote', '--tags', 'origin', "refs/tags/$Tag")
    if ($LocalTag -or $RemoteTag) {
        throw "Tag $Tag already exists. Bump Version in MagickCrop.csproj and Package.appxmanifest before releasing."
    }

    $ReleaseTags = & gh api "repos/$Repository/releases" --paginate --jq '.[].tag_name'
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not check existing GitHub releases.'
    }
    if ($Tag -in $ReleaseTags) {
        throw "A release for $Tag already exists on GitHub (possibly a draft). Delete it or bump Version."
    }

    if ($BuildMsix) {
        Assert-PublishedIdentity -Repository $Repository -Identity $ReleaseIdentity
    }
}

Write-Host "`nCleaning previous build output..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $BuildRoot -Force | Out-Null
if ($BuildUnpackaged) {
    foreach ($Directory in $PublishRoot, $ArtifactRoot) {
        if (Test-Path -LiteralPath $Directory) {
            Remove-Item -LiteralPath $Directory -Recurse -Force
        }
    }
    New-Item -ItemType Directory -Path $PublishRoot, $ArtifactRoot -Force | Out-Null
}
if ($BuildMsix) {
    if (Test-Path -LiteralPath $MsixRoot) {
        Remove-Item -LiteralPath $MsixRoot -Recurse -Force
    }
    New-Item -ItemType Directory -Path $MsixRoot, $ArtifactRoot -Force | Out-Null
    # Earlier MSIX release files, when only the MSIX is rebuilt into an existing artifact folder.
    Get-ChildItem -LiteralPath $ArtifactRoot -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in '.msixbundle', '.appinstaller', '.msix', '.appx' } |
        Remove-Item -Force
}

# ---------------------------------------------------------------------------------------------
# Unpackaged downloads
# ---------------------------------------------------------------------------------------------

$ArtifactX64 = Join-Path $ArtifactRoot "$Project.exe"
$ArtifactArm64 = Join-Path $ArtifactRoot "$Project-arm64.exe"
$ArtifactX64SC = Join-Path $ArtifactRoot "$Project-x64-Self-Contained"
$ArtifactArm64SC = Join-Path $ArtifactRoot "$Project-arm64-Self-Contained"

if ($BuildUnpackaged) {
    Write-Host "`n=== Building x64 Versions ===" -ForegroundColor Magenta
    Invoke-Publish -Runtime 'win-x64' -OutputPath $BuildPathX64 -SelfContained $false
    Invoke-Publish -Runtime 'win-x64' -OutputPath $BuildPathX64SC -SelfContained $true

    Write-Host "`n=== Building ARM64 Versions ===" -ForegroundColor Magenta
    Invoke-Publish -Runtime 'win-arm64' -OutputPath $BuildPathArm64 -SelfContained $false
    Invoke-Publish -Runtime 'win-arm64' -OutputPath $BuildPathArm64SC -SelfContained $true

    Write-Host "`n=== Collecting Artifacts ===" -ForegroundColor Magenta
    $SourceX64 = Join-Path $BuildPathX64 "$Project.exe"
    $SourceArm64 = Join-Path $BuildPathArm64 "$Project.exe"
    foreach ($Executable in $SourceX64, $SourceArm64) {
        if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) {
            throw "Expected executable was not produced: $Executable"
        }
    }

    Move-Item -LiteralPath $SourceX64 -Destination $ArtifactX64
    Move-Item -LiteralPath $SourceArm64 -Destination $ArtifactArm64
    Move-Item -LiteralPath $BuildPathX64SC -Destination $ArtifactX64SC
    Move-Item -LiteralPath $BuildPathArm64SC -Destination $ArtifactArm64SC
    Rename-Item -LiteralPath (Join-Path $ArtifactArm64SC "$Project.exe") -NewName "$Project-arm64.exe"

    Remove-Item -LiteralPath $PublishRoot -Recurse -Force

    if (-not $SkipSigning) {
        Write-Host "`nSigning release executables..." -ForegroundColor Cyan
        & sign-exe -SearchPath $ArtifactRoot
        if ($LASTEXITCODE -ne 0) {
            throw "sign-exe failed with exit code $LASTEXITCODE. No release was created."
        }

        $Executables = @(Get-ChildItem -LiteralPath $ArtifactRoot -Filter '*.exe' -File -Recurse)
        if ($Executables.Count -eq 0) {
            throw "No release executables found in: $ArtifactRoot"
        }
        foreach ($Executable in $Executables) {
            $Signature = Get-AuthenticodeSignature -LiteralPath $Executable.FullName
            if ($Signature.Status -ne 'Valid') {
                throw "Release executable does not have a valid signature: $($Executable.FullName) ($($Signature.Status)). No release was created."
            }
        }
    }

    foreach ($Directory in $ArtifactX64SC, $ArtifactArm64SC) {
        Write-Host "Creating archive: $(Split-Path $Directory -Leaf).zip" -ForegroundColor Yellow
        Compress-Archive -Path (Join-Path $Directory '*') -DestinationPath "$Directory.zip" -Force
        Remove-Item -LiteralPath $Directory -Recurse -Force
    }
}

# ---------------------------------------------------------------------------------------------
# MSIX bundle
# ---------------------------------------------------------------------------------------------

$MsixAssetNames = @()
if ($BuildMsix) {
    Write-Host "`n=== Building MSIX Bundle ===" -ForegroundColor Magenta

    # The feed is written first because every package embeds a copy of it.
    $FrameworkPackages = @(Get-FrameworkPackages)
    $FeedPath = Join-Path $ArtifactRoot $FeedName
    New-AppInstallerFile -Path $FeedPath -Repository $Repository -Tag $Tag -MsixVersion $MsixVersion `
        -BundleName $BundleName -Identity $ReleaseIdentity -FrameworkPackages $FrameworkPackages
    Write-Host "Created App Installer feed $FeedName ($($FrameworkPackages.Count) framework package(s) listed)."

    # Only release builds get the GitHub identity and the Update.appinstaller reference; restore the
    # manifest afterwards. Abrupt process termination may require restoring it manually (git checkout).
    $OriginalManifest = [System.IO.File]::ReadAllBytes($ManifestPath)
    try {
        if ($ReleaseIdentity.Swapped) {
            Set-ReleaseIdentity -Path $ManifestPath -Identity $ReleaseIdentity
        }
        Add-AutoUpdateReference -Path $ManifestPath
        foreach ($Build in $MsixBuilds) {
            Invoke-MsixBuild -Build $Build -MSBuild $MSBuild -FeedPath $FeedPath
        }
    }
    finally {
        [System.IO.File]::WriteAllBytes($ManifestPath, $OriginalManifest)
    }

    Write-Host 'Collecting MSIX packages...' -ForegroundColor Yellow
    $StagingDir = Join-Path $MsixRoot 'bundle-staging'
    New-Item -ItemType Directory -Path $StagingDir -Force | Out-Null
    foreach ($Build in $MsixBuilds) {
        # Exclude Dependencies\* (the framework packages) - only collect the app's own package.
        $MsixFiles = @(Get-ChildItem -LiteralPath $Build.OutputDir -Recurse -Filter '*.msix' -File |
            Where-Object { $_.FullName -notmatch '\\Dependencies\\' })
        if ($MsixFiles.Count -ne 1) {
            throw "Expected one app package under $($Build.OutputDir) for $($Build.Name), found $($MsixFiles.Count): $(($MsixFiles | ForEach-Object Name) -join ', ')."
        }
        Copy-Item -LiteralPath $MsixFiles[0].FullName -Destination (Join-Path $StagingDir $MsixFiles[0].Name) -Force
        Write-Host "  Staged $($MsixFiles[0].Name)"
    }

    # One bundle holds both architectures: Windows installs the matching one, and updates are
    # applied per package block, so a small change downloads only the changed blocks.
    $BundlePath = Join-Path $ArtifactRoot $BundleName
    & $MakeAppx bundle /d $StagingDir /p $BundlePath /bv $MsixVersion /o | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw 'makeappx bundle failed.'
    }

    # Only the bundle is signed; the framework packages are Microsoft's and keep their signature.
    if ($SkipSigning) {
        Write-Host 'Leaving the bundle unsigned (-SkipSigning): it is for checking the build only and cannot be installed.' -ForegroundColor DarkYellow
    }
    else {
        Write-Host "`nSigning MSIX bundle..." -ForegroundColor Cyan
        & sign-msix -Path $BundlePath
        $Signature = Get-AuthenticodeSignature -LiteralPath $BundlePath
        if ($Signature.Status -ne 'Valid') {
            throw "$BundleName is not validly signed (status: $($Signature.Status)). No release was created."
        }
        Write-Host "  Verified signature on ${BundleName}: $($Signature.SignerCertificate.Subject)"
    }

    foreach ($Framework in $FrameworkPackages) {
        Copy-Item -LiteralPath $Framework.Source -Destination (Join-Path $ArtifactRoot $Framework.AssetName) -Force
    }

    Write-Host 'Verifying the MSIX release...' -ForegroundColor Yellow
    Test-ReleaseBundle -BundlePath $BundlePath -FeedPath $FeedPath -FrameworkPackages $FrameworkPackages

    Remove-Item -LiteralPath $MsixRoot -Recurse -Force
    $MsixAssetNames = @($BundleName, $FeedName) + @($FrameworkPackages | ForEach-Object AssetName)
}

# ---------------------------------------------------------------------------------------------
# Verify and release
# ---------------------------------------------------------------------------------------------

$AssetNames = @()
if ($BuildUnpackaged) {
    $AssetNames += @(
        "$Project.exe"
        "$Project-arm64.exe"
        "$Project-x64-Self-Contained.zip"
        "$Project-arm64-Self-Contained.zip"
    )
}
$AssetNames += $MsixAssetNames
$Assets = foreach ($Name in $AssetNames) {
    $Path = Join-Path $ArtifactRoot $Name
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Expected release artifact not found: $Path"
    }
    $File = Get-Item -LiteralPath $Path
    if ($File.Length -eq 0) {
        throw "Release artifact is empty: $Path"
    }
    $File
}

if ($BuildUnpackaged) {
    Write-Host "`n=== Version Information ===" -ForegroundColor Cyan
    $VersionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($ArtifactX64)
    Write-Host "Product Version: $($VersionInfo.ProductVersion)" -ForegroundColor White
    Write-Host "File Version: $($VersionInfo.FileVersion)" -ForegroundColor White
}

if ($SkipRelease) {
    Write-Host "`nBuild completed. Artifacts are in: $ArtifactRoot" -ForegroundColor Green
    return
}

if ((Invoke-Git -GitArguments @('rev-parse', '--verify', 'HEAD')) -ne $Commit) {
    throw 'HEAD changed during the build. No tag or release was created; rebuild from the intended commit.'
}
Assert-CleanWorktree

Write-Host "Creating local tag $Tag at $Commit..."
Invoke-Git -GitArguments @('tag', $Tag, $Commit) | Out-Null

$GhArguments = @(
    'release', 'create', $Tag
    '--repo', $Repository
    '--title', $Tag
    '--target', $Commit
    '--draft'
) + $Assets.FullName

$NotesFile = $null
try {
    if ($Notes) {
        $NotesFile = [System.IO.Path]::GetTempFileName()
        [System.IO.File]::WriteAllText($NotesFile, $Notes, [System.Text.UTF8Encoding]::new($false))
        $GhArguments += '--notes-file', $NotesFile
    }
    else {
        $GhArguments += '--generate-notes'
    }
    if ($Prerelease) {
        $GhArguments += '--prerelease'
    }

    Write-Host "Creating draft GitHub release $Tag..." -ForegroundColor Cyan
    & gh @GhArguments
    if ($LASTEXITCODE -ne 0) {
        throw "Release creation/upload failed. Check GitHub for a partial draft and remove it and the local tag before retrying (git tag -d $Tag)."
    }
}
finally {
    if ($NotesFile) {
        Remove-Item -LiteralPath $NotesFile -Force
    }
}

Write-Host "Draft release $Tag is ready with $($Assets.Count) artifacts. Publishing it on GitHub will create the remote tag at $Commit." -ForegroundColor Green
if ($BuildMsix) {
    if ($Prerelease) {
        Write-Host 'This is a pre-release, so the stable latest/download App Installer link will not serve it.' -ForegroundColor DarkYellow
    }
    Write-Host "Publish it as the latest release without changing the tag (the feed's addresses use $Tag), then run: .\build.ps1 -VerifyPublished" -ForegroundColor Green
}

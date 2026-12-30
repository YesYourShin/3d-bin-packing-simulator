[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$rootFolder = $PSScriptRoot
$sourceFolder = Join-Path $rootFolder 'src'
$releaseFolder = Join-Path $rootFolder 'dist'
$referenceFolder = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'

if (-not (Test-Path -LiteralPath (Join-Path $referenceFolder 'PresentationFramework.dll'))) {
    throw 'Install the .NET Framework 4.8 Developer Pack to build the application.'
}

$sdk = dotnet --list-sdks | ForEach-Object {
    if ($_ -match '^(\d+\.\d+\.\d+) \[(.*)\]$') {
        [pscustomobject]@{ Version = [version]$Matches[1]; Folder = $Matches[2] }
    }
} | Where-Object { $_.Version.Major -ge 8 } | Sort-Object Version -Descending | Select-Object -First 1
if (-not $sdk) {
    throw 'Install the .NET 8 SDK or a newer release to build the application.'
}

$compiler = Join-Path (Join-Path $sdk.Folder $sdk.Version.ToString()) 'Roslyn\bincore\csc.dll'
New-Item -ItemType Directory -Path $releaseFolder -Force | Out-Null
$exe = Join-Path $releaseFolder 'BinPackingSimulator.exe'
$assemblies = 'mscorlib', 'System', 'System.Core', 'System.Numerics', 'System.Xml', 'System.Runtime.Serialization', 'WindowsBase', 'PresentationCore', 'PresentationFramework', 'System.Xaml'
$references = $assemblies | ForEach-Object { '/reference:' + (Join-Path $referenceFolder ($_ + '.dll')) }
$sources = Get-ChildItem -LiteralPath $sourceFolder -Filter '*.cs' -File | ForEach-Object { $_.FullName }

dotnet $compiler /nologo /noconfig /nostdlib+ /target:winexe /platform:anycpu /optimize+ /deterministic+ /langversion:latest /utf8output "/out:$exe" @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Get-Item -LiteralPath $exe | Select-Object FullName,Length

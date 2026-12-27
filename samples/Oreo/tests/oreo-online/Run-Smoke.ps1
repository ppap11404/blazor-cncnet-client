param(
    [Parameter(Mandatory)] [string]$Install,
    [Parameter(Mandatory)] [string]$Fixture,
    [Parameter(Mandatory)] [string]$Map,
    [Parameter(Mandatory)] [string]$ClientBin
)
$ErrorActionPreference = 'Stop'
$Install = (Resolve-Path -LiteralPath $Install).Path
$ClientBin = (Resolve-Path -LiteralPath $ClientBin).Path
$Map = (Resolve-Path -LiteralPath $Map).Path
if (Test-Path -LiteralPath $Fixture) {throw 'Choose an unused directory for the test fixture.'}
$Fixture = (New-Item -ItemType Directory -Path $Fixture).FullName
$data = (Resolve-Path -LiteralPath "$Install/Game/Data").Path.Replace('\','/')
foreach ($name in 'Z','A','B') {
    $dir = New-Item -ItemType Directory -Path "$Fixture/$name"
    Copy-Item -LiteralPath "$Install/Game/Oreo.exe","$Install/Game/dxcompiler.dll" -Destination $dir.FullName
    Copy-Item -LiteralPath $Map -Destination "$dir/spawnmap.ini"
    $cfg = "[paths]`nra2_dir = '$data'`nsettings_dir = '.'`n"
    [IO.File]::WriteAllText("$dir/config.toml",$cfg)
    $audio = "[Audio]`nSoundVolume=0`nVoiceVolume=0`nScoreVolume=0`nInGameMusic=no`n"
    [IO.File]::WriteAllText("$dir/VERA.INI",$audio)
    [IO.File]::WriteAllText("$dir/RA2MD.ini",$audio)
}
New-Item -ItemType File -Path "$Fixture/.oreo-online-fixture" | Out-Null
dotnet build "$PSScriptRoot/Smoke.csproj" -c Release "-p:CncNetClientDir=$ClientBin" -o "$Fixture/runner"
if ($LASTEXITCODE -ne 0) {throw 'Failed to build the test runner.'}
dotnet "$Fixture/runner/Smoke.dll" $Fixture $Install
if ($LASTEXITCODE -ne 0) {throw 'Plugin smoke test failed.'}

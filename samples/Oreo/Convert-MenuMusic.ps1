# Run against the staging copy before packaging. Keep the original WMA intact.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Resources,
    [string]$FFmpeg = 'ffmpeg'
)
$ErrorActionPreference = 'Stop'
$source = Join-Path $Resources 'MainMenuTheme.wma'
$output = Join-Path $Resources 'MainMenuTheme.ogg'
foreach ($extension in 'mp3', 'ogg', 'wav') {
    if (Test-Path -LiteralPath (Join-Path $Resources "MainMenuTheme.$extension") -PathType Leaf) {
        Write-Output 'Web-compatible menu music already exists.'
        return
    }
}
if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing $source" }
$temp = Join-Path $Resources ("MainMenuTheme.{0}.ogg" -f [guid]::NewGuid())
try {
    & $FFmpeg -nostdin -v error -n -i $source -map 0:a:0 -map_metadata -1 -af asetpts=N/SR/TB -c:a libvorbis -q:a 5 $temp
    if ($LASTEXITCODE -ne 0) { throw "Menu music conversion failed ($LASTEXITCODE)" }
    Move-Item -LiteralPath $temp -Destination $output
    Write-Output $output
} finally {
    if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
}

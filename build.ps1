param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    dotnet build .\Vyperia.Optimizer.csproj -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The Windows build failed.' }
    $built = Join-Path $PSScriptRoot "bin\$Configuration\net48\Vyperia-Optimizer.exe"
    $version = (Get-Item -LiteralPath $built).VersionInfo.ProductVersion.Split('+')[0]
    $output = Join-Path $PSScriptRoot "dist\$version"
    [IO.Directory]::CreateDirectory($output) | Out-Null
    $target = Join-Path $output 'Vyperia-Optimizer.exe'
    Copy-Item -LiteralPath $built -Destination $target -Force
    $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksums = Join-Path $output 'SHA256SUMS.txt'
    [IO.File]::WriteAllText($checksums, "$hash  Vyperia-Optimizer.exe" + [Environment]::NewLine, (New-Object Text.UTF8Encoding($false)))
    Get-Item -LiteralPath $target, $checksums | Select-Object FullName, Length
} finally {
    Pop-Location
}

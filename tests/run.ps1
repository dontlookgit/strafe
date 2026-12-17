$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
dotnet build "$root/tests/Strafe.GoldenTests/Strafe.GoldenTests.csproj" -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project "$root/tests/Strafe.GoldenTests/Strafe.GoldenTests.csproj" -c Release --no-build
exit $LASTEXITCODE

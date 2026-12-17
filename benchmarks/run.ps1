param(
  [int]$Samples = 9,
  [int]$Warmup = 2,
  [double]$TargetMs = 250
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
dotnet build "$root/benchmarks/Strafe.Benchmarks/Strafe.Benchmarks.csproj" -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project "$root/benchmarks/Strafe.Benchmarks/Strafe.Benchmarks.csproj" -c Release --no-build -- --samples $Samples --warmup $Warmup --target-ms $TargetMs
exit $LASTEXITCODE

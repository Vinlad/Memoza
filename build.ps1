$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "src\Memoza.App\Memoza.App.csproj"
$out  = Join-Path $root "publish\Memoza"

Get-Process | Where-Object { $_.ProcessName -like "*Memoza*" } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

Remove-Item (Join-Path $root "src\Memoza.App\bin"), (Join-Path $root "src\Memoza.App\obj"), $out -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -c Release -o $out --nologo
Write-Host "Done: $out\Memoza.exe" -ForegroundColor Green

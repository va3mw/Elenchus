# A running copy locks the .exe, so close it before building.
$exe = Join-Path $PSScriptRoot 'publish\Elenchus.exe'
Get-Process Elenchus -ErrorAction SilentlyContinue | Where-Object Path -eq $exe | ForEach-Object {
    Write-Host 'Closing the running Elenchus...'
    $_ | Stop-Process
    $_.WaitForExit(5000) | Out-Null
}
# A downloaded copy (from Check for update) can carry a later time than a new build, and the
# build would then keep it. Remove it so that it is always rebuilt.
if (Test-Path $exe) { Remove-Item $exe -Force }
dotnet publish "$PSScriptRoot\src\Elenchus" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o "$PSScriptRoot\publish"

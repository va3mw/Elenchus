# A running copy locks the .exe, so close it before building.
$exe = Join-Path $PSScriptRoot 'publish\Elenchus.exe'
Get-Process Elenchus -ErrorAction SilentlyContinue | Where-Object Path -eq $exe | ForEach-Object {
    Write-Host 'Closing the running Elenchus...'
    $_ | Stop-Process
    $_.WaitForExit(5000) | Out-Null
}
dotnet publish "$PSScriptRoot\src\Elenchus" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o "$PSScriptRoot\publish"

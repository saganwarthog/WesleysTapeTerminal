$ErrorActionPreference = 'Stop'
dotnet build "$PSScriptRoot\WesleysTapeTerminal.csproj" -c Release -nologo
if ($LASTEXITCODE) { exit 1 }
$pkg = "$PSScriptRoot\package"
Copy-Item "$PSScriptRoot\bin\Release\netstandard2.1\WesleysTapeTerminal.dll" $pkg -Force
$version = (Get-Content "$pkg\manifest.json" -Raw | ConvertFrom-Json).version_number
New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
$zip = "$PSScriptRoot\dist\WesleysTapeTerminal-$version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path "$pkg\*" -DestinationPath $zip
"Package for Gale import: $zip"

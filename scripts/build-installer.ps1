# Gera dist\TanqueSetup.exe, com o app e o .NET dentro.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
$files = Join-Path $dist 'files'
$payload = Join-Path $dist 'payload.zip'
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

function Invoke-Dotnet {
    & $dotnet @args --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Falhou: dotnet $args" }
}

# Só apaga o que está direto em dist, e nunca através de um link de pasta que leve a outro lugar.
function Remove-FromDist([string[]] $names) {
    foreach ($name in $names) {
        if ($name -ne [IO.Path]::GetFileName($name) -or $name -in '', '.', '..') { throw "Fora de dist: '$name'" }
        $path = Join-Path $dist $name
        $links = @(Get-Item -LiteralPath $dist, $path -Force) + @(Get-ChildItem -LiteralPath $path -Recurse -Force) |
            Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }
        if ($links) { throw "Há um link em dist, apague-o à mão: $(@($links)[0].FullName)" }
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

# Limpa só o conteúdo: a própria pasta pode estar aberta no Explorador ou em um terminal.
if (Test-Path -LiteralPath $dist) { Remove-FromDist (Get-ChildItem -LiteralPath $dist -Force).Name }

Invoke-Dotnet publish "$root\src\Tanque.App" -c Release -r win-x64 --self-contained -o $files `
    -p:DebugType=none -p:SatelliteResourceLanguages=pt-BR

# O mesmo programa sem o pacote embutido serve de desinstalador.
$setup = "$root\src\Tanque.Setup"
Invoke-Dotnet build $setup -c Release -o "$dist\uninstaller" -p:DebugType=none
Copy-Item "$dist\uninstaller\TanqueSetup.exe" "$files\Uninstall.exe"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, $payload)
Invoke-Dotnet build $setup -c Release -o "$dist\installer" -p:DebugType=none "-p:Payload=$payload"
Move-Item "$dist\installer\TanqueSetup.exe" $dist
Remove-FromDist 'uninstaller', 'installer', 'files', 'payload.zip'

$result = Get-Item "$dist\TanqueSetup.exe"
Write-Host ("Instalador pronto: {0} ({1:0} MB)" -f $result.FullName, ($result.Length / 1MB))

param([switch]$Tests)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $sdk = (dotnet --list-sdks | Select-Object -Last 1)
    if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'SDK .NET 8 ou plus recent requis.' }
    $compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
    $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $refs = 'mscorlib','System','System.Core','System.Windows.Forms','System.Drawing','System.IO.Compression','System.IO.Compression.FileSystem' |
        ForEach-Object { "/reference:$fx\$_.dll" }
    $flags = '/nologo','/nostdlib+','/deterministic+','/optimize+','/platform:x64','/codepage:65001','/warnaserror+'
    $src = 'Catalog.cs','Install.cs','Host.cs','Harness.cs'
    $flags += '/reference:' + $fx + '\Microsoft.CSharp.dll'
    $flags += '/resource:../harness/portable/portable_server.py,portable_server.py',
              '/resource:../harness/proxy/server.py,server.py',
              '/resource:../harness/LICENSE,LICENSE'
    if ($Tests) {
        & dotnet $compiler @flags @refs /target:exe /out:Tests.exe @src Tests.cs
    } else {
        & dotnet $compiler @flags @refs /target:winexe /out:../QwenLocal.exe @src Main.cs
    }
    if ($LASTEXITCODE -ne 0) { throw 'Compilation impossible.' }
} finally { Pop-Location }

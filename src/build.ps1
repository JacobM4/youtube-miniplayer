# Rebuilds "YouTube Miniplayer.exe" with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$out = Split-Path $src
$exe = Join-Path $out 'YouTube Miniplayer.exe'
$sdkVersion = '1.0.4402.50'
$dlls = 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'
$license = 'WebView2 License.txt'

# Microsoft's WebView2 libraries: fetched once from NuGet, signature checked.
if ($dlls + $license | Where-Object { -not (Test-Path (Join-Path $out $_)) }) {
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
    New-Item -ItemType Directory $tmp | Out-Null
    try {
        $pkg = Join-Path $tmp 'sdk.zip'
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$sdkVersion/microsoft.web.webview2.$sdkVersion.nupkg" -OutFile $pkg -UseBasicParsing
        [IO.Compression.ZipFile]::ExtractToDirectory($pkg, (Join-Path $tmp 'sdk'))
        $found = "lib\net462\$($dlls[0])", "lib\net462\$($dlls[1])", "runtimes\win-x64\native\$($dlls[2])"
        foreach ($f in $found) {
            $file = Join-Path $tmp "sdk\$f"
            $sig = Get-AuthenticodeSignature $file
            if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "Bad signature on $f" }
            Copy-Item $file $out
        }
        Copy-Item (Join-Path $tmp 'sdk\LICENSE.txt') (Join-Path $out $license)
    } finally { Remove-Item $tmp -Recurse -Force }
}

$ico = Join-Path $src 'app.ico'
if (-not (Test-Path $ico)) { & "$src\make-icon.ps1" $ico }

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$common = '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/win32icon:$ico",
    "/win32manifest:$src\app.manifest", "/resource:$ico,app.ico",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'

# The player
& $csc $common "/out:$exe" /r:System.Web.Extensions.dll "/r:$out\$($dlls[0])" "/r:$out\$($dlls[1])" "$src\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

# The installer, with the player packed inside it
$setup = Join-Path $out 'YouTube Miniplayer Setup.exe'
$payload = foreach ($file in @(Split-Path $exe -Leaf) + $dlls + $license) { "/resource:$out\$file,$file" }
& $csc $common "/out:$setup" /r:Microsoft.CSharp.dll $payload "$src\setup\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
"Built $exe"
"Built $setup"

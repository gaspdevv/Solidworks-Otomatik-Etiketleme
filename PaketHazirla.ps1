param(
    [Parameter(Mandatory)][string]$TemelPaket,
    [Parameter(Mandatory)][ValidateSet('2020','2023')][string]$SolidWorks,
    [Parameter(Mandatory)][string]$Hedef,
    [string]$CecilAssembly
)
$ErrorActionPreference = 'Stop'
$base = (Resolve-Path -LiteralPath $TemelPaket).Path
$baseFiles = Join-Path $base 'dist/addin-v24'
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Hedef)
if (Test-Path -LiteralPath $target) { throw 'Hedef klasor daha once olusturulmus. Yeni bir yol secin.' }
$versionRoot = 'SolidWorks' + $SolidWorks
$files = @(
    'SolidWorksCopilot.Addin.dll', 'Pronom.Copilot.ProductCard.dll',
    'SolidWorks.Interop.sldworks.dll', 'SolidWorks.Interop.swconst.dll',
    'SolidWorks.Interop.swpublished.dll'
)
foreach ($file in $files) {
    if (!(Test-Path -LiteralPath (Join-Path $baseFiles $file) -PathType Leaf)) { throw "Eksik temel dosya: $file" }
}
$build = Join-Path $PSScriptRoot ('build/' + $versionRoot)
$runtime = Join-Path $build 'bin/Pronom.Copilot.Odoo/release/Pronom.Copilot.Odoo.dll'
& dotnet build (Join-Path $PSScriptRoot 'src/Pronom.Copilot.Odoo.csproj') -c Release --artifacts-path $build "-p:SolidWorksInteropDir=$baseFiles"
if ($LASTEXITCODE -ne 0) { throw 'Co-Pilot derlenemedi.' }
$cecilArgs = @()
if ($CecilAssembly) { $cecilArgs += '-p:CecilAssembly=' + (Resolve-Path -LiteralPath $CecilAssembly).Path }
& dotnet build (Join-Path $PSScriptRoot 'src/PlakaSohbetBaglanti.csproj') -c Release --artifacts-path $build @cecilArgs
if ($LASTEXITCODE -ne 0) { throw 'Sohbet baglanti araci derlenemedi.' }
$inputDll = Join-Path $baseFiles $files[0]
$outputDll = Join-Path $build 'SolidWorksCopilot.Addin.dll'
& dotnet (Join-Path $build 'bin/PlakaSohbetBaglanti/release/PlakaSohbetBaglanti.dll') $inputDll $outputDll $runtime
if ($LASTEXITCODE -ne 0) { throw 'Sohbet baglantisi dogrulanamadi.' }
$install = Join-Path $PSScriptRoot "install/$versionRoot"
$productDllHash = (Get-FileHash -LiteralPath (Join-Path $baseFiles $files[1])).Hash
$script = [IO.File]::ReadAllText((Join-Path $install 'Kurulum.ps1'))
if (!$script.Contains($productDllHash)) { throw 'Urun karti DLL surumu secilen SolidWorks surumuyle eslesmiyor.' }
$addInHash = (Get-FileHash -LiteralPath $outputDll).Hash
$pattern = "(?<=SolidWorksCopilot\.Addin\.dll'\}\)\.SHA256 -ne ')[A-F0-9]{64}"
if ([regex]::Matches($script, $pattern).Count -ne 1) { throw 'Kurulumdaki dogrulama satiri bulunamadi.' }
$destination = Join-Path $target 'dist/addin-v24'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $install 'KURULUM.cmd') -Destination $target
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $target 'README-KURULUM.md')
foreach ($file in $files[1..($files.Count-1)]) {
    Copy-Item -LiteralPath (Join-Path $baseFiles $file) -Destination $destination
}
Copy-Item -LiteralPath $outputDll,$runtime -Destination $destination
$manifest = [ordered]@{
    Version = "2026.11.30.1-Delikli-Plaka-Pilot-$versionRoot"
    Files = @(foreach ($file in Get-ChildItem -LiteralPath $destination -File) {
        @{ File = 'dist/addin-v24/' + $file.Name; SHA256 = (Get-FileHash -LiteralPath $file.FullName).Hash }
    })
}
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $target 'paket.json') -Encoding UTF8
$setup = Join-Path $target 'Kurulum.ps1'
[IO.File]::WriteAllText($setup, [regex]::Replace($script, $pattern, $addInHash), [Text.UTF8Encoding]::new($true))
& $setup -Dogrula
Write-Output "Kurulum paketi: $target"

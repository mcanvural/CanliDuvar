# Canlı Duvar: taşınabilir paket oluşturur (.NET kurulumu GEREKTİRMEZ, WebView2 Runtime gerekir).
# Çıktı: dist\CanliDuvar-<sürüm>-win-x64.zip
# Zip'i 64 bit Windows 11'de bir klasöre çıkarıp app\CanliDuvar.exe'yi çalıştırman yeterli.
# Not: İlk çalıştırmada .NET çalışma zamanı paketi indirilir, bu yüzden oyun oynarken çalıştırma.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src\CanliDuvar\CanliDuvar.csproj'
$ver  = ([xml](Get-Content $proj -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$work = Join-Path $env:TEMP 'CanliDuvarPaket'
$pkg  = Join-Path $work 'CanliDuvar'
$dist = Join-Path $root 'dist'

# Pakete SADECE bunlar girer. Kullanıcının kendi eklediği (telifli olabilecek) duvar kâğıtları kopyalanmaz.
# Yeni bir hazır duvar kâğıdı eklersen .gitignore içindeki listeye de ekle.
$bundled = 'akiskan', 'atesbocekleri', 'aurora', 'lavlambasi', 'muzik', 'nebula', 'saat', 'synthwave'

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force "$pkg\app", "$pkg\licenses", "$pkg\Wallpapers\.previews", $dist | Out-Null

Write-Host 'Derleniyor (self-contained, düşük öncelik)...'
$dotnet = (Get-Command dotnet).Source
$p = Start-Process $dotnet -ArgumentList @(
    'publish', "`"$proj`"", '-c', 'Release', '-o', "`"$pkg\app`"",
    '--self-contained', 'true', '-p:PublishReadyToRun=false', '-m:1', '-nodeReuse:false', '-clp:ErrorsOnly'
) -NoNewWindow -PassThru
$null = $p.Handle   # tutamaç alınmazsa Windows PowerShell 5.1'de ExitCode boş kalır
try { $p.PriorityClass = 'BelowNormal' } catch {}
$p.WaitForExit()
if ($p.ExitCode -ne 0) { throw "Derleme başarısız ($($p.ExitCode))" }
Remove-Item "$pkg\app\*.xml", "$pkg\app\*.pdb" -ErrorAction SilentlyContinue

Write-Host 'Duvar kâğıtları kopyalanıyor...'
foreach ($name in @('_lib') + $bundled) {
    Copy-Item (Join-Path $root "Wallpapers\$name") "$pkg\Wallpapers\$name" -Recurse
}
foreach ($name in $bundled) {
    $thumb = Join-Path $root "Wallpapers\.previews\$name.jpg"
    if (Test-Path $thumb) { Copy-Item $thumb "$pkg\Wallpapers\.previews\" }
}

foreach ($f in 'README.md', 'README.tr.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md') { Copy-Item (Join-Path $root $f) $pkg }
$sdk = Split-Path -Parent $dotnet
Copy-Item "$sdk\LICENSE.txt" "$pkg\licenses\dotnet-LICENSE.txt"
Copy-Item "$sdk\ThirdPartyNotices.txt" "$pkg\licenses\dotnet-ThirdPartyNotices.txt"

$zip = Join-Path $dist "CanliDuvar-$ver-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $pkg -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $work -Recurse -Force
Write-Host ('Hazır: {0} ({1:N0} MB)' -f $zip, ((Get-Item $zip).Length / 1MB))
Write-Host ('SHA256: ' + (Get-FileHash $zip -Algorithm SHA256).Hash)

<#
  Locus test betiği (Windows PowerShell / PowerShell 7)

  Kullanım (Locus klasöründe):
    .\run-tests.ps1              # Birim + entegrasyon testleri (SQL Server ve LocusDb gerekir)
    .\run-tests.ps1 -Unit        # Yalnızca birim testleri (veritabanı gerekmez)
    .\run-tests.ps1 -Coverage    # Ek olarak kod kapsamı (coverage.cobertura.xml)

  Çıktılar TestResults klasörüne yazılır:
    test-results.trx   Visual Studio / Azure DevOps ile açılabilen ayrıntılı sonuç
    summary.md         Her testin adı ve sonucu (rapora eklenecek dosya)

  Betik çalışmazsa önce:  Set-ExecutionPolicy -Scope Process Bypass
#>
param(
    [switch]$Unit,
    [switch]$Coverage
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-Location -Path $PSScriptRoot

$results = Join-Path $PSScriptRoot 'TestResults'
if (Test-Path $results) { Remove-Item $results -Recurse -Force }
New-Item -ItemType Directory -Path $results | Out-Null

$testArgs = @(
    'test', 'Locus.Tests/Locus.Tests.csproj',
    '--logger', 'trx;LogFileName=test-results.trx',
    '--logger', 'console;verbosity=normal',
    '--results-directory', $results
)
if ($Unit) { $testArgs += @('--filter', 'Category=Unit') }
if ($Coverage) { $testArgs += @('--collect', 'XPlat Code Coverage') }

Write-Host "dotnet $($testArgs -join ' ')" -ForegroundColor Cyan
& dotnet @testArgs
$exitCode = $LASTEXITCODE

# ---- TRX → summary.md
$trx = Get-ChildItem $results -Filter 'test-results.trx' -Recurse | Select-Object -First 1
if ($trx) {
    [xml]$xml = Get-Content $trx.FullName -Encoding UTF8
    $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    $counters = (Select-Xml -Xml $xml -XPath '//t:ResultSummary/t:Counters' -Namespace $ns).Node
    $rows = Select-Xml -Xml $xml -XPath '//t:UnitTestResult' -Namespace $ns | ForEach-Object { $_.Node } |
        Sort-Object testName

    $lines = @()
    $lines += '# Locus — Otomatik Test Sonuçları'
    $lines += ''
    $lines += "- Tarih: $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
    $lines += "- Makine: $env:COMPUTERNAME · .NET: $(dotnet --version)"
    $lines += "- Kapsam: $(if ($Unit) { 'Yalnızca birim testleri' } else { 'Birim + entegrasyon testleri' })"
    $lines += "- Toplam: $($counters.total) · Başarılı: $($counters.passed) · Başarısız: $($counters.failed) · Atlanan: $([int]$counters.total - [int]$counters.executed)"
    $lines += ''
    $lines += '| Test | Sonuç | Süre |'
    $lines += '|---|---|---|'
    foreach ($r in $rows) {
        $outcome = switch ($r.outcome) { 'Passed' { 'Geçti' } 'Failed' { 'KALDI' } default { $r.outcome } }
        $duration = if ($r.duration) { ([TimeSpan]::Parse($r.duration)).TotalMilliseconds.ToString('0') + ' ms' } else { '' }
        $name = $r.testName -replace '\|', '/'
        $lines += "| $name | $outcome | $duration |"
    }

    $failed = $rows | Where-Object { $_.outcome -eq 'Failed' }
    if ($failed) {
        $lines += ''
        $lines += '## Başarısız testlerin hata mesajları'
        foreach ($f in $failed) {
            $msg = $f.Output.ErrorInfo.Message
            $lines += ''
            $lines += "### $($f.testName)"
            $lines += '```'
            $lines += "$msg"
            $lines += '```'
        }
    }

    $summary = Join-Path $results 'summary.md'
    $lines | Set-Content -Path $summary -Encoding UTF8
    Write-Host ''
    Write-Host "Toplam $($counters.total) · Başarılı $($counters.passed) · Başarısız $($counters.failed)" -ForegroundColor $(if ($counters.failed -eq '0') { 'Green' } else { 'Red' })
    Write-Host "Özet: $summary" -ForegroundColor Cyan
}
else {
    Write-Host 'TRX dosyası oluşmadı; derleme hatası olabilir. Yukarıdaki çıktıyı kontrol edin.' -ForegroundColor Red
}

exit $exitCode

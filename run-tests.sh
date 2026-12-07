#!/usr/bin/env bash
# Locus test betiği (Linux / macOS). Kullanım: ./run-tests.sh [--unit]
#   --unit : yalnızca birim testleri (veritabanı gerekmez)
# Çıktı: TestResults/test-results.trx ve TestResults/summary.md
set -u
cd "$(dirname "$0")"
rm -rf TestResults && mkdir -p TestResults
args=(test Locus.Tests/Locus.Tests.csproj --logger "trx;LogFileName=test-results.trx" --logger "console;verbosity=normal" --results-directory TestResults)
[ "${1:-}" = "--unit" ] && args+=(--filter "Category=Unit")
dotnet "${args[@]}"
code=$?
trx=$(find TestResults -name test-results.trx | head -1)
if [ -n "$trx" ] && command -v python3 >/dev/null; then
python3 - "$trx" > TestResults/summary.md <<'PY'
import sys, xml.etree.ElementTree as ET
ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
root=ET.parse(sys.argv[1]).getroot()
c=root.find('.//t:ResultSummary/t:Counters',ns).attrib
print('# Locus — Otomatik Test Sonuçları\n')
print(f"- Toplam: {c['total']} · Başarılı: {c['passed']} · Başarısız: {c['failed']}\n")
print('| Test | Sonuç | Süre |\n|---|---|---|')
for r in sorted(root.iterfind('.//t:UnitTestResult',ns), key=lambda r:r.get('testName')):
    o={'Passed':'Geçti','Failed':'KALDI'}.get(r.get('outcome'),r.get('outcome'))
    print(f"| {r.get('testName').replace('|','/')} | {o} | {r.get('duration','')} |")
for r in root.iterfind('.//t:UnitTestResult',ns):
    if r.get('outcome')=='Failed':
        m=r.find('.//t:Message',ns)
        print(f"\n### {r.get('testName')}\n```\n{m.text if m is not None else ''}\n```")
PY
echo "Özet: TestResults/summary.md"
fi
exit $code

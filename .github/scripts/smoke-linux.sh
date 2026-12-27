#!/usr/bin/env bash
set -euo pipefail

app="${1:?Pass the directory containing the Linux executable}/KAGEYOMI"
test -x "$app"
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$work/bundle"

check_links() {
    local dependencies
    dependencies=$(LC_ALL=C ldd "$1")
    printf '%s\n' "$dependencies"
    [[ "$dependencies" != *"not found"* ]]
}

check_links "$app"
timeout -k 5s 60s xvfb-run -a -s '-screen 0 1920x1080x24' "$app" --smoke-test "$work/report"
# Отчёт smoke-теста может начинаться с UTF-8 BOM.
sed '1s/^\xEF\xBB\xBF//' "$work/report/smoke_report.txt" > "$work/status"
grep -Fx 'Status=OK' "$work/status"
grep -Fx 'Screen=LanHostSetup' "$work/status"

shopt -s nullglob
bundles=("$work"/bundle/KAGEYOMI/*)
test "${#bundles[@]}" -eq 1
test -f "${bundles[0]}/libSkiaSharp.so"
test -f "${bundles[0]}/libHarfBuzzSharp.so"
for lib in "${bundles[0]}"/*.so; do
    check_links "$lib"
done

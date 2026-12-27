#!/usr/bin/env bash
# Запуск из корня репозитория: bash tools/package-linux.sh [каталог-публикации [каталог-вывода]]
set -euo pipefail

project=src/Kageyomi.App/Kageyomi.App.csproj
version=$(dotnet msbuild "$project" -nologo -getProperty:Version)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || {
    echo "Unexpected application version: $version" >&2
    exit 1
}
archive="KAGEYOMI-v$version-linux-x64.tar.gz"
output=${2:-publish}
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
stage=${1:-$work/stage}
if (( $# == 0 )); then
    dotnet publish "$project" -c Release --no-restore -p:PublishProfile=linux-x64 -o "$stage"
fi

exe="$stage/KAGEYOMI"
if [[ ! -f $exe || ! -x $exe || -L $exe || $(find "$stage" -mindepth 1 -printf '%f\n') != KAGEYOMI ]]; then
    echo "Expected exactly one executable KAGEYOMI in $stage" >&2
    exit 1
fi
# ELF64, little-endian, EM_X86_64.
if [[ $(od -An -tx1 -N6 "$exe" | tr -d ' ') != 7f454c460201 ||
      $(od -An -tx1 -j18 -N2 "$exe" | tr -d ' ') != 3e00 ]]; then
    echo "Expected an x86-64 ELF binary" >&2
    exit 1
fi

mkdir "$work/KAGEYOMI"
install -m755 "$exe" "$work/KAGEYOMI/"
install -m644 packaging/linux/{KAGEYOMI.desktop,KAGEYOMI.png,README.md} THIRD_PARTY_NOTICES.md "$work/KAGEYOMI/"
mkdir -p "$output"
tar --sort=name --owner=0 --group=0 --numeric-owner --mtime="@${SOURCE_DATE_EPOCH:-0}" \
    -C "$work" -czf "$output/$archive" KAGEYOMI
cd "$output"
sha256sum "$archive" > "$archive.sha256"
sha256sum -c "$archive.sha256"

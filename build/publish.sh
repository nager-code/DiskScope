#!/usr/bin/env bash
# Builds the release packages of DiskScope.
#
#   build/publish.sh            both platforms
#   build/publish.sh linux-x64  only Linux
#   build/publish.sh win-x64    only Windows
#
# Output goes to publish/: DiskScope-<version>-linux-x64.tar.gz and
# DiskScope-<version>-win-x64.zip. Both are self-contained: no .NET
# installation is needed on the target machine.
#
# The version comes from DISKSCOPE_VERSION when it is set (a leading "v" is
# dropped, so a tag such as v1.2.0 can be passed as it is), otherwise from
# <Version> in Directory.Build.props. CI sets it from the release tag.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="$root/publish"
project="$root/src/DiskScope/DiskScope.csproj"
version="${DISKSCOPE_VERSION:-}"
version="${version#v}"
[ -n "$version" ] || version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -n1)"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "error: '$version' is not a version such as 1.2.0" >&2
  exit 1
fi
echo "== Version $version"
rids=("$@")
[ ${#rids[@]} -eq 0 ] && rids=(linux-x64 win-x64)

mkdir -p "$out"
for rid in "${rids[@]}"; do
  stage="$out/$rid/DiskScope"
  rm -rf "$out/$rid"
  echo "== Publishing $rid"
  dotnet publish "$project" -c Release -r "$rid" --self-contained true \
    -p:Version="$version" \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:DebugType=embedded \
    -p:EnableCompressionInSingleFile=true \
    -o "$stage"
  # Native libraries ship their own debug symbols; users do not need them.
  find "$stage" -name '*.pdb' -delete
  cp "$root/README.md" "$stage/"
  [ -f "$root/LICENSE" ] && cp "$root/LICENSE" "$stage/LICENSE.txt"

  case "$rid" in
    linux-*)
      chmod +x "$stage/DiskScope"
      tar -C "$out/$rid" -czf "$out/DiskScope-$version-$rid.tar.gz" DiskScope
      echo "   -> publish/DiskScope-$version-$rid.tar.gz"
      ;;
    win-*)
      (cd "$out/$rid" && rm -f "$out/DiskScope-$version-$rid.zip" && zip -qr "$out/DiskScope-$version-$rid.zip" DiskScope)
      echo "   -> publish/DiskScope-$version-$rid.zip"
      ;;
  esac
done

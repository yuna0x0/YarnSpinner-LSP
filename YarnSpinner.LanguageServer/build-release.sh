#!/bin/bash

# Builds the language server as a self-contained, single-file executable for
# each target, and writes yarnspinner.languageserver-<target>.zip for each one.
#
# Usage: build-release.sh [-o <output directory>] [-v <version>] [<target>...]
#
#   -o  Where the zip files are written.
#       Default: YarnSpinner.LanguageServer/bin/dist
#   -v  The version that the server reports, for example 3.3.2-lsp.1
#
# Targets are .NET runtime identifiers. With no targets, all six are built.

set -euo pipefail

ALL_TARGETS=(win-x64 win-arm64 osx-x64 osx-arm64 linux-x64 linux-arm64)

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$REPO_ROOT/YarnSpinner.LanguageServer/YarnLanguageServer.csproj"

OUTPUT_DIR="$REPO_ROOT/YarnSpinner.LanguageServer/bin/dist"
VERSION=""

while getopts "o:v:h" option; do
    case "$option" in
        o) OUTPUT_DIR="$OPTARG" ;;
        v) VERSION="$OPTARG" ;;
        h) sed -n '3,12p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) sed -n '3,12p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2; exit 2 ;;
    esac
done
shift $((OPTIND - 1))

TARGETS=("$@")
if [ ${#TARGETS[@]} -eq 0 ]; then
    TARGETS=("${ALL_TARGETS[@]}")
fi

for target in "${TARGETS[@]}"; do
    if [[ ! " ${ALL_TARGETS[*]} " == *" $target "* ]]; then
        echo "Unknown target: $target (expected one of: ${ALL_TARGETS[*]})" >&2
        exit 2
    fi
done

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

VERSION_ARGS=()
if [ -n "$VERSION" ]; then
    VERSION_ARGS=("-p:LanguageServerVersion=$VERSION")
fi

for target in "${TARGETS[@]}"; do
    name="yarnspinner.languageserver-$target"
    publish_dir="$OUTPUT_DIR/$name"

    echo "Building $name"
    rm -rf "$publish_dir" "$OUTPUT_DIR/$name.zip"

    dotnet publish "$PROJECT" \
        --configuration Release \
        --runtime "$target" \
        --self-contained true \
        -p:UseAppHost=true \
        -p:PublishSingleFile=true \
        ${VERSION_ARGS[@]+"${VERSION_ARGS[@]}"} \
        --output "$publish_dir" \
        --nologo

    # The executable is at the root of the zip.
    (cd "$publish_dir" && zip -q -r -X "$OUTPUT_DIR/$name.zip" .)
done

echo
ls -l "$OUTPUT_DIR"/*.zip

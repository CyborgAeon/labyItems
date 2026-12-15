#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
if [[ $# -gt 1 || ( $# -eq 1 && $1 != --android ) ]]; then
    echo "Usage: bash tools/setup-dev.sh [--android]" >&2
    exit 2
fi

sdk=$(awk -F '"' '/"version"[[:space:]]*:/ { print $4; exit }' global.json)
if [[ -z "$sdk" ]]; then
    echo "Missing SDK version in global.json" >&2
    exit 1
fi

if [[ "$(dotnet --version 2>/dev/null || true)" != "$sdk" ]]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
    if [[ "$(dotnet --version 2>/dev/null || true)" != "$sdk" ]]; then
        bash ./dotnet-install.sh --jsonfile global.json --install-dir "$DOTNET_ROOT" --no-path
    fi
    echo 'For subsequent commands, run: export PATH="$HOME/.dotnet:$PATH"'
fi

selected=$(dotnet --version)
if [[ "$selected" != "$sdk" ]]; then
    echo "Expected .NET SDK $sdk, found $selected" >&2
    exit 1
fi

echo "Restoring unit tests with .NET SDK $selected"
dotnet restore tests/labyItems.Tests/labyItems.Tests.csproj

if [[ ${1:-} == --android ]]; then
    if [[ $(uname -s) != Darwin ]]; then
        echo "The app declares Android on macOS and Windows only. See README.md for Windows setup." >&2
        exit 1
    fi
    dotnet build labyItems/labyItems.csproj -c Debug -f net10.0-android
fi

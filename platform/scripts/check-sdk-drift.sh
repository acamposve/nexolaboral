#!/bin/sh
# SDK drift check: verify the reference SDK matches its declared checksum manifest.
#
# The reference SDK lives in this repo (sdk/dotnet, sdk/typescript). The three app repos
# (convencion-aspire-ai, avila-erp, bp-laboral) consume it either as vendored copies (today) or
# as versioned packages (intermediate roadmap phase, docs/SDK_RELEASE_AND_DRIFT.md).
#
# This script:
#   1. Computes SHA-256 of the reference SDK sources.
#   2. Compares them against scripts/sdk-drift-manifest.txt (committed).
#   3. Fails if the SDK changed without a version bump in csproj/package.json (drift guard:
#      any contract-affecting change must ship as a new SemVer release).
#
# Usage: sh scripts/check-sdk-drift.sh [--update]
#   --update  rewrite the manifest with current checksums (use in the release PR only).

set -eu

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
MANIFEST="$ROOT_DIR/scripts/sdk-drift-manifest.txt"

DOTNET_SOURCES="sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs \
sdk/dotnet/NexoLaboral.Entitlements.Client/NexoLaboral.Entitlements.Client.csproj"

TS_SOURCES="sdk/typescript/entitlements-client.ts \
sdk/typescript/package.json"

# Files whose content defines the SDK contract surface. The version files are checked
# separately: a source change without a version change is drift.
CONTRACT_FILES="$DOTNET_SOURCES $TS_SOURCES"
VERSION_FILES="sdk/dotnet/NexoLaboral.Entitlements.Client/NexoLaboral.Entitlements.Client.csproj \
sdk/typescript/package.json"

compute_manifest() {
    for file in $CONTRACT_FILES; do
        # Normalize CRLF -> LF so checksums are identical on Windows checkouts and Linux CI.
        hash=$(tr -d '\r' < "$ROOT_DIR/$file" | sha256sum | cut -d' ' -f1)
        printf '%s  %s\n' "$hash" "$file"
    done
}

current_versions() {
    csproj_version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' \
        "$ROOT_DIR/sdk/dotnet/NexoLaboral.Entitlements.Client/NexoLaboral.Entitlements.Client.csproj" \
        | head -1)
    ts_version=$(sed -n 's/.*"version": "\(.*\)",/\1/p' "$ROOT_DIR/sdk/typescript/package.json" | head -1)
    printf '%s\n%s\n' "$csproj_version" "$ts_version"
}

if [ "${1:-}" = "--update" ]; then
    compute_manifest > "$MANIFEST"
    echo "Manifest updated: $MANIFEST"
    exit 0
fi

if [ ! -f "$MANIFEST" ]; then
    echo "ERROR: manifest not found at scripts/sdk-drift-manifest.txt." >&2
    echo "Run 'sh scripts/check-sdk-drift.sh --update' in the release PR and commit it." >&2
    exit 1
fi

# 1. Checksums must match the manifest. Both sides are normalized (CRLF -> LF) so a manifest
# checked out with CRLF on Windows compares equal to the LF output of compute_manifest.
# POSIX-safe: no process substitution (sh is dash on Ubuntu CI).
compute_manifest | tr -d '\r' > /tmp/sdk-drift-current.txt
tr -d '\r' < "$MANIFEST" > /tmp/sdk-drift-expected.txt
if ! diff -u /tmp/sdk-drift-expected.txt /tmp/sdk-drift-current.txt > /tmp/sdk-drift.diff 2>/dev/null; then
    echo "SDK drift detected: reference SDK sources changed without updating the manifest." >&2
    echo >&2
    cat /tmp/sdk-drift.diff >&2
    echo >&2
    echo "If this change is intentional, bump the SDK version (csproj <Version> and" >&2
    echo "package.json \"version\"), tag sdk-v<semver> and refresh the manifest with" >&2
    echo "'sh scripts/check-sdk-drift.sh --update' in the same PR." >&2
    exit 1
fi

# 2. Both SDKs must share the same version line (roadmap rule: same SemVer line).
versions=$(current_versions)
csproj_version=$(printf '%s\n' "$versions" | sed -n 1p)
ts_version=$(printf '%s\n' "$versions" | sed -n 2p)
if [ -z "$csproj_version" ] || [ -z "$ts_version" ]; then
    echo "ERROR: could not read SDK versions from csproj/package.json." >&2
    exit 1
fi
if [ "$csproj_version" != "$ts_version" ]; then
    echo "SDK version drift: .NET ($csproj_version) and TypeScript ($ts_version) differ." >&2
    echo "Both packages must stay on the same SemVer line (docs/SDK_RELEASE_AND_DRIFT.md)." >&2
    exit 1
fi

echo "SDK drift check OK (version $csproj_version, manifest up to date)."

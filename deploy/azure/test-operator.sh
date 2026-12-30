#!/bin/sh
# Local shell contract test. No real CLI, container, credentials or network.
# Run from the repository root.
set -eu

if [ "${1:-}" = "stub" ]; then
    SOURCE_ID=fixture
    BlobContainer=https://storage.invalid/catalogue
    dotnet() {
        [ "$1" = /app/Building8.ReferenceData.Cli.dll ] || exit 10
        printf '%s ' "$2" >> "$TMPDIR/calls"
        if [ "$2" = import ]; then
            if [ "$scenario" = correction ]; then
                [ "$5" = --supersedes ] && [ "$6" = "$SUPERSEDES" ] || exit 11
                [ "$7" = --reason ] && [ "$8" = "$CORRECTION_REASON" ] || exit 12
            fi
            [ "$scenario" != blocked ] || return 2
            if [ "$scenario" != changed ] && [ -n "$APPROVED_RELEASE" ]; then
                mkdir -p "$TMPDIR/catalogue/staging/$APPROVED_RELEASE"
                : > "$TMPDIR/catalogue/staging/$APPROVED_RELEASE/manifest.json"
            fi
        fi
    }
    . ./deploy/azure/operator.sh
    exit 0
fi

mkdir -p artifacts
output=$(mktemp -d artifacts/operator-test.XXXXXXXX)
hash=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef
check() {
    scenario=$1
    TMPDIR="$output/$scenario"
    APPROVED_RELEASE=$2
    EXPECTED_ETAG=$3
    SUPERSEDES=${6:-}
    CORRECTION_REASON=${7:-}
    export TMPDIR APPROVED_RELEASE EXPECTED_ETAG SUPERSEDES CORRECTION_REASON scenario
    mkdir "$TMPDIR"
    : > "$TMPDIR/calls"
    result=0
    sh "$0" stub > "$TMPDIR/log" 2>&1 || result=$?
    if [ "$result" != "$4" ] || [ "$(cat "$TMPDIR/calls")" != "$5" ]; then
        printf 'Failed %s with status %s. See %s\n' "$scenario" "$result" "$TMPDIR" >&2
        exit 1
    fi
    printf 'Passed %s\n' "$scenario"
}

check stage '' '' 0 'import '
check invalid-id '../escape' new 2 ''
check wildcard "$hash" '*' 2 ''
check empty-etag "$hash" '"0x"' 2 ''
check invalid-etag "$hash" '"0x8D1234, *"' 2 ''
check missing-approval '' '"0x8D1234"' 2 ''
check missing-predecessor "$hash" '"0x8D1234"' 2 '' '' 'Correct a label'
check invalid-predecessor "$hash" '"0x8D1234"' 2 '' 'xyz' 'Correct a label'
check blank-reason "$hash" '"0x8D1234"' 2 '' "$hash" '    '
check correction '' '' 0 'import ' "$hash" 'Correct a label'
check blocked "$hash" new 2 'import '
check changed "$hash" new 2 'import '
check bootstrap "$hash" new 0 'import validate promote blob-upload '
check update "$hash" '"0x8D1234"' 0 'blob-refresh import validate promote blob-upload '

#!/bin/sh
# Manual job. Each execution gets a new, disposable filesystem.
set -eu
umask 077

fail() {
    printf '%s\n' "$1" >&2
    exit 2
}

: "${SOURCE_ID:?Specify a reviewed source ID}"
approved=${APPROVED_RELEASE:-}
expected=${EXPECTED_ETAG:-}

if [ -n "$approved" ]; then
    : "${BlobContainer:?Specify the managed-identity container URL}"
    case "$approved" in *[!0-9a-f]*) fail 'Invalid release ID.' ;; esac
    [ "${#approved}" -eq 64 ] || fail 'Expected a SHA-256 release ID.'
    case "$expected" in
        new|'"0x'*'"') ;;
        *) fail 'Specify the quoted current.json ETag or new for an empty container.' ;;
    esac
elif [ -n "$expected" ]; then
    fail 'An ETag requires a reviewed release ID.'
fi

root=${TMPDIR:-/tmp}/catalogue
mkdir "$root"
catalogue_cli() {
    dotnet /app/Building8.ReferenceData.Cli.dll "$@" --root "$root"
}

if [ -n "$approved" ] && [ "$expected" != new ]; then
    catalogue_cli blob-refresh --container "$BlobContainer"
fi

set -- import --source "$SOURCE_ID"
if [ -n "${SUPERSEDES:-}" ] || [ -n "${CORRECTION_REASON:-}" ]; then
    set -- "$@" --supersedes "${SUPERSEDES:?Missing previous release ID}" --reason "${CORRECTION_REASON:?Missing correction reason}"
fi
catalogue_cli "$@"

# Default stage-only execution prints the quality report and exits. An approved
# execution re-extracts the source and requires the identical candidate digest.
if [ -z "$approved" ]; then
    exit 0
fi
[ -f "$root/staging/$approved/manifest.json" ] || fail 'The new candidate differs from the reviewed release.'
catalogue_cli validate --release "$approved"
catalogue_cli promote --release "$approved"
catalogue_cli blob-upload --container "$BlobContainer" --etag "$expected"

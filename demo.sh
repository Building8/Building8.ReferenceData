#!/bin/sh
set -eu
cd "$(dirname "$0")"
port=${REFERENCE_PORT-5080}
root=${REFERENCE_DEMO_ROOT-artifacts/demo}
case "$port" in ''|*[!0-9]*|??????*) echo 'Use a demo port from 1 through 65535.' >&2; exit 1 ;; esac
if [ "$port" -lt 1 ] || [ "$port" -gt 65535 ]; then echo 'Use a demo port from 1 through 65535.' >&2; exit 1; fi
case "$root" in
    /*) ;;
    *[![:space:]]*) root="$PWD/$root" ;;
    *) echo 'Specify a non-empty demo root.' >&2; exit 1 ;;
esac
if ! dotnet --list-sdks | grep -q '^10\.'; then
    echo 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 then reopen this terminal.' >&2
    exit 1
fi
for project in src/*/*/*.csproj samples/*/*.csproj tests/*/*.csproj; do
    if [ ! -f "$(dirname "$project")/obj/project.assets.json" ]; then
        echo 'First run. Restoring the locked packages from NuGet.'
        dotnet restore Building8.ReferenceData.slnx --locked-mode
        break
    fi
done
dotnet build Building8.ReferenceData.slnx --no-restore -c Release --verbosity quiet
dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build --no-launch-profile -- demo --root "$root" --fixtures "$PWD/tests/Fixtures"
url="http://127.0.0.1:$port"
echo "Synthetic data only. When the server is listening, open $url/v1/datasets"
echo "Try $url/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2"
echo "MCP endpoint $url/mcp"
echo 'Leave this terminal open. Press Ctrl+C to stop.'
exec dotnet run --project src/Hosting/Building8.ReferenceData.Host -c Release --no-build --no-launch-profile -- --sample --root "$root" --urls "$url"

#!/usr/bin/env bash
# Build a fresh generated application outside this repository, then check its
# real HTTP responses. A source-tree build alone would miss template substitution errors.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
workspace="$(mktemp -d)"
port="${TOOLSEMBLE_TEMPLATE_PORT:-5086}"
pid=""
cleanup() {
    if [[ -n "$pid" ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
    fi
    rm -rf "$workspace"
}
trap cleanup EXIT

dotnet new install "$root/templates/Toolsemble.Web" --force
dotnet new toolsemble-web -n BlankAcceptance -o "$workspace/application" \
    --frameworkSourceRoot "$root/src"
dotnet build "$workspace/application/BlankAcceptance.csproj" --configuration Release -m:1 -p:UseSharedCompilation=false
(
    cd "$workspace/application"
    exec dotnet bin/Release/net10.0/BlankAcceptance.dll --urls "http://127.0.0.1:$port"
) > "$workspace/host.log" 2>&1 &
pid="$!"

base="http://127.0.0.1:$port"
for attempt in $(seq 1 45); do
    if curl --fail --silent "$base/health" > "$workspace/health.json"; then
        break
    fi
    if ! kill -0 "$pid" 2>/dev/null; then
        cat "$workspace/host.log"
        exit 1
    fi
    sleep 1
done
grep -F '"status":"healthy"' "$workspace/health.json"
curl --fail --silent "$base/" | grep -F 'Your application is ready for configuration.'
curl --fail --silent "$base/tools" | grep -F 'No tools are currently available.'
curl --fail --silent "$base/articles" | grep -F 'No articles are currently available.'
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/articles/unknown")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/tool-host/registrations/internal/api/upstream")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/editor/content")" = 401
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/editor/media")" = 401
echo "Blank application template passed HTTP smoke checks."

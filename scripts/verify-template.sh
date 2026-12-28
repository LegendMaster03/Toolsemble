#!/usr/bin/env bash
# Build and publish outside the framework checkout; exercise the actual generated application.
# With "packages <feed>", install the versioned artifact and forbid source-project dependencies.
# All credentials and databases below are disposable test fixtures.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
workspace="$(mktemp -d)"
port="${TOOLSEMBLE_TEMPLATE_PORT:-5086}"
pid=""
stop_host() {
    if [[ -n "$pid" ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
        pid=""
    fi
}
cleanup() { stop_host; rm -rf "$workspace"; }
trap cleanup EXIT

mode="${1:-source}"
project="$workspace/application/BlankAcceptance.csproj"
case "$mode" in
    source)
        dotnet new install "$root/templates/Toolsemble.Web" --force
        dotnet new toolsemble-web -n BlankAcceptance -o "$workspace/application" \
            --frameworkSourceRoot "$root/src"
        dotnet restore "$project" -m:1
        ;;
    packages)
        # A fresh template cache, NuGet cache, and copied feed prevent success through a
        # previously installed template, local global packages, or project references.
        feed="$(realpath "${2:?Specify the directory containing the packed release}")"
        mkdir -p "$workspace/feed" "$workspace/cli" "$workspace/nuget"
        cp "$feed"/Toolsemble.*.nupkg "$workspace/feed/"
        export DOTNET_CLI_HOME="$workspace/cli"
        export NUGET_PACKAGES="$workspace/nuget"
        export NUGET_HTTP_CACHE_PATH="$workspace/http-cache"
        export NUGET_PLUGINS_CACHE_PATH="$workspace/plugin-cache"
        templates=("$workspace/feed"/Toolsemble.Templates.*.nupkg)
        test "${#templates[@]}" = 1
        dotnet new install "${templates[0]}" --force
        dotnet new toolsemble-web -n BlankAcceptance -o "$workspace/application"
        cat > "$workspace/NuGet.Config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="ToolsembleLocal" value="$workspace/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="ToolsembleLocal"><package pattern="Toolsemble.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF
        dotnet restore "$project" -m:1 --configfile "$workspace/NuGet.Config"
        # Prove every framework dependency is an actual package at the template's pinned version.
        python3 - "$workspace/application/obj/project.assets.json" "$project" <<'VERIFY'
import json, sys, xml.etree.ElementTree as ET
with open(sys.argv[1]) as stream:
    assets = json.load(stream)
root = ET.parse(sys.argv[2]).getroot()
version = root.findtext(".//ToolsembleVersion")
assert root.findtext(".//ToolsembleSourceRoot") == "packages"
libraries = assets["libraries"]
assert all(v["type"] != "project" for v in libraries.values()), "Source projects leaked into dependency graph"
for name in ("Core", "Content", "Content.Storage", "Identity", "Tools", "Tools.Hosting", "Tools.Storage"):
    key = f"Toolsemble.{name}/{version}"
    assert libraries.get(key, {}).get("type") == "package", f"Missing pinned package: {key}"
print("All seven required framework dependencies resolved exclusively from packages.")
VERIFY
        ;;
    *) echo "Usage: $0 [source|packages <feed>]" >&2; exit 2 ;;
esac
dotnet publish "$project" --configuration Release --no-restore \
    -m:1 -p:UseSharedCompilation=false --output "$workspace/published"
# All runtime operations use only the Release publish directory, not the project or source tree.

base="http://127.0.0.1:$port"
start_host() {
    (
        cd "$workspace/published"
        exec env ASPNETCORE_ENVIRONMENT=Development \
            SiteModes__example__DisplayName=Example \
            SiteHosting__Modes__example__CanonicalHost=127.0.0.1 \
            dotnet BlankAcceptance.dll --urls "$base"
    ) > "$workspace/host.log" 2>&1 &
    pid="$!"
    for attempt in $(seq 1 45); do
        if curl --fail --silent "$base/health" > "$workspace/health.json"; then return; fi
        if ! kill -0 "$pid" 2>/dev/null; then cat "$workspace/host.log"; exit 1; fi
        sleep 1
    done
    cat "$workspace/host.log"
    return 1
}
token() {
    python3 - "$1" <<'PY'
import sys
from html.parser import HTMLParser
class Form(HTMLParser):
    value = None
    def handle_starttag(self, tag, attrs):
        data = dict(attrs)
        if tag == "input" and data.get("name") == "__RequestVerificationToken":
            self.value = data.get("value")
parser = Form()
with open(sys.argv[1]) as html: parser.feed(html.read())
if not parser.value: raise SystemExit("Missing antiforgery token")
print(parser.value)
PY
}

# An unprovisioned installation has no accounts, content or Tools.
start_host
grep -F '"status":"healthy"' "$workspace/health.json"
curl --fail --silent "$base/css/site.css" > "$workspace/site.css"
test -s "$workspace/site.css"
curl --fail --silent "$base/" | grep -F 'Your application is ready for configuration.'
curl --fail --silent "$base/tools" | grep -F 'No tools are currently available.'
curl --fail --silent "$base/articles" | grep -F 'No articles are currently available.'
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/articles/unknown")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/tool-host/registrations/internal/api/upstream")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/account/register")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/editor/content")" = 302
stop_host

# Trusted shell provisioning is explicit, one-time and uses no preset password.
test_password="Aa1!$(python3 -c 'import secrets; print(secrets.token_hex(16))')"
(
    cd "$workspace/published"
    ASPNETCORE_ENVIRONMENT=Development \
      TOOLSEMBLE_OWNER_EMAIL=acceptance@example.invalid \
      TOOLSEMBLE_OWNER_DISPLAY_NAME=Acceptance \
      TOOLSEMBLE_OWNER_PASSWORD="$test_password" \
      dotnet BlankAcceptance.dll --initialize-owner
) > "$workspace/provision.log" 2>&1
grep -F 'Initial owner created.' "$workspace/provision.log"

start_host
curl --fail --silent --cookie-jar "$workspace/cookies" "$base/account/login" > "$workspace/login.html"
login_token="$(token "$workspace/login.html")"
test "$(curl --silent --output "$workspace/login-response" --write-out '%{http_code}' \
    --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" \
    --data-urlencode "__RequestVerificationToken=$login_token" \
    --data-urlencode "Email=acceptance@example.invalid" --data-urlencode "Password=$test_password" \
    --data-urlencode "ReturnUrl=/account" "$base/account/login")" = 302
curl --fail --silent --cookie "$workspace/cookies" "$base/account" | grep -F 'acceptance@example.invalid'
curl --fail --silent --cookie "$workspace/cookies" "$base/editor/content" | grep -F 'No editable content is available.'
curl --fail --silent --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" "$base/editor/content/new" > "$workspace/editor.html"
editor_token="$(token "$workspace/editor.html")"
test "$(curl --silent --output "$workspace/editor-response" --write-out '%{http_code}' \
    --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" \
    --data-urlencode "__RequestVerificationToken=$editor_token" \
    --data-urlencode "Document.SourceKey=Local" --data-urlencode "Document.Id=acceptance" \
    --data-urlencode "Document.Slug=acceptance" --data-urlencode "Document.IsListed=true" \
    --data-urlencode 'Document.MetadataJson={"title":"Acceptance article","summary":"Test content","linkText":"Read"}' \
    --data-urlencode "Document.TagsText=article" --data-urlencode "Document.VisibleModesSelection=forged-mode" \
    --data-urlencode "Document.BodyFormat=markdown" --data-urlencode "Document.Body=# Accepted" \
    "$base/editor/content/new")" = 302
curl --fail --silent "$base/articles/acceptance" | grep -F 'Acceptance article'
# Owner deletion remains blocked even with the correct password.
curl --fail --silent --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" \
    "$base/account/delete" > "$workspace/delete.html"
delete_token="$(token "$workspace/delete.html")"
test "$(curl --silent --output "$workspace/delete-response" --write-out '%{http_code}' \
    --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" \
    --data-urlencode "__RequestVerificationToken=$delete_token" \
    --data-urlencode "Password=$test_password" "$base/account/delete")" = 200
grep -F 'Owner accounts can not be deleted through the UI' "$workspace/delete-response"
curl --fail --silent --cookie "$workspace/cookies" "$base/account" | grep -F 'acceptance@example.invalid'
echo "Blank application, authenticated editor and publication passed HTTP smoke checks ($mode)."

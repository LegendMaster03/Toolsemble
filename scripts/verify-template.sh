#!/usr/bin/env bash
# Build outside the framework checkout and test the real generated application.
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

dotnet new install "$root/templates/Toolsemble.Web" --force
dotnet new toolsemble-web -n BlankAcceptance -o "$workspace/application" \
    --frameworkSourceRoot "$root/src"
dotnet build "$workspace/application/BlankAcceptance.csproj" --configuration Release -m:1 -p:UseSharedCompilation=false

base="http://127.0.0.1:$port"
start_host() {
    (
        cd "$workspace/application"
        exec env ASPNETCORE_ENVIRONMENT=Development \
            SiteModes__example__DisplayName=Example \
            SiteHosting__Modes__example__CanonicalHost=127.0.0.1 \
            dotnet bin/Release/net10.0/BlankAcceptance.dll --urls "$base"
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
    cd "$workspace/application"
    ASPNETCORE_ENVIRONMENT=Development \
      TOOLSEMBLE_OWNER_EMAIL=acceptance@example.invalid \
      TOOLSEMBLE_OWNER_DISPLAY_NAME=Acceptance \
      TOOLSEMBLE_OWNER_PASSWORD="$test_password" \
      dotnet bin/Release/net10.0/BlankAcceptance.dll --initialize-owner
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
echo "Blank application, authenticated editor and publication passed HTTP smoke checks."

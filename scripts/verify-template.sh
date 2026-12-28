#!/usr/bin/env bash
# Build and publish outside the framework checkout; exercise the actual generated application.
# With "packages <feed>", install the versioned artifact and forbid source-project dependencies.
# All credentials and databases below are disposable test fixtures.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
workspace="$(mktemp -d)"
port="${TOOLSEMBLE_TEMPLATE_PORT:-5086}"
tool_port="${TOOLSEMBLE_ACCEPTANCE_TOOL_PORT:-$((port + 1))}"
pid=""
tool_pid=""
stop_host() {
    if [[ -n "$pid" ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
        pid=""
    fi
}
cleanup() {
    stop_host
    if [[ -n "$tool_pid" ]]; then
        kill "$tool_pid" 2>/dev/null || true
        wait "$tool_pid" 2>/dev/null || true
    fi
    rm -rf "$workspace"
}
trap cleanup EXIT

mode="${1:-source}"
project="$workspace/application/BlankAcceptance.csproj"
case "$mode" in
    source)
        dotnet new install "$root/templates/Toolsemble.Web" --force
        dotnet new install "$root/templates/Toolsemble.Tool" --force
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
# Registering Identity alone must not discover privileged controller routes.
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/admin/accounts")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/development/tools")" = 404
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
test "$(curl --silent --cookie "$workspace/cookies" --output /dev/null --write-out '%{http_code}' "$base/admin/accounts")" = 404
test "$(curl --silent --cookie "$workspace/cookies" --output /dev/null --write-out '%{http_code}' "$base/development/tools")" = 404
curl --fail --silent --cookie "$workspace/cookies" "$base/editor/content" | grep -F 'No editable content is available.'
curl --fail --silent --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" "$base/editor/content/new" > "$workspace/editor.html"
grep -F 'metadata-standard-tab' "$workspace/editor.html"
grep -F 'data-visual-render-url="/editor/content/visual/render"' "$workspace/editor.html"
curl --fail --silent "$base/_content/Toolsemble.Content/js/content-metadata-editor.js" | grep -F 'data-meta-path'
curl --fail --silent "$base/_content/Toolsemble.Content/js/content-visual-editor.js" | grep -F 'renderGeneration'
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
# Generate an independent Tool and publish it without any host project references.
# Both registrations below are disposable fixtures; the real blank host remains empty.
dotnet new toolsemble-tool -n AcceptanceTool -o "$workspace/tool"
dotnet publish "$workspace/tool/AcceptanceTool.csproj" --configuration Release \
    -m:1 -p:UseSharedCompilation=false --output "$workspace/tool-published"
tool_base="http://127.0.0.1:$tool_port"
(
    cd "$workspace/tool-published"
    exec dotnet AcceptanceTool.dll --urls "$tool_base"
) > "$workspace/tool.log" 2>&1 &
tool_pid="$!"
for attempt in $(seq 1 45); do
    if curl --fail --silent "$tool_base/health" > "$workspace/tool-health.json"; then break; fi
    if ! kill -0 "$tool_pid" 2>/dev/null; then cat "$workspace/tool.log"; exit 1; fi
    sleep 1
done
grep -F '"status":"healthy"' "$workspace/tool-health.json"
curl --fail --silent "$tool_base/" | grep -F 'Your Tool is ready for development.'
python3 - "$workspace/published/Data/tool-registry.json" "$tool_base" <<'REGISTRY'
import datetime, json, pathlib, sys, uuid
destination = pathlib.Path(sys.argv[1])
now = datetime.datetime.now(datetime.timezone.utc).isoformat()
registrations = []
for slug, mode in (("acceptance-proxy", 1), ("acceptance-module", 0),
                   ("acceptance-broken", 0), ("acceptance-unconfigured", 0)):
    entry = dict(id=str(uuid.uuid4()), key=slug, kind=0, slug=slug,
        displayName=slug, integrationType=mode, upstreamBaseUrl=sys.argv[2],
        healthPath="/health", modes=["example"], delegationTargets=[],
        releaseAudience=2, allowAnonymous=True, enabled=True, createdAt=now, updatedAt=now)
    if mode == 0:
        entry.update(integrationContractVersion=2, frontendEntryPoint=(
            "/module/missing.js" if slug == "acceptance-broken" else
            None if slug == "acceptance-unconfigured" else "/module/entry.js"))
    registrations.append(entry)
destination.write_text(json.dumps(registrations))
REGISTRY
curl --fail --silent "$base/tools" | grep -F 'acceptance-proxy'
curl --fail --silent "$base/tools" | grep -F 'acceptance-module'
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/tools/acceptance-proxy")" = 307
curl --fail --silent "$base/tools/acceptance-proxy/" | grep -F 'Your Tool is ready for development.'
curl --fail --silent "$base/tools/acceptance-proxy/css/tool.css" > "$workspace/proxy.css"
test -s "$workspace/proxy.css"
curl --fail --silent "$base/tools/acceptance-proxy/health" | grep -F '"status":"healthy"'
curl --fail --silent "$base/tools/acceptance-module" > "$workspace/embedded.html"
grep -F 'data-tool-context-url="/tool-host/acceptance-module/context"' "$workspace/embedded.html"
grep -F 'data-tool-module-url="/tool-modules/acceptance-module/module/entry.js"' "$workspace/embedded.html"
grep -F '/_content/Toolsemble.Tools.Hosting/js/embedded-tool-loader.js' "$workspace/embedded.html"
grep -F '<html' "$workspace/embedded.html"
curl --fail --silent "$base/_content/Toolsemble.Tools.Hosting/js/embedded-tool-loader.js" | grep -F 'await import(moduleUrl.href)'
curl --fail --silent "$base/tools/acceptance-unconfigured" > "$workspace/unconfigured.html"
grep -F 'embedded module endpoint is not configured yet' "$workspace/unconfigured.html"
if grep -F 'embedded-tool-loader.js' "$workspace/unconfigured.html"; then exit 1; fi
curl --fail --silent "$base/tools/acceptance-broken" | grep -F 'tool-load-failure-template'
curl --fail --silent "$base/tool-modules/acceptance-module/module/entry.js" | grep -F 'Hosted mode:'
curl --fail --silent "$base/tool-host/acceptance-module/context" | grep -F '"siteMode":"example"'
curl --fail --silent "$base/tool-host/acceptance-module/api/upstream/health" | grep -F '"status":"healthy"'
curl --fail --silent --cookie "$workspace/cookies" "$base/tool-host/acceptance-module/api/upstream/health" | grep -F '"status":"healthy"'
echo "Independent Tool standalone, proxy and embedded gateway HTTP acceptance passed."
# A local headless browser optionally verifies actual module execution. CI's HTTP
# acceptance remains independent of the availability of a graphical browser.
if [[ "${TOOLSEMBLE_VERIFY_BROWSER:-0}" == 1 ]]; then
    browser="${TOOLSEMBLE_BROWSER_PATH:-$(command -v chromium || command -v google-chrome || true)}"
    test -n "$browser"
    browser_args=()
    # Dedicated headless shell supports single-process local testing on restricted
    # runners that do not expose the full desktop browser's IPC services.
    if [[ "${browser##*/}" == *headless-shell ]]; then
        browser_args+=(--no-zygote --single-process)
    fi
    TOOLSEMBLE_BROWSER_TEST_PASSWORD="$test_password" timeout 60s node "$root/scripts/verify-editor-browser.mjs" "$browser" "$base" "$workspace/editor-browser"
    for route in /tools/acceptance-proxy/ /tools/acceptance-module; do
        if ! timeout 45s "$browser" "${browser_args[@]}" --headless --no-sandbox --disable-dev-shm-usage --disable-gpu \
            --disable-background-networking --no-first-run --user-data-dir="$workspace/browser" \
            --virtual-time-budget=6000 --dump-dom "$base$route" \
            > "$workspace/browser.html" 2> "$workspace/browser.log"; then
            cat "$workspace/browser.log" >&2
            exit 1
        fi
        if ! grep -F 'Tool ready.' "$workspace/browser.html"; then
            cat "$workspace/browser.html" >&2
            exit 1
        fi
    done
    if ! timeout 45s "$browser" "${browser_args[@]}" --headless --no-sandbox --disable-dev-shm-usage --disable-gpu \
        --disable-background-networking --no-first-run --user-data-dir="$workspace/browser" \
        --virtual-time-budget=6000 --dump-dom "$base/tools/acceptance-broken" \
        > "$workspace/broken-browser.html" 2> "$workspace/broken-browser.log"; then
        cat "$workspace/broken-browser.log" >&2
        exit 1
    fi
    grep -F 'data-tool-load-failed=""' "$workspace/broken-browser.html"
    echo "Independent Tool browser module executed in both integration modes; failed embedded import recovered."
fi
echo "Blank application, authenticated editor and publication passed HTTP smoke checks ($mode)."
# With a separate compile of the generated app, explicitly opt in to the
# reusable registration controller. Nothing from this fixture is packaged.
stop_host
cp "$root/scripts/fixtures/DevelopmentToolsAcceptance.cs" "$workspace/application/Controllers/"
python3 - "$workspace/application/Program.cs" <<'FIXTURE'
from pathlib import Path
import sys
path = Path(sys.argv[1])
source = path.read_text()
anchor = "var app = builder.Build();"
assert anchor in source
path.write_text(source.replace(anchor,
    "Toolsemble.Acceptance.DevelopmentToolsAcceptance.AddTrustedLoopbackFixture(builder.Services);\n" + anchor))
FIXTURE
dotnet publish "$project" --configuration Release --no-restore \
    -m:1 -p:UseSharedCompilation=false --output "$workspace/published"
start_host
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/development/tools/new")" = 302
curl --fail --silent --cookie "$workspace/cookies" --cookie-jar "$workspace/cookies" "$base/development/tools/new" > "$workspace/registration.html"
grep -F 'Register capability' "$workspace/registration.html"
grep -F 'tool-registration-editor.js' "$workspace/registration.html"
curl --fail --silent "$base/_content/Toolsemble.Tools.Hosting/js/tool-registration-editor.js" | grep -F 'kind.dataset.serviceValue'
registration_token="$(token "$workspace/registration.html")"
# A real Dev submission still needs a valid antiforgery token.
test "$(curl --silent --cookie "$workspace/cookies" --output /dev/null --write-out '%{http_code}' --data 'Key=forged' "$base/development/tools/save")" = 400
registration_form=(--data-urlencode "__RequestVerificationToken=$registration_token"
    --data-urlencode 'Key=acceptance-registration' --data-urlencode 'Slug=acceptance-registration'
    --data-urlencode 'DisplayName=Registered via portable UI' --data-urlencode 'Kind=0'
    --data-urlencode 'IntegrationType=0' --data-urlencode 'IntegrationContractVersion=2'
    --data-urlencode 'Modes=example' --data-urlencode 'ReleaseAudience=2'
    --data-urlencode 'AllowAnonymous=true' --data-urlencode 'Enabled=false')
test "$(curl --silent --cookie "$workspace/cookies" --output "$workspace/registration-response" --write-out '%{http_code}' "${registration_form[@]}" "$base/development/tools/save")" = 302
curl --fail --silent --cookie "$workspace/cookies" "$base/development/tools" | grep -F 'Registered via portable UI'
registration_id="$(python3 - "$workspace/published/Data/tool-registry.json" <<'FIND'
import json, sys
rows = json.load(open(sys.argv[1]))
item = next(x for x in rows if x["key"] == "acceptance-registration")
assert item["enabled"] is False
assert item["modes"] == ["example"]
print(item["id"])
FIND
)"
curl --fail --silent --cookie "$workspace/cookies" "$base/development/tools/$registration_id" | grep -F 'acceptance-registration'
test "$(curl --silent --cookie "$workspace/cookies" --output /dev/null --write-out '%{http_code}' --data-urlencode "__RequestVerificationToken=$registration_token" "$base/development/tools/$registration_id/delete")" = 302
test "$(curl --silent --cookie "$workspace/cookies" --output /dev/null --write-out '%{http_code}' "$base/development/tools/$registration_id")" = 404
echo "Explicitly opted-in trusted registration administration created and removed a disposable Tool."
# The standalone Tool opts into the portable Tools package, not Hosting.
# No credentials or host endpoint implementations are installed by default.
kill "$tool_pid" 2>/dev/null || true
wait "$tool_pid" 2>/dev/null || true
tool_pid=""
cp "$root/scripts/fixtures/AuthenticatedToolAcceptance.cs" "$workspace/tool/Controllers/"
python3 - "$workspace/tool/AcceptanceTool.csproj" "$workspace/tool/Program.cs" "$mode" "$root" "$project" <<'TOOLFIXTURE'
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
project = Path(sys.argv[1])
source = Path(sys.argv[2])
mode, root, host_project = sys.argv[3:]
if mode == "packages":
    version = ET.parse(host_project).findtext(".//ToolsembleVersion")
    assert version
    reference = f'<PackageReference Include="Toolsemble.Tools" Version="{version}" />'
else:
    reference = f'<ProjectReference Include="{root}/src/Toolsemble.Tools/Toolsemble.Tools.csproj" />'
project.write_text(project.read_text().replace("</Project>", f"  <ItemGroup>{reference}</ItemGroup>\n</Project>"))
program = source.read_text()
anchor = "var app = builder.Build();"
assert anchor in program
source.write_text(program.replace(anchor,
    'Toolsemble.Acceptance.AuthenticatedToolAcceptance.Install(builder.Services, builder.Configuration["Acceptance:HostOrigin"]!);\n' + anchor))
TOOLFIXTURE
if [[ "$mode" == packages ]]; then
    dotnet restore "$workspace/tool/AcceptanceTool.csproj" --configfile "$workspace/NuGet.Config" -m:1
else
    dotnet restore "$workspace/tool/AcceptanceTool.csproj" -m:1
fi
python3 - "$workspace/tool/obj/project.assets.json" <<'CLIENTDEPS'
import json, sys
libraries = json.load(open(sys.argv[1]))["libraries"]
assert any(name.startswith("Toolsemble.Tools/") for name in libraries)
assert all(not name.startswith("Toolsemble.Tools.Hosting/") for name in libraries)
print("Independent authentication client does not depend on hosting controllers.")
CLIENTDEPS
dotnet publish "$workspace/tool/AcceptanceTool.csproj" --configuration Release --no-restore \
    -m:1 -p:UseSharedCompilation=false --output "$workspace/tool-published"
(
    cd "$workspace/tool-published"
    exec env Acceptance__HostOrigin="$base/" dotnet AcceptanceTool.dll --urls "$tool_base"
) > "$workspace/tool.log" 2>&1 &
tool_pid="$!"
for attempt in $(seq 1 45); do
    if curl --fail --silent "$tool_base/health" > "$workspace/tool-health.json"; then break; fi
    if ! kill -0 "$tool_pid" 2>/dev/null; then cat "$workspace/tool.log"; exit 1; fi
    sleep 1
done
grep -F '"status":"healthy"' "$workspace/tool-health.json"
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$tool_base/authenticated-identity")" = 401
test "$(curl --silent --output /dev/null --write-out '%{http_code}' \
    --header 'X-Toolsemble-Tool-Auth-Ticket: forged' \
    --header 'X-Toolsemble-Tool-Auth-Introspection-Path: /tool-host/acceptance-module/api/introspect' \
    "$tool_base/authenticated-identity")" = 401
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$tool_base/tool-host/acceptance-module/api/introspect")" = 404
test "$(curl --silent --output /dev/null --write-out '%{http_code}' "$base/tool-host/acceptance-module/api/upstream/authenticated-identity")" = 401
curl --fail --silent --cookie "$workspace/cookies" "$base/tool-host/acceptance-module/api/upstream/authenticated-identity" > "$workspace/authenticated-tool.json"
python3 - "$workspace/authenticated-tool.json" <<'CLIENTCONTEXT'
import json, sys, uuid
context = json.load(open(sys.argv[1]))
assert context["toolKey"] == "acceptance-module"
assert context["siteMode"] == "example"
assert uuid.UUID(context["userId"]).int != 0
print("Actual host-issued ticket redeemed once by the independent authenticated Tool.")
CLIENTCONTEXT

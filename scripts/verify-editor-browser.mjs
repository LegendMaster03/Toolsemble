// Exercise the generated application's actual authenticated editor in a disposable
// headless browser. The caller owns the temporary host, account and profile.
import { spawn } from "node:child_process";

const [browser, base, profile] = process.argv.slice(2);
const password = process.env.TOOLSEMBLE_BROWSER_TEST_PASSWORD;
if (!browser || !base || !profile || !password) throw new Error("Missing acceptance test configuration.");

const args = [
  "--headless", "--no-sandbox", "--disable-dev-shm-usage", "--disable-gpu",
  "--disable-background-networking", "--no-first-run", "--remote-debugging-port=0",
  "--remote-debugging-address=127.0.0.1", `--user-data-dir=${profile}`, "about:blank"
];
if (browser.endsWith("headless-shell")) args.unshift("--no-zygote", "--single-process");
const child = spawn(browser, args, { stdio: ["ignore", "ignore", "pipe"] });
let stderr = "";
let connection;
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));

async function waitFor(check, description, timeout = 15000) {
  const deadline = Date.now() + timeout;
  while (Date.now() < deadline) {
    try {
      const result = await check();
      if (result) return result;
    } catch { /* A navigation may temporarily destroy its execution context. */ }
    await delay(100);
  }
  throw new Error(`Timed out: ${description}`);
}

child.stderr.on("data", chunk => { stderr = (stderr + chunk.toString()).slice(-8000); });

try {
  const port = await waitFor(() => stderr.match(/DevTools listening on ws:\/\/127\.0\.0\.1:(\d+)/)?.[1], "headless browser startup");
  const page = await waitFor(async () => {
    const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    return pages.find(entry => entry.type === "page");
  }, "browser test page");
  connection = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    connection.addEventListener("open", resolve, { once: true });
    connection.addEventListener("error", reject, { once: true });
  });

  let index = 0;
  const requests = new Map();
  connection.addEventListener("message", event => {
    const message = JSON.parse(event.data);
    const request = requests.get(message.id);
    if (!request) return;
    requests.delete(message.id);
    if (message.error) request.reject(new Error(message.error.message));
    else request.resolve(message.result);
  });
  function send(method, params = {}) {
    return new Promise((resolve, reject) => {
      const id = ++index;
      const timer = setTimeout(() => { requests.delete(id); reject(new Error(`Timed out: ${method}`)); }, 10000);
      requests.set(id, {
        resolve: result => { clearTimeout(timer); resolve(result); },
        reject: error => { clearTimeout(timer); reject(error); }
      });
      connection.send(JSON.stringify({ id, method, params }));
    });
  }
  async function evaluate(expression) {
    const result = await send("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
    if (result.exceptionDetails) throw new Error("Browser-side acceptance assertion failed.");
    return result.result.value;
  }
  async function assert(expression, description) {
    if (!await evaluate(expression)) throw new Error(description);
  }
  async function navigate(path, selector) {
    await send("Page.navigate", { url: base + path });
    await waitFor(() => evaluate(`location.pathname === ${JSON.stringify(path)} && !!document.querySelector(${JSON.stringify(selector)})`), path);
  }

  await send("Page.enable");
  await navigate("/account/login", "#Email");
  await evaluate(`document.querySelector("#Email").value = "acceptance@example.invalid";
    document.querySelector("#Password").value = ${JSON.stringify(password)};
    document.querySelector("form").requestSubmit(); true`);
  await waitFor(() => evaluate('location.pathname !== "/account/login" && document.readyState === "complete"'), "authenticated owner");
  await navigate("/editor/content/new", "#metadata-standard-tab");
  await waitFor(() => evaluate('!document.querySelector("#metadata-standard-editor").hidden'), "shared metadata script initialization");

  // Source becomes the single serialized field. Unrepresented fields survive a Standard edit.
  await evaluate(`document.querySelector("#metadata-source-tab").click();
    document.querySelector("#Document_MetadataJson").value = JSON.stringify({ title: "Original", summary: "Summary", linkText: "Read", future: { keep: 7 } });
    document.querySelector("#metadata-standard-tab").click();
    document.querySelector('[data-meta-path="title"]').value = "Edited";
    document.querySelector("#metadata-source-tab").click(); true`);
  await assert(`(() => { const data = JSON.parse(document.querySelector("#Document_MetadataJson").value);
    return data.title === "Edited" && data.future.keep === 7; })()`, "Metadata editing lost an unknown source field.");

  // The renderer is the actual authenticated, antiforgery-protected server route.
  const markdown = '# Editor acceptance\n\n{{content-collection context="article"}}\n\n';
  await evaluate(`document.querySelector("#Document_Body").value = ${JSON.stringify(markdown)};
    document.querySelector("#content-visual-tab").click(); true`);
  await waitFor(() => evaluate('!document.querySelector("#content-visual-editor").hidden && !!document.querySelector("#content-visual-surface h1")'), "authorized visual rendering");
  await assert('!!document.querySelector("#content-visual-surface .content-visual-directive")', "Directive was not protected during rendering.");
  await evaluate('document.querySelector("#content-source-tab").click(); true');
  await assert(`document.querySelector("#Document_Body").value === ${JSON.stringify(markdown)}`, "Unchanged visual preview modified Markdown source.");
  await evaluate('document.querySelector("#content-visual-tab").click(); true');
  await waitFor(() => evaluate('!document.querySelector("#content-visual-editor").hidden'), "second visual rendering");
  await evaluate(`(() => { const surface = document.querySelector("#content-visual-surface");
    const p = document.createElement("p"); p.textContent = "Visual edit"; surface.appendChild(p);
    surface.dispatchEvent(new Event("input", { bubbles: true }));
    document.querySelector("#content-source-tab").click(); return true; })()`);
  await assert('document.querySelector("#Document_Body").value.includes("Visual edit") && document.querySelector("#Document_Body").value.includes("{{content-collection")', "Visual edit lost its content or directive.");
  console.log("Authenticated browser metadata and visual Markdown acceptance passed.");
} finally {
  connection?.close();
  child.kill();
}

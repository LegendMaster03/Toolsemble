// Both integration options share a single entry point. A standalone Tool uses
// its relative health route; an embedded Tool receives its mode-specific context
// and forwards backend requests through the host's same-origin gateway.
// This public readiness display is not an authentication or authorization check.
const root = document.getElementById("tool-root");
if (!root) throw new Error("Missing Tool root.");

const contextUrl = root.dataset.toolContextUrl;
const status = document.createElement("p");
status.setAttribute("role", "status");
status.textContent = "Checking Tool availability…";
root.append(status);

try {
    let healthUrl = new URL("../health", import.meta.url);
    if (contextUrl) {
        const response = await fetch(contextUrl, { credentials: "same-origin", cache: "no-store", redirect: "error" });
        if (!response.ok) throw new Error("Host context unavailable.");
        const context = await response.json();
        // The application's own health route contains no private information.
        healthUrl = new URL(context.apiBaseUrl + "/upstream/health", window.location.origin);
        if (healthUrl.origin !== window.location.origin) throw new Error("Invalid Tool gateway.");
        const mode = document.createElement("p");
        mode.textContent = "Hosted mode: " + context.siteMode;
        root.append(mode);
    }
    const response = await fetch(healthUrl, { credentials: "same-origin", cache: "no-store", redirect: "error" });
    if (!response.ok || (await response.json()).status !== "healthy") throw new Error("Tool health check failed.");
    status.textContent = "Tool ready.";
} catch (error) {
    status.textContent = "Tool unavailable.";
    console.error("Tool bootstrap failed.", error);
}

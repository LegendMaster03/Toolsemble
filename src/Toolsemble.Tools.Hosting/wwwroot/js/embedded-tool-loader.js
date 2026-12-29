// The host owns the loading/failure shell; the Tool owns all application DOM.
// Module imports are restricted to the current Tool's same-origin asset route.
const root = document.getElementById("tool-root");
const status = document.getElementById("tool-load-status");
const failure = document.getElementById("tool-load-failure-template");

if (root?.dataset.toolModuleUrl) {
    try {
        const moduleUrl = new URL(root.dataset.toolModuleUrl, window.location.origin);
        const prefix = "/tool-modules/" + root.dataset.toolSlug + "/";
        if (moduleUrl.origin !== window.location.origin || !moduleUrl.pathname.startsWith(prefix))
            throw new Error("Invalid hosted Tool module route.");
        await import(moduleUrl.href);
        // Some Tools replace the loading shell as part of their first render.
        if (status?.isConnected) status.remove();
    } catch (error) {
        console.error("Hosted tool module failed to load.", error);
        // A partially initialized module must not obscure a useful failure state.
        const activeRoot = document.getElementById("tool-root");
        if (activeRoot) {
            activeRoot.replaceChildren(failure.content.cloneNode(true));
            activeRoot.setAttribute("data-tool-load-failed", "");
        }
    }
}

// Form visibility mirrors the shared server validation but never authorizes
// or mutates a registration independently of the protected POST endpoint.
(() => {
    const kind = document.getElementById("tool-kind");
    const audience = document.getElementById("tool-release-audience");
    const anonymous = document.getElementById("tool-allow-anonymous");
    if (!kind || !audience) return;
    const setHidden = (element, hidden) => {
        element.hidden = hidden;
        element.classList.toggle("d-none", hidden);
    };
    const update = () => {
        const service = kind.value === kind.dataset.serviceValue;
        document.querySelectorAll(".application-field").forEach(element => setHidden(element, service));
        document.querySelectorAll(".service-field").forEach(element => setHidden(element, !service));
        if (anonymous) {
            const publicApplication = !service && audience.value === audience.dataset.publicValue;
            anonymous.disabled = !publicApplication;
            if (!publicApplication) anonymous.checked = false;
        }
    };
    kind.addEventListener("change", update);
    audience.addEventListener("change", update);
    update();
})();

const spotlights = new WeakMap();

export async function copyText(text) {
    try {
        if (!globalThis.isSecureContext || !navigator.clipboard?.writeText) return false;
        await navigator.clipboard.writeText(text ?? "");
        return true;
    } catch {
        return false;
    }
}

export function attachSpotlight(element) {
    if (!element || spotlights.has(element)) return;
    const move = event => {
        const bounds = element.getBoundingClientRect();
        element.style.setProperty("--mouse-x", `${event.clientX - bounds.left}px`);
        element.style.setProperty("--mouse-y", `${event.clientY - bounds.top}px`);
    };
    element.addEventListener("pointermove", move);
    spotlights.set(element, move);
}

export function detachSpotlight(element) {
    const move = element && spotlights.get(element);
    if (!move) return;
    element.removeEventListener("pointermove", move);
    element.style.removeProperty("--mouse-x");
    element.style.removeProperty("--mouse-y");
    spotlights.delete(element);
}

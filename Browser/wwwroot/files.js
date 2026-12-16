// Keep selected File objects local, passing small chunks to the WASM filesystem.
globalThis.wattFiles = (() => {
    const files = new Map();
    let nextId = 0;
    function register(list) {
        return JSON.stringify(Array.from(list, file => {
            const id = ++nextId;
            files.set(id, file);
            return { id, name: file.name, size: file.size };
        }));
    }
    function pick(accept, multiple) {
        return new Promise(resolve => {
            const input = document.createElement("input");
            input.type = "file";
            input.multiple = multiple;
            input.accept = accept;
            input.hidden = true;
            document.body.append(input);
            function finish(result) {
                input.remove();
                resolve(result);
            }
            input.onchange = () => finish(register(input.files));
            input.oncancel = () => finish("[]");
            input.click();
        });
    }
    function listen(onDrop) {
        document.documentElement.dataset.studio = "ready";
        const isFile = event => event.dataTransfer?.types.includes("Files");
        document.addEventListener("dragover", event => {
            if (isFile(event)) { event.preventDefault(); event.dataTransfer.dropEffect = "copy"; }
        }, true);
        document.addEventListener("drop", event => {
            if (!isFile(event)) return;
            event.preventDefault();
            event.stopPropagation();
            onDrop(register(event.dataTransfer.files));
        }, true);
    }
    async function read(id, start, count) {
        const bytes = await files.get(id).slice(start, start + count).arrayBuffer();
        return { bytes: new Uint8Array(bytes) };
    }
    function download(name, bytes) {
        const type = name.endsWith(".pdf") ? "application/pdf" : name.endsWith(".html") ? "text/html;charset=utf-8" : "application/octet-stream";
        const url = URL.createObjectURL(new Blob([bytes], {type}));
        const link = document.createElement("a");
        link.href = url;
        link.download = name;
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60000);
    }
    function openUrl(url) {
        if (new URL(url).protocol === "https:") window.open(url, "_blank", "noopener,noreferrer");
    }
    // Blocked site storage should never prevent opening the app or editing colors.
    const colorKey = "watt-studio.sensor-colors.v1";
    function loadColors() {
        try { return localStorage.getItem(colorKey) ?? ""; } catch { return ""; }
    }
    function saveColors(json) {
        try { localStorage.setItem(colorKey, json); } catch { /* Keep this session's colors. */ }
    }
    return { pick, listen, read, release: id => files.delete(id), download, openUrl, loadColors, saveColors };
})();

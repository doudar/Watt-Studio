// The Pages and offline builds carry the runtime in the document. Keep
// the normal dotnet publish layout working for local development too.
async function unpack(bundle, update) {
    const entries = Object.entries(JSON.parse(bundle.textContent));
    bundle.remove();
    const urls = new Map();
    let completed = 0;
    await Promise.all(entries.map(async ([name, encoded]) => {
        const bytes = atob(encoded);
        const compressed = new Uint8Array(bytes.length);
        for (let i = 0; i < bytes.length; i++) compressed[i] = bytes.charCodeAt(i);
        const stream = new Blob([compressed]).stream().pipeThrough(new DecompressionStream("gzip"));
        const type = name.endsWith(".js") ? "text/javascript" :
            name.endsWith(".wasm") ? "application/wasm" : "application/octet-stream";
        const file = await new Response(stream, {headers: {"Content-Type": type}}).blob();
        urls.set(name, URL.createObjectURL(file));
        // Emscripten asks for the unversioned native image during initialization.
        if (name.startsWith("dotnet.native.") && name.endsWith(".wasm"))
            urls.set("dotnet.native.wasm", urls.get(name));
        update("Preparing the studio…", ++completed, entries.length);
    }));
    return path => {
        const name = path.split("/").pop();
        if (!urls.has(name)) throw new Error("Missing embedded file " + path);
        return urls.get(name);
    };
}

export async function start(update) {
    const [{ dotnet }] = await Promise.all([
        import("./_framework/dotnet.js"), import("./files.js"), import("./bluetooth.js")
    ]);
    if (!dotnet || !globalThis.wattFiles || !globalThis.wattBle)
        throw new Error("Incomplete application scripts");

    const bundle = document.querySelector("#watt-bundle");
    if (bundle) {
        const asset = await unpack(bundle, update);
        globalThis.wattAsset = asset;
        dotnet.withModuleConfig({locateFile: asset});
        dotnet.withResourceLoader((_type, name) => asset(name));
    }
    const runtime = await dotnet.withModuleConfig({
        onDownloadResourceProgress(loaded, total) {
            update(`Loading analysis tools… ${loaded} of ${total}`, loaded, total);
        }
    }).create();
    update("Opening the studio…");
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
}

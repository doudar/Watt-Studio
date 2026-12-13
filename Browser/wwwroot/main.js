// All URLs stay relative so this also works under /Watt-Studio/ on Pages.
export async function start(update) {
    const [{ dotnet }] = await Promise.all([
        import("./_framework/dotnet.js"), import("./files.js"), import("./bluetooth.js")
    ]);
    if (!dotnet || !globalThis.wattFiles || !globalThis.wattBle)
        throw new Error("Incomplete application scripts");

    const runtime = await dotnet.withModuleConfig({
        onDownloadResourceProgress(loaded, total) {
            update(`Loading analysis tools… ${loaded} of ${total}`, loaded, total);
        }
    }).create();
    update("Opening the studio…");
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
}

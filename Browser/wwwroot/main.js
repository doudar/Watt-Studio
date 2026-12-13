// All URLs stay relative so this also works under /Watt-Studio/ on Pages.
try {
    const { dotnet } = await import("./_framework/dotnet.js");
    const runtime = await dotnet.withDiagnosticTracing(false).create();
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
} catch (error) {
    console.error("Watt-Studio startup failed", error);
    document.querySelector("#load-error").hidden = false;
}

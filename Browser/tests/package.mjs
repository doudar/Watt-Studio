// Turn a trimmed dotnet publish into one HTML file for Pages and offline use.
import { build } from "esbuild";
import { mkdir, readFile, readdir, writeFile } from "node:fs/promises";
import { join, resolve } from "node:path";
import { gzipSync } from "node:zlib";

const [source, dest, revision = "local"] = process.argv.slice(2);
if (!/^[a-zA-Z0-9-]+$/.test(revision)) throw new Error("Invalid build ID");
const root = resolve(source);
const read = name => readFile(join(root, name), "utf8");
const template = await read("index.html");
const entry = /<script type="module">([\s\S]*?)<\/script>/;
const { outputFiles } = await build({
    stdin: { contents: template.match(entry)[1], resolveDir: root },
    bundle: true, format: "esm", platform: "browser", write: false,
    external: ["module", "process", "url", "fs", "path", "crypto", "perf_hooks"],
    legalComments: "inline"
});

const assets = {};
for (const name of (await readdir(join(root, "_framework"))).sort()) {
    if (name === "dotnet.js" || name.endsWith(".map")) continue;
    const bytes = await readFile(join(root, "_framework", name));
    if (!bytes.length) throw new Error("Empty runtime file " + name);
    assets[name] = gzipSync(bytes, {level: 9}).toString("base64");
}
const logo = (await readFile(join(root, "Brand.png"))).toString("base64");
const style = await read("app.css");
const notices = [await read("LICENSE.txt")];
for (const name of (await readdir(join(root, "Notices"))).sort())
    notices.push(name + "\n" + await read("Notices/" + name));
const html = template
    .replace('name="watt-build" content="local"', `name="watt-build" content="${revision}"`)
    .replaceAll("./Brand.png", "data:image/png;base64," + logo)
    .replace('<link rel="stylesheet" href="./app.css">', () => `<style>${style}</style>`)
    // Modules defer until parsing completes. Parse the loader first so a
    // truncated data block can still report the error.
    .replace(entry, () => `<script type="module">${outputFiles[0].text}</script>
  <script type="text/plain" id="licenses">${notices.join("\n\n").replaceAll("</script", "<\\/script")}</script>
  <script id="watt-bundle" type="application/json">${JSON.stringify(assets)}</script>`);

await mkdir(dest, {recursive: true});
await writeFile(join(dest, "index.html"), html);
console.log("Packaged", Object.keys(assets).length, "runtime files into", Buffer.byteLength(html), "bytes.");

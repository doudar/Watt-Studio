// Run the actual published site from a project subpath, just like GitHub Pages.
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, resolve, sep } from "node:path";

export async function host(root) {
    const base = "/Watt-Studio/";
    root = resolve(root);
    const types = { ".html":"text/html", ".js":"text/javascript", ".mjs":"text/javascript",
        ".css":"text/css", ".json":"application/json", ".wasm":"application/wasm", ".png":"image/png" };
    const server = createServer(async (req, res) => {
        try {
            const url = new URL(req.url, "http://localhost");
            if (!url.pathname.startsWith(base)) throw Error();
            const file = resolve(root, decodeURIComponent(url.pathname.slice(base.length)) || "index.html");
            if (!file.startsWith(root + sep)) throw Error();
            const data = await readFile(file);
            res.setHeader("Content-Type", types[extname(file)] ?? "application/octet-stream");
            res.end(data);
        } catch { res.writeHead(404).end(); }
    });
    await new Promise((done, fail) => server.once("error", fail).listen(0, "127.0.0.1", done));
    return { url: "http://127.0.0.1:" + server.address().port + base, close: () => server.close() };
}

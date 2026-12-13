import assert from "node:assert/strict";
import { chromium } from "playwright-core";
import { readFile, mkdir } from "node:fs/promises";
import { host } from "./host.mjs";

// Use real Chrome on the published, trimmed browser build. Avalonia paints
// controls on a canvas, so position the clicks at a fixed logical viewport.
const target = process.argv[2] || "artifacts/web/wwwroot";
const site = target.startsWith("https://") ? null : await host(target);
const browser = await chromium.launch({channel: "chrome", headless: true});
const page = await browser.newPage({viewport: {width:1280,height:820}, acceptDownloads:true});
const errors = [];
page.on("pageerror", err => errors.push(err.message));
page.on("response", response => {
    if (response.status() >= 400) errors.push(response.status() + " " + response.url());
});
page.on("console", event => {
    if (event.type() === "error") console.error(event.text());
});
async function click(x, y) {
    await page.mouse.click(x, y);
    await page.waitForTimeout(500);
}
async function exportCsv() {
    const [download] = await Promise.all([page.waitForEvent("download", {timeout: 15000}), click(1050, 70)]);
    assert.match(download.suggestedFilename(), /comparison\.csv$/);
    return (await readFile(await download.path(), "utf8")).trim().split(/\r?\n/);
}
try {
    await page.goto(site?.url ?? target, { waitUntil: "domcontentloaded", timeout: 60000 });
    if (process.argv[3]) {
        const base = await page.evaluate(() => document.querySelector("base")?.getAttribute("href"));
        assert.equal(base, "./" + process.argv[3] + "/",
            "Pages is not serving this build yet");
    }
    await page.waitForFunction(() => {
        const canvas = document.querySelector("canvas");
        return !document.querySelector("#load-error").hidden ||
            (document.documentElement.dataset.studio === "ready" && canvas?.width > 1 &&
             canvas.height > 1 && document.querySelector(".avalonia-splash").classList.contains("splash-close"));
    }, null, { timeout: 90000 });
    assert.equal(await page.locator("#load-error").isVisible(), false, await page.locator("#reason").textContent());
    await page.locator(".avalonia-splash").waitFor({state:"hidden"});
    await click(848, 622); // Explore demo
    const demo = await exportCsv();
    assert.equal(demo.length, 722);
    assert.match(demo[0], /Pedals Power.*Trainer Power.*Crank Power/);

    await click(33, 18); // Home
    const [picker] = await Promise.all([page.waitForEvent("filechooser"), click(300, 440)]);
    await picker.setFiles({
        name:"Lab ride.csv", mimeType:"text/csv",
        buffer: Buffer.from('UTC,Seconds,"Test pedals"\n2026-01-01T10:00:00Z,0,271\n2026-01-01T10:00:01Z,1,283\n')
    });
    await page.waitForTimeout(1000);
    const imported = await exportCsv();
    assert.equal(imported.length, 3);
    assert.match(imported[0], /Test pedals/);
    assert.match(imported[2], /,283$/);
    assert.deepEqual(errors, []);
    console.log("Browser loaded at /Watt-Studio/. Demo, file import and CSV downloads passed.");
} catch (error) {
    console.error(errors);
    await mkdir("artifacts/tests", {recursive: true});
    await page.screenshot({path:"artifacts/tests/browser-failure.png"});
    throw error;
} finally {
    await browser.close();
    site?.close();
}

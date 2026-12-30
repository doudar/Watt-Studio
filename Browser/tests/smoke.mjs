import assert from "node:assert/strict";
import { chromium } from "playwright-core";
import { ZipFile } from "playwright-core/lib/utils";
import { readFile, mkdir } from "node:fs/promises";
import { fileURLToPath, pathToFileURL } from "node:url";
import { host } from "./host.mjs";

// Use real Chrome on the published, trimmed browser build. Avalonia paints
// controls on a canvas, so position the clicks at a fixed logical viewport.
const target = process.argv[2] || "artifacts/web/wwwroot";
const offline = !target.startsWith("https://") && target.endsWith(".html");
const site = offline || target.startsWith("https://") ? null : await host(target);
const url = offline ? pathToFileURL(target).href : (site?.url ?? target);
const browser = await chromium.launch({channel: "chrome", headless: true});
const page = await browser.newPage({viewport: {width:1280,height:820}, acceptDownloads:true});
const errors = [];
if (offline) await page.context().setOffline(true);
page.on("request", request => {
    if (process.argv[3] && !request.isNavigationRequest() && /^(https?|file):/.test(request.url()))
        errors.push("Unexpected external dependency " + request.url());
});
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
async function reportDownload(x, name) {
    const [file] = await Promise.all([page.waitForEvent("download", {timeout: 20000}), click(x, 80)]);
    assert.equal(file.suggestedFilename(), "Watt-Studio " + name);
    return readFile(await file.path());
}
// BrowserShell restores focus to Import files on return to the landing page.
// Activate the focused button with a real keypress so the picker gets a user gesture.
async function importFromHome(file) {
    const [picker] = await Promise.all([page.waitForEvent("filechooser"), page.keyboard.press("Enter")]);
    await picker.setFiles(file);
    await page.waitForTimeout(1000);
}
async function checkBleDiagnostics() {
    assert.equal(await page.evaluate(() => wattBle.problem()), "", "Simulated Bluetooth should be available");
    await page.keyboard.press("Tab"); // Import files → Record via Bluetooth
    await page.keyboard.press("Enter");
    await page.waitForTimeout(500);
    await click(1120, 73); // Add sensor
    await page.waitForFunction(() => bleFixture.devices[0].gatt.connected, null, {timeout: 5000});
    await click(1220, 73); // Record
    await page.evaluate(() => bleFixture.sample());
    await page.waitForTimeout(500);
    const header = () => page.screenshot({clip: {x: 16, y: 5, width: 140, height: 20}});
    const before = await header();
    await click(130, 287); // BLE drops on Pedals
    assert.ok(!before.equals(await header()), "Expected the diagnostics dialog over the recorder");
    await page.evaluate(() => bleFixture.disconnect(0));
    await page.waitForTimeout(2400); // More than three seconds after the power sample
    const [snapshot] = await Promise.all([page.waitForEvent("download", {timeout: 15000}), click(870, 710)]);
    assert.match(snapshot.suggestedFilename(), /BLE sensor 1 .*\.txt$/);
    const text = await readFile(await snapshot.path(), "utf8");
    assert.match(text, /Disconnects 1/);
    assert.match(text, /Power gaps 1/);
    assert.doesNotMatch(text, /Pedals|^pedals\b/m);
    await page.keyboard.press("Escape");
    await page.waitForTimeout(500);
    await click(1220, 73); // Stop
    const [download] = await Promise.all([page.waitForEvent("download", {timeout: 15000}), click(1050, 73)]);
    assert.match(download.suggestedFilename(), /\.zip$/);
    const archive = new ZipFile(await download.path());
    try {
        const root = (await archive.entries()).find(name => /^[^/]+\.csv$/.test(name));
        assert.ok(root, "Expected a session CSV in the ZIP");
        const report = await archive.read("Diagnostics/" + root.replace(/\.csv$/, ".txt"));
        assert.match(report.toString(), /BLE diagnostics/);
        assert.match(report.toString(), /Disconnected/);
    } finally { archive.close(); }
}
try {
    await page.addInitScript({path: fileURLToPath(new URL("ble-fixture.js", import.meta.url))});
    const response = await page.goto(url, { waitUntil: "domcontentloaded", timeout: 90000 });
    if (!offline) {
        assert.equal(response.status(), 200);
        assert.notEqual(response.headers()["content-length"], "0",
            "Empty page from " + (response.headers()["x-github-request-id"] ?? url));
    }
    if (process.argv[3]) {
        const build = await page.evaluate(() => document.querySelector('meta[name="watt-build"]')?.content);
        assert.equal(build, process.argv[3], "Unexpected or missing browser build");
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
    // Pick a preset, verify its local override and restore the default.
    // Local file storage can be blocked, so only check persistence on HTTP(S).
    if (!offline) {
        const colors = () => page.evaluate(() => Object.values(JSON.parse(wattFiles.loadColors() || "{}")));
        await click(41, 241); // Pedals color
        await click(767, 335); // Green
        await click(769, 559); // Apply
        assert.deepEqual(await colors(), ["13834F"]);
        await click(41, 241);
        await click(508, 559); // Default
        assert.deepEqual(await colors(), []);
    }
    const demo = await exportCsv();
    assert.equal(demo.length, 722);
    assert.match(demo[0], /Pedals Power.*Trainer Power.*Crank Power/);

    await click(850, 70); // Analysis
    const pdf = (await reportDownload(1188, "report.pdf")).toString("latin1");
    assert.ok(pdf.startsWith("%PDF-") && pdf.trimEnd().endsWith("%%EOF"));
    assert.ok((pdf.match(/\/Type\s*\/Page\b/g) || []).length >= 5, "Expected summary, two sensor pages, power and test details");
    const html = (await reportDownload(1030, "report.html")).toString("utf8");
    assert.match(html, /Difference from reference/);
    assert.match(html, /Bland-Altman/);
    assert.match(html, /Best sustained power/);
    const charts = [...html.matchAll(/src="data:image\/svg\+xml;base64,([^"]+)"/g)];
    assert.ok(charts.length >= 7);
    for (const chart of charts) {
        const svg = Buffer.from(chart[1], "base64").toString("utf8");
        assert.match(svg, /<svg /);
        assert.match(svg, /<path /);
    }
    const events = (await reportDownload(894, "events.csv")).toString("utf8");
    assert.match(events, /Trainer.*Gap/);
    assert.match(events, /Trainer.*Unexpected zero/);
    await click(780, 80); // Sensors
    await click(701, 191); // Hide Trainer
    await click(640, 70); // Dismiss the sensor picker
    const filtered = (await reportDownload(1030, "report.html")).toString("utf8");
    assert.doesNotMatch(filtered, /Trainer/);
    assert.match(filtered, /Crank/);
    await click(33, 18); // Back to comparison
    await click(425, 147); // Pane count
    await click(415, 207); // Two panes
    await click(495, 369); // Make Heart rate primary
    const heart = await exportCsv();
    assert.match(heart[0], /Pedals Heart rate/);
    assert.doesNotMatch(heart[0], /Trainer|Crank|Power/);
    await click(227, 477); // Restore Trainer from the card
    assert.match((await exportCsv())[0], /Pedals Heart rate.*Trainer Heart rate/);

    await click(33, 18); // Home
    await importFromHome({name:"Saved findings.csv", mimeType:"text/csv", buffer:Buffer.from(events)});
    const secondRow = () => page.screenshot({clip:{x:40, y:190, width:325, height:24}});
    const before = await secondRow();
    await click(440, 204); // Select the unexpected zero below the gap
    assert.ok(!before.equals(await secondRow()), "Expected a selectable second event in the reopened CSV");
    await click(33, 18); // Back from the event list to Home, without an empty comparison
    await importFromHome({
        name:"Lab ride.csv", mimeType:"text/csv",
        buffer: Buffer.from('UTC,Seconds,"Test pedals"\n2026-01-01T10:00:00Z,0,271\n2026-01-01T10:00:01Z,1,283\n')
    });
    const imported = await exportCsv();
    assert.equal(imported.length, 3);
    assert.match(imported[0], /Test pedals/);
    assert.match(imported[2], /,283$/);
    await click(33, 18); // Home
    // All fields exports can have more than eight channels across just two sensors.
    await importFromHome({
        name:"All fields.csv", mimeType:"text/csv",
        buffer: Buffer.from('UTC,Seconds,"Pedals [ANT+] · Battery status","Pedals [ANT+] · Cadence  (rpm)",' +
            '"Pedals [ANT+] · Left power  (W)","Pedals [ANT+] · Power  (W)","Pedals [ANT+] · Right power  (W)",' +
            '"Trainer [DirCon] · Cadence  (rpm)","Trainer [DirCon] · FTMS Power  (W)",' +
            '"Trainer [DirCon] · Power  (W)","Trainer [DirCon] · Speed  (km/h)"\n' +
            '2026-01-01T10:00:00Z,0,2,82,125,261,136,82,255,258,28.5\n' +
            '2026-01-01T10:00:01Z,1,,83,130,268,138,83,263,,29\n')
    });
    assert.deepEqual(await exportCsv(), [
        'UTC,"Pedals [ANT+] Power  (W)","Trainer [DirCon] Power  (W)"',
        "2026-01-01T10:00:00.000Z,261,258",
        "2026-01-01T10:00:01.000Z,268,"
    ]);
    await click(33, 18); // Home
    await checkBleDiagnostics();
    assert.deepEqual(errors, []);
    console.log("Browser loaded", url, "Demo, file import, reports, CSV downloads and BLE diagnostics passed.");
} catch (error) {
    console.error(errors);
    await mkdir("artifacts/tests", {recursive: true});
    await page.screenshot({path:"artifacts/tests/browser-failure.png"});
    throw error;
} finally {
    await browser.close();
    site?.close();
}

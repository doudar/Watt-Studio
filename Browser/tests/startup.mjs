import assert from "node:assert/strict";
import { chromium } from "playwright-core";
import { host } from "./host.mjs";

const site = await host(process.argv[2] || "artifacts/web/wwwroot");
const browser = await chromium.launch({channel: "chrome", headless: true});
try {
    const page = await browser.newPage({viewport: {width:743, height:681}});
    const failure = page.locator("#load-error");
    // A 200 with no body is valid JavaScript. This used to leave the
    // splash visible forever, without so much as a console error.
    for (const file of ["main.js", "files.js", "_framework/dotnet.js"]) {
        await page.route("**/" + file, route => route.fulfill({
            status: 200, contentType: "application/javascript", body: ""
        }), {times: 1});
        await page.goto(site.url);
        await failure.waitFor({timeout: 5000});
        assert.match(await failure.innerText(), /Try again/);
    }
    // Block every .NET retry of the native runtime, then let the user retry.
    await page.route("**/dotnet.native.*.wasm", route => route.fulfill({
        status: 200, contentType: "application/wasm", body: ""
    }));
    await page.goto(site.url);
    await failure.waitFor({timeout: 15000});
    await page.unrouteAll();
    // Private browsing and storage policies must not break the demo or picker.
    await page.addInitScript(() => Object.defineProperty(window, "localStorage", {
        get() { throw new DOMException("Storage blocked", "SecurityError"); }
    }));
    await page.getByRole("button", {name: "Try again"}).click();
    await page.waitForSelector('html[data-studio="ready"]');
    await page.locator(".avalonia-splash").waitFor({state: "hidden"});
    assert.equal(await failure.isVisible(), false);
    assert.ok(await page.locator("progress").evaluate(bar => bar.max > 1));
    assert.equal(await page.evaluate(() => {
        wattFiles.saveColors("{}");
        return wattFiles.loadColors();
    }), "");

    const stalled = await browser.newPage();
    await stalled.clock.install();
    await stalled.route("**/main.js", route => route.fulfill({
        contentType: "application/javascript", body: "export function start() { return new Promise(() => {}); }"
    }));
    await stalled.goto(site.url);
    await stalled.clock.fastForward(46000);
    await stalled.locator("#load-error").waitFor({timeout: 5000});
    console.log("Empty startup modules, retry and startup timeout passed.");
} finally {
    await browser.close();
    site.close();
}

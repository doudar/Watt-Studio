// node --test Browser/tests/bluetooth.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import vm from "node:vm";
import {readFileSync} from "node:fs";

function browser(navigator, extra = {}) {
    const context = vm.createContext({
        isSecureContext: true, navigator, performance, addEventListener() {}, ...extra
    });
    vm.runInContext(readFileSync(new URL("../wwwroot/bluetooth.js", import.meta.url), "utf8"), context);
    return context.wattBle;
}

test("only desktop Chrome skips browser advice, independent of access to Bluetooth", () => {
    const bluetooth = {requestDevice() { assert.fail("Startup must not open the sensor picker"); }};
    const desktop = {userAgent: "Mozilla/5.0 (Windows NT 10.0) Chrome/140.0 Safari/537.36"};
    const chrome = {brands: [{brand:"Chromium"}, {brand:"Google Chrome"}], mobile:false, platform:"Windows"};
    assert.equal(browser(desktop).notice(), "");
    assert.match(browser(desktop).problem(), /Web Bluetooth/);
    assert.equal(browser({userAgentData:chrome, bluetooth, maxTouchPoints:10}).notice(), "");
    for (const client of [
        {userAgent: desktop.userAgent + " Edg/140.0"},
        {userAgent: desktop.userAgent + " OPR/122.0"},
        {...desktop, userAgentData:{brands:[{brand:"Chromium"}, {brand:"Microsoft Edge"}]}},
        {...desktop, brave:{}}
    ]) {
        const ble = browser({...client, bluetooth});
        assert.match(ble.notice(), /desktop Chrome/);
        assert.equal(ble.problem(), "");
    }
    for (const ua of ["Firefox/145.0", "Version/18.0 Safari/605.1.15", "iPhone CriOS/139.0 Mobile"]) {
        const ble = browser({userAgent:ua});
        assert.match(ble.notice(), /unavailable.*compare files.*Chrome/);
        assert.match(ble.problem(), /Web Bluetooth/);
    }
    for (const mobile of [
        {userAgent:"Mozilla/5.0 (Linux; Android 11) Chrome/140.0 Safari/537.36"},
        {userAgentData:{...chrome, platform:"Android"}},
        {userAgentData:{...chrome, mobile:true}},
        {userAgent:"Mozilla/5.0 (Macintosh; Intel Mac OS X) Safari/605", maxTouchPoints:5}
    ]) {
        const ble = browser({...mobile, bluetooth});
        assert.match(ble.notice(), /switching apps/);
        assert.equal(ble.problem(), "");
    }
    const other = {userAgent:"Firefox/145.0", bluetooth};
    assert.match(browser(other, {isSecureContext:false}).problem(), /HTTPS/);
    const blocked = browser(other, {document: {featurePolicy: {allowsFeature: () => false}}});
    assert.match(blocked.problem(), /blocked/);
    assert.match(blocked.notice(), /unavailable/);
});

test("receiver availability is advisory, updates on focus and cannot leak across visits", async () => {
    const events = new EventTarget();
    const bluetooth = new EventTarget();
    let requests = 0, available = false;
    bluetooth.getAvailability = async () => available;
    bluetooth.requestDevice = async () => {
        requests++;
        throw new DOMException("Bluetooth adapter not available.", "NotFoundError");
    };
    const ble = browser({bluetooth}, {
        addEventListener: events.addEventListener.bind(events),
        removeEventListener: events.removeEventListener.bind(events)
    });
    const drain = () => JSON.parse(ble.drain() || "[]");
    await ble.watchAdapter();
    assert.equal(requests, 0);
    assert.match(drain()[0].text, /enable a receiver/);
    const choice = ble.choose(true);
    assert.equal(requests, 1, "requestDevice must run synchronously even after a negative check");
    await choice;
    const failure = drain();
    assert.deepEqual(failure.map(e => e.kind), ["adapter", "chosen"]);
    assert.match(failure[0].text, /enable a receiver/);
    available = true;
    events.dispatchEvent(new Event("focus"));
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(drain().map(e => [e.kind, e.text]), [["adapter", ""]]);
    available = false;
    bluetooth.dispatchEvent(new Event("availabilitychanged"));
    ble.reset();
    events.dispatchEvent(new Event("focus"));
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(drain(), []);
});

test("a blocked picker reports a permission issue and remains retryable", async () => {
    const ble = browser({bluetooth:{requestDevice() { throw new DOMException("Denied", "SecurityError"); }}});
    for (const all of [true, false]) {
        await ble.choose(all);
        const batch = JSON.parse(ble.drain());
        assert.deepEqual(batch.map(e => e.kind), ["issue", "chosen"]);
        assert.match(batch[0].text, /permissions/);
    }
});

test("user gesture, multiple GATT streams, disconnect, retry and cleanup", async () => {
    const context = vm.createContext({
        isSecureContext: true, navigator: {}, performance, setInterval, clearInterval,
        Event, EventTarget, DOMException, addEventListener() {}
    });
    const load = path => vm.runInContext(readFileSync(new URL(path, import.meta.url), "utf8"), context);
    load("../wwwroot/bluetooth.js");
    const ble = context.wattBle;
    assert.match(ble.problem(), /Web Bluetooth/);
    load("ble-fixture.js");
    const fake = context.bleFixture;
    const drain = () => JSON.parse(ble.drain() || "[]");
    const settle = () => new Promise(resolve => setImmediate(resolve));
    try {
        const choosing = ble.choose(false);
        assert.equal(fake.choices.length, 1);
        assert.ok(fake.choices[0].filters.length);
        await choosing;
        await ble.choose(true);
        await ble.choose(false);
        await settle();
        assert.equal(fake.choices[1].acceptAllDevices, true);
        const events = drain();
        assert.equal(events.filter(x => x.kind === "ready").length, 3);
        assert.equal(events.filter(x => x.kind === "data" && x.value === "5c").length, 3);
        fake.sample();
        assert.deepEqual(drain().map(x => x.value), ["03002c016e", "030031016e", "068c"]);
        fake.disconnect(0);
        assert.equal(drain()[0].kind, "lost");
        ble.retry("pedals");
        await settle();
        assert.ok(drain().find(x => x.kind === "ready" && x.id === "pedals"));
        fake.devices[0].emit(150);
        assert.equal(drain().length, 1);
        ble.remove("crank");
        assert.equal(fake.devices[1].gatt.connected, false);
        fake.select(0);
        await ble.choose(false);
        assert.ok(drain().find(x => x.kind === "issue"));
        fake.select(99);
        await ble.choose(false);
        const cancelled = drain();
        assert.deepEqual(cancelled.map(x => x.kind), ["unselected", "chosen"]);
        assert.match(cancelled[0].text, /No sensor selected/);
    } finally { ble.reset(); }
    assert.ok(fake.devices.every(d => !d.gatt.connected));
    assert.equal(ble.drain(), "");
});

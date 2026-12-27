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

function fixture(performance = globalThis.performance, document) {
    const context = vm.createContext({
        isSecureContext: true, navigator: {}, document, performance, setInterval, clearInterval,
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
    return {ble, fake, drain, settle};
}

test("simulated BLE works on a runner without Bluetooth support and leaves other features alone", () => {
    for (const key of ["featurePolicy", "permissionsPolicy"]) {
        const policy = {allowsFeature: name => name === "fullscreen"};
        const {ble} = fixture(performance, {[key]: policy});
        assert.equal(ble.problem(), "");
        assert.equal(policy.allowsFeature("camera"), false);
        assert.equal(policy.allowsFeature("fullscreen"), true);
    }
});

test("user gesture, multiple GATT streams, disconnect, retry and cleanup", async () => {
    const {ble, fake, drain, settle} = fixture();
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

test("delayed drain preserves link and packet timing and distinguishes GATT loss from setup failure", async () => {
    let now = 100;
    const {ble, fake, drain, settle} = fixture({now: () => now});
    try {
        await ble.choose(false);
        await settle();
        now = 200;
        fake.devices[0].emit(0);
        now = 310;
        fake.disconnect(0);
        now = 420;
        fake.devices[0].gatt.connect = async () => { throw new Error("Disconnected"); };
        ble.retry("pedals");
        await settle();
        now = 1000;
        const events = drain().filter(e => e.age !== undefined);
        assert.deepEqual(events.map(e => [e.kind, e.age, e.disconnected]), [
            ["data", 900, undefined], // Battery read during setup
            ["ready", 900, undefined],
            ["data", 800, undefined],
            ["lost", 690, true],
            ["lost", 580, false]
        ]);
    } finally { ble.reset(); }
});

test("an overflowing queue marks only affected sensors at their first lost packet", async () => {
    let now = 0;
    const {ble, fake, drain, settle} = fixture({now: () => now});
    try {
        for (let i = 0; i < 3; ++i) await ble.choose(false);
        await settle();
        drain();
        for (let i = 0; i < 8192; ++i) fake.devices[0].emit(200);
        now = 100;
        fake.devices[1].emit(210);
        now = 150;
        fake.devices[1].emit(211);
        now = 200;
        fake.devices[0].emit(201);
        now = 220;
        fake.disconnect(1);
        now = 1000;
        const events = drain();
        assert.equal(events.filter(e => e.kind === "data").length, 8192);
        assert.deepEqual(events.slice(8192).map(e => [e.kind, e.id, e.age]), [
            ["overflow", "crank", 900], ["overflow", "pedals", 800],
            ["lost", "crank", 780], ["issue", "", undefined]
        ]);
        assert.match(events.at(-1).text, /^3 packets dropped/);
        fake.devices[0].emit(202);
        assert.deepEqual(drain().map(e => e.kind), ["data"]);
    } finally { ble.reset(); }
});

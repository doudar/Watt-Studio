// node --test Browser/tests/bluetooth.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import vm from "node:vm";
import {readFileSync} from "node:fs";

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
        assert.deepEqual(drain().map(x => x.kind), ["chosen"]);
    } finally { ble.reset(); }
    assert.ok(fake.devices.every(d => !d.gatt.connected));
    assert.equal(ble.drain(), "");
});

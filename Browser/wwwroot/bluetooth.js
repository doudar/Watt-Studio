// Keep Web Bluetooth I/O at the browser boundary. The shared .NET decoders
// receive the original bytes so scaling, quality flags and rollover match desktop.
globalThis.wattBle = (() => {
    "use strict";
    const profiles = [0x1818, 0x1826, 0x180d, 0x1816, 0x1814, 0x1819, 0x181a];
    const services = [...profiles, 0x180a, 0x180f];
    const code = uuid => /^[0-9a-f]{8}-0000-1000-8000-00805f9b34fb$/i.test(uuid)
        ? parseInt(uuid.slice(0, 8), 16) : -1;
    const environmental = n => n >= 0x2a6c && n <= 0x2a7b;
    const primary = n => [0x2a63, 0x2a5b, 0x2a37, 0x2a53, 0x2a67].includes(n) ||
        (n >= 0x2acd && n <= 0x2ad2) || environmental(n);
    const info = n => [0x2a24, 0x2a25, 0x2a26, 0x2a27, 0x2a28, 0x2a29, 0x2a38, 0x2a5d].includes(n);
    const hex = Array.from({length: 256}, (_, i) => i.toString(16).padStart(2, "0"));
    const devices = new Map();
    const dropped = new Map();
    let pending = [], generation = 0, choosing = false, recording = false;

    function problem() {
        if (!globalThis.isSecureContext) return "Bluetooth requires HTTPS or localhost.";
        if (typeof navigator.bluetooth?.requestDevice !== "function")
            return "This browser or device does not offer Web Bluetooth.";
        const policy = globalThis.document?.permissionsPolicy ?? globalThis.document?.featurePolicy;
        if (policy?.allowsFeature?.("bluetooth") === false)
            return "Bluetooth access is blocked on this page. Open Watt-Studio in its own tab.";
        return "";
    }

    // Browser identity controls the advice only. Pairing depends on the
    // actual Web Bluetooth API, and never requests permission at startup.
    function notice() {
        const hints = navigator.userAgentData;
        const ua = navigator.userAgent || "";
        const mobile = hints?.mobile || /Android|iOS/i.test(hints?.platform) ||
            /Android|iPhone|iPad|iPod|Mobile/i.test(ua) ||
            (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);
        const chrome = hints?.brands?.length
            ? hints.brands.some(entry => entry.brand === "Google Chrome")
            : /\b(?:Headless)?Chrome\//.test(ua) && !navigator.brave &&
              !/\b(?:Edg|Edge|OPR|Vivaldi|SamsungBrowser|Electron)\//.test(ua);
        if (chrome && !mobile) return "";
        if (problem())
            return "Live Bluetooth recording is unavailable here. You can still compare files. For live sensors, use Chrome on a computer.";
        if (mobile)
            return "Locking the screen or switching apps can interrupt recording. Keep this tab visible or use Chrome on a computer.";
        return "Bluetooth support varies by browser. We recommend desktop Chrome for live recording. File comparison works here.";
    }
    function send(kind, id = "", text = "", extra = {}) {
        if (kind === "data" && pending.length >= 8192) {
            // Keep one timestamp per affected sensor, in order with link changes.
            if (!dropped.has(id)) pending.push({kind: "overflow", id, text, age: extra.age});
            dropped.set(id, (dropped.get(id) || 0) + 1);
            return;
        }
        pending.push({kind, id, text, ...extra});
    }
    function drain() {
        if (dropped.size) {
            const total = [...dropped.values()].reduce((a, b) => a + b);
            send("issue", "", total + " packets dropped while the tab was inactive. Keep the recorder visible.");
            dropped.clear();
        }
        if (!pending.length) return "";
        const now = performance.now();
        for (const event of pending) if (event.age !== undefined) event.age = now - event.age;
        const result = JSON.stringify(pending);
        pending = [];
        return result;
    }
    function stop(entry) {
        entry.closed = true;
        clearInterval(entry.timer);
        for (const off of entry.cleanup) off();
        entry.cleanup.length = 0;
        if (entry.device.gatt?.connected) entry.device.gatt.disconnect();
    }
    function remove(id) {
        const entry = devices.get(id);
        if (entry) stop(entry);
        devices.delete(id);
        dropped.delete(id);
        pending = pending.filter(message => message.id !== id);
    }

    async function connect(device) {
        const id = device.id;
        const entry = {device, cleanup: [], closed: false};
        devices.set(id, entry);
        send("connecting", id, device.name || "Bluetooth sensor");
        const fail = (message, disconnected = false) => {
            if (entry.closed) return;
            const age = performance.now();
            stop(entry);
            send("lost", id, message, {age, disconnected});
        };
        const lost = () => fail("Disconnected", true);
        device.addEventListener("gattserverdisconnected", lost);
        entry.cleanup.push(() => device.removeEventListener("gattserverdisconnected", lost));
        try {
            const server = await device.gatt.connect();
            if (entry.closed) {
                if (!devices.has(id)) server.disconnect();
                return;
            }
            const all = await server.getPrimaryServices();
            const counts = new Map(), polls = [];
            let active = 0, lastError = "";
            const priority = s => services.indexOf(code(s.uuid));
            for (const service of all.filter(s => priority(s) >= 0).sort((a,b) => priority(a) - priority(b))) {
                if (entry.closed) return;
                let list;
                try { list = await service.getCharacteristics(); }
                catch (error) { lastError = error.message; continue; }
                for (const ch of list) {
                    if (entry.closed) return;
                    const n = code(ch.uuid);
                    if (!primary(n) && !info(n) && n !== 0x2a19) continue;
                    const instance = (counts.get(ch.uuid) || 0) + 1;
                    counts.set(ch.uuid, instance);
                    const packet = value => {
                        if (entry.closed || !value) return;
                        const bytes = new Uint8Array(value.buffer, value.byteOffset, value.byteLength);
                        send("data", id, "", {uuid: ch.uuid, instance, age: performance.now(),
                            value: Array.from(bytes, b => hex[b]).join("")});
                    };
                    const read = async () => {
                        try { packet(await ch.readValue()); return true; }
                        catch { return false; }
                    };
                    const readable = ch.properties.read && (info(n) || environmental(n) || n === 0x2a19);
                    const readOk = readable && await read();
                    if (entry.closed) return;
                    let subscribed = false;
                    if (ch.properties.notify || ch.properties.indicate) {
                        const receive = event => packet(event.target.value);
                        ch.addEventListener("characteristicvaluechanged", receive);
                        const off = () => ch.removeEventListener("characteristicvaluechanged", receive);
                        entry.cleanup.push(off);
                        try { await ch.startNotifications(); subscribed = true; }
                        catch (error) { off(); if (primary(n)) lastError = error.message; }
                    }
                    if (readable && !subscribed && !info(n)) polls.push(read);
                    if (primary(n) && (subscribed || readOk)) active++;
                }
            }
            if (entry.closed) return;
            if (!active) return fail(lastError || "No accessible fitness measurements. Wake the sensor or close other Bluetooth apps.");
            let polling = false;
            if (polls.length) entry.timer = setInterval(async () => {
                if (polling || entry.closed) return;
                polling = true;
                try { for (const poll of polls) if (!entry.closed) await poll(); }
                finally { polling = false; }
            }, 30000);
            send("ready", id, "Connected", {age: performance.now()});
        } catch (error) { fail(error.message || "Bluetooth connection failed."); }
    }

    // This is an advisory check only. An OS receiver can change while the
    // page is open. Never wait for it in the click handler or disable pairing.
    const noAdapter = "Bluetooth is unavailable. Turn on Bluetooth or enable a receiver in system settings, then try Add sensor again.";
    let stopWatching, probe = 0;
    function watchAdapter() {
        const ble = navigator.bluetooth;
        if (stopWatching || !ble?.getAvailability) return;
        async function refresh() {
            const token = ++probe;
            try {
                const available = await ble.getAvailability();
                if (token === probe) send("adapter", "", available ? "" : noAdapter);
            } catch { /* An inconclusive check must not block the picker. */ }
        }
        addEventListener("focus", refresh);
        ble.addEventListener?.("availabilitychanged", refresh);
        stopWatching = () => {
            removeEventListener("focus", refresh);
            ble.removeEventListener?.("availabilitychanged", refresh);
        };
        return refresh();
    }

    async function choose(all) {
        if (choosing || recording || devices.size >= 8) return;
        const launch = generation;
        choosing = true;
        try {
            // No await or timer before requestDevice. Browser permission needs
            // the original click's transient user activation.
            const device = await navigator.bluetooth.requestDevice({
                optionalServices: services,
                ...(all ? {acceptAllDevices: true} : {filters: profiles.map(service => ({services: [service]}))})
            });
            if (launch !== generation) return;
            probe++;
            const prior = devices.get(device.id);
            if (prior && !prior.closed) send("issue", "", "This sensor is already in the session.");
            else void connect(device);
        } catch (error) {
            if (launch !== generation) return;
            // Chrome uses NotFoundError for both a missing adapter and a
            // dismissed picker. Do not diagnose a radio failure on cancel.
            if (/adapter|bluetooth (?:is )?(?:off|unavailable)/i.test(error.message))
                send("adapter", "", noAdapter);
            else if (error.name === "NotFoundError")
                send("unselected", "", "No sensor selected. If the picker didn’t open, check that Bluetooth is on and a receiver is enabled.");
            else if (error.name === "SecurityError" || error.name === "NotAllowedError")
                send("issue", "", "Bluetooth access was blocked. Check this site’s Bluetooth permissions, then click Add sensor again.");
            else send("issue", "", error.message || "Bluetooth permission unavailable.");
        } finally {
            if (launch === generation) { choosing = false; send("chosen"); }
        }
    }
    function retry(id) {
        const entry = devices.get(id);
        if (entry?.closed) void connect(entry.device);
    }
    function reset() {
        generation++;
        probe++;
        stopWatching?.();
        stopWatching = undefined;
        choosing = recording = false;
        for (const entry of devices.values()) stop(entry);
        devices.clear();
        pending = [];
        dropped.clear();
    }
    addEventListener("beforeunload", event => {
        if (recording) { event.preventDefault(); event.returnValue = true; }
    });
    addEventListener("pagehide", reset);
    return {problem, notice, watchAdapter, choose, drain, retry, remove, reset, setRecording: value => { recording = value; }};
})();

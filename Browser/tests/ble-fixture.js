// Test-only fixture. Load before bluetooth.js via Playwright addInitScript.
// Hardware is never touched. Each Add sensor action selects the next test unit.
(() => {
    const uuid = short => short.toString(16).padStart(8, "0") + "-0000-1000-8000-00805f9b34fb";
    const devices = [];
    let index = 0;
    function create(id, name, heart) {
        const device = Object.assign(new EventTarget(), {id, name});
        const primary = Object.assign(new EventTarget(), {
            uuid: uuid(heart ? 0x2a37 : 0x2a63), properties: {notify: true},
            async startNotifications() { this.notifying = true; }
        });
        const battery = {
            uuid: uuid(0x2a19), properties: {read: true},
            async readValue() { return new DataView(Uint8Array.of(92).buffer); }
        };
        const service = (short, ch) => ({uuid: uuid(short), async getCharacteristics() { return [ch]; }});
        device.gatt = {
            connected: false,
            async connect() { this.connected = true; return this; },
            async getPrimaryServices() {
                return [service(0x180f, battery), service(heart ? 0x180d : 0x1818, primary)];
            },
            disconnect() {
                if (!this.connected) return;
                this.connected = false;
                primary.notifying = false;
                device.dispatchEvent(new Event("gattserverdisconnected"));
            }
        };
        device.emit = value => {
            if (!primary.notifying) return;
            const bytes = heart ? Uint8Array.of(6, value) : Uint8Array.of(3, 0, value & 255, value >> 8, 110);
            const padded = Uint8Array.of(1, ...bytes, 2);
            primary.value = new DataView(padded.buffer, 1, bytes.length);
            primary.dispatchEvent(new Event("characteristicvaluechanged"));
        };
        return device;
    }
    devices.push(create("pedals", "Pedals", false), create("crank", "Crank", false), create("chest", "Heart strap", true));
    globalThis.bleFixture = {
        devices, choices: [],
        select: n => { index = n; },
        sample: (watts = 300) => { devices[0].emit(watts); devices[1].emit(watts + 5); devices[2].emit(140); },
        disconnect: n => devices[n].gatt.disconnect()
    };
    Object.defineProperty(navigator, "bluetooth", { configurable: true, value: {
        async requestDevice(options) {
            bleFixture.choices.push(options);
            const selected = devices[index++];
            if (!selected) throw new DOMException("Cancelled", "NotFoundError");
            return selected;
        }
    }});
    // Linux Chrome can report Bluetooth as unsupported even with a fake
    // navigator.bluetooth. Model support alongside the simulated adapter.
    const policy = globalThis.document?.permissionsPolicy ?? globalThis.document?.featurePolicy;
    if (policy?.allowsFeature) {
        const allows = policy.allowsFeature.bind(policy);
        policy.allowsFeature = (feature, ...args) => feature === "bluetooth" || allows(feature, ...args);
    }
})();

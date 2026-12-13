"""Hardware-free check run against the packaged helper on each target OS."""
import asyncio
import sys
from types import SimpleNamespace


async def check(inventory, stream):
    # PyInstaller must include dynamically selected BLE backend modules.
    if sys.platform == "darwin":
        from bleak.backends.corebluetooth import client, scanner
    elif sys.platform == "linux":
        from bleak.backends.bluezdbus import client, scanner

    cp = SimpleNamespace(handle=5, uuid="2a63", properties=["notify"])
    battery = SimpleNamespace(handle=9, uuid="2a19", properties=["read"])
    private = SimpleNamespace(handle=10, uuid="private", properties=["write", "notify"])
    stopped = asyncio.Event()
    messages = []

    class Client:
        services = [SimpleNamespace(uuid="1818", characteristics=[cp, private]),
                    SimpleNamespace(uuid="180f", characteristics=[battery])]

        async def start_notify(self, ch, callback):
            assert ch is cp
            callback(ch, bytearray([0, 0, 44, 1]))

        async def read_gatt_char(self, ch):
            assert ch is battery
            return bytearray([92])

    def send(kind, **values):
        messages.append((kind, values))
        if kind == "ready":
            stopped.set()

    device = Client()
    channels = inventory(device.services)
    assert channels[0]["notify"] and channels[1]["writable"] and channels[2]["read"]
    plan = [dict(handle=5, instance=1, notify=True, read=False, poll=False, data=True),
            dict(handle=9, instance=1, notify=False, read=True, poll=True, data=False)]
    await asyncio.wait_for(stream(device, stopped, plan, send), timeout=5)
    assert [m[0] for m in messages] == ["data", "data", "ready"]
    assert messages[0][1]["value"] == "00002c01" and messages[1][1]["value"] == "5c"
    print("Sensor helper passed discovery, notification and read checks.")

"""Unprivileged BLE and DNS-SD bridge for Watt-Studio on Linux and macOS.

One JSON object per line, stdin/stdout only. The app chooses read and notify
channels after discovery. There are no peripheral write or control commands.
"""
import asyncio
import json
import sys
from functools import partial

from bleak import BleakClient, BleakScanner
from zeroconf import ServiceStateChange
from zeroconf.asyncio import AsyncServiceBrowser, AsyncServiceInfo, AsyncZeroconf

DIRCON = "_wahoo-fitness-tnp._tcp.local."


def emit(kind, **values):
    print(json.dumps({"kind": kind, **values}, separators=(",", ":")), flush=True)


async def scan_ble():
    seen = {}

    def advertise(device, ad):
        name = ad.local_name or device.name or ""
        payload = name, tuple(ad.service_uuids)
        if seen.get(device.address) != payload:
            seen[device.address] = payload
            emit("ble", name=name, address=device.address, services=ad.service_uuids, rssi=ad.rssi)

    try:
        async with BleakScanner(advertise):
            await asyncio.Future()
    except Exception as exc:
        emit("issue", text=f"Bluetooth scan unavailable. {exc}")


async def scan_network():
    pending = set()

    async def resolve(zeroconf, service_type, name):
        try:
            info = AsyncServiceInfo(service_type, name)
            if not await info.async_request(zeroconf, 3000):
                return
            addresses = info.parsed_scoped_addresses()
            if addresses and info.port:
                address = next((a for a in addresses if ":" not in a), addresses[0])
                emit("dircon", name=name.removesuffix("." + service_type), address=address, port=info.port)
        except Exception as exc:
            emit("issue", text=f"Unable to resolve trainer. {exc}")

    def changed(zeroconf, service_type, name, state_change):
        if state_change != ServiceStateChange.Removed:
            task = asyncio.create_task(resolve(zeroconf, service_type, name))
            pending.add(task)
            task.add_done_callback(pending.discard)

    try:
        async with AsyncZeroconf() as network:
            browser = AsyncServiceBrowser(network.zeroconf, DIRCON, handlers=[changed])
            try:
                await asyncio.Future()
            finally:
                await browser.async_cancel()
                for task in pending:
                    task.cancel()
                await asyncio.gather(*pending, return_exceptions=True)
    except Exception as exc:
        emit("issue", text=f"Network scan unavailable. Enter the trainer address manually. {exc}")


def inventory(services):
    return [
        dict(service=service.uuid, id=ch.uuid, handle=ch.handle,
             writable=bool({"write", "write-without-response"} & set(ch.properties)),
             notify=bool({"notify", "indicate"} & set(ch.properties)),
             read="read" in ch.properties)
        for service in services for ch in service.characteristics
    ]


async def stream(client, disconnected, plan, send):
    characteristics = {ch.handle: ch for service in client.services for ch in service.characteristics}

    def packet(instance, ch, value):
        send("data", id=ch.uuid, instance=instance, value=value.hex())

    async def read(ch, instance):
        try:
            packet(instance, ch, await client.read_gatt_char(ch))
            return True
        except Exception:
            # Battery and device information may be inaccessible even when
            # primary fitness notifications are working.
            return False

    polls = []
    subscribed = 0
    working = False
    failure = "No fitness measurements available."
    for spec in plan:
        ch = characteristics[spec["handle"]]
        instance = spec["instance"]
        active = False
        if spec["notify"]:
            try:
                await client.start_notify(ch, partial(packet, instance))
                subscribed += 1
                active = True
            except Exception as exc:
                if spec["data"]:
                    failure = f"Subscription failed. {exc}"
        if spec["read"]:
            ok = await read(ch, instance)
            if spec["poll"] and not active:
                polls.append((ch, instance))
                active = ok
        working |= spec["data"] and active
    if not working:
        raise RuntimeError(failure)
    send("ready", text=f"BLE · {subscribed} subscribed · {len(polls)} polled")
    while not disconnected.is_set():
        try:
            await asyncio.wait_for(disconnected.wait(), timeout=30)
        except TimeoutError:
            for ch, instance in polls:
                await read(ch, instance)


async def connect(address, commands):
    disconnected = asyncio.Event()
    device = await BleakScanner.find_device_by_address(address, timeout=15)
    if device is None:
        raise RuntimeError("Wake the sensor and check Bluetooth.")
    async with BleakClient(device, disconnected_callback=lambda _: disconnected.set()) as client:
        emit("inventory", channels=inventory(client.services))
        plan = await asyncio.wait_for(commands.get(), timeout=15)
        await stream(client, disconnected, plan, emit)
    raise RuntimeError("Bluetooth disconnected.")


async def main():
    if sys.argv[1:] == ["self-test"]:
        from sensor_checks import check
        await check(inventory, stream)
        return

    # Closing the app or the picker closes the pipe. Ending either side then
    # cancels the peer, allowing Bleak and zeroconf to release resources.
    commands = asyncio.Queue()
    reader = asyncio.StreamReader(limit=1024 * 1024)
    transport, _ = await asyncio.get_running_loop().connect_read_pipe(
        lambda: asyncio.StreamReaderProtocol(reader), sys.stdin.buffer)

    async def listen():
        while line := await reader.readline():
            await commands.put(json.loads(line))

    listener = asyncio.create_task(listen())
    operation = (asyncio.gather(scan_ble(), scan_network()) if sys.argv[1] == "scan"
                 else asyncio.create_task(connect(sys.argv[2], commands)))
    try:
        done, pending = await asyncio.wait([listener, operation], return_when=asyncio.FIRST_COMPLETED)
        for task in pending:
            task.cancel()
        await asyncio.gather(*pending, return_exceptions=True)
        for task in done:
            task.result()
    finally:
        transport.close()


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except Exception as exc:
        emit("error", text=str(exc) or type(exc).__name__)
        sys.exit(1)

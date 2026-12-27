global using System.IO;
using System.Buffers.Binary;
using System.Net.Sockets;
#if WINDOWS
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
#endif

namespace WattStudio;

#if !WINDOWS
enum BluetoothAddressType { Public, Random }
#endif

sealed class BleDisconnectedException() : IOException("Bluetooth disconnected.") { }

record Source(string Name, string Host = "", int Port = 8081, ulong Address = 0,
    BluetoothAddressType AddressType = BluetoothAddressType.Public, int AntId = 0, int AntType = 0, int WheelMm = 2105,
    short? Rssi = null, DateTimeOffset? AdvertisedAt = null)
{
    public string Kind => AntId != 0 ? "ANT+" : Address != 0 ? "BLE" : Host != "" ? "DirCon" : "Demo";
    // CoreBluetooth identifies peripherals with a UUID instead of a MAC address.
    public string? PeripheralId { get; init; }
    public string Key => AntId != 0 ? $"ANT+ {AntType}/{AntId}" : Address != 0 ? PeripheralId ?? Address.ToString("X12") : Host != "" ? $"{Host}:{Port}" : Name;
    public string Label => $"{Name} [{Kind}]";
}

static partial class Power
{
    public static Guid UUID(int n) => new($"{n:x8}-0000-1000-8000-00805f9b34fb");
    static readonly byte[] baseUuid = UUID(0).ToByteArray();
    public static int Code(Guid uuid)
    {
        Span<byte> bytes = stackalloc byte[16];
        uuid.TryWriteBytes(bytes);
        return bytes[2..].SequenceEqual(baseUuid.AsSpan(2)) ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : -1;
    }

    public static readonly (Guid Service, Guid Measurement)[] Profiles =
    [
        (UUID(0x1818), UUID(0x2a63)), (UUID(0x1826), UUID(0x2ad2)),
        (UUID(0x180d), UUID(0x2a37)), (UUID(0x1816), UUID(0x2a5b)),
        (UUID(0x1814), UUID(0x2a53)), (UUID(0x1819), UUID(0x2a67)),
        (UUID(0x181a), UUID(0x2a6e))
    ];

    public static int? Watts(Guid measurement, ReadOnlySpan<byte> value)
    {
        var frame = new GattDecoder(0).Decode(measurement, value.ToArray());
        return frame.Values.TryGetValue(Metric.Power, out double w) ? (int)w : null;
    }

    static bool Fitness(Guid service) => Profiles.Any(p => p.Service == service);
    static bool Data(Guid id) => Code(id) is 0x2a37 or 0x2a53 or 0x2a5b or 0x2a63 or 0x2a67
        or >= 0x2a6c and <= 0x2a7b or >= 0x2acd and <= 0x2ad2;
    static bool Inspect(Guid service, bool fitnessDevice) =>
        Fitness(service) || Code(service) is 0x180a or 0x180f || (fitnessDevice && Code(service) == -1);

    static bool Measurement(Guid service, Guid characteristic, bool writable)
    {
        int c = Code(characteristic);
        if (Code(service) == 0x180a) return GattDecoder.Identity.ContainsKey(c);
        if (Code(service) == 0x180f) return c == 0x2a19;
        // Receive-only vendor notifications on a selected fitness device are
        // retained as opaque bytes. Never read proprietary values or subscribe
        // to a writable control point, HID, GAP or unrelated system services.
        if (c == -1) return !writable;
        return Fitness(service) && (Data(characteristic) || !writable && c is not (0x2a55 or 0x2a66 or 0x2a6b or 0x2ad9));
    }

    static bool Readable(Guid id) => Code(id) is 0x2a19 or 0x2a38 or 0x2a5d or >= 0x2a6c and <= 0x2a7b
        || GattDecoder.Identity.ContainsKey(Code(id));

#if WINDOWS
    static byte[] Bytes(IBuffer value)
    {
        using var reader = DataReader.FromBuffer(value);
        byte[] bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }

    public static async Task Ble(Source src, Action<TelemetryFrame> sample, Action<string> state, CancellationToken ct)
    {
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(src.Address, src.AddressType).AsTask(ct)
            ?? throw new IOException("Wake the sensor and check Bluetooth.");
        var result = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(ct);
        if (result.Status != GattCommunicationStatus.Success)
            throw new IOException($"Bluetooth discovery failed ({result.Status}). Wake the sensor or disconnect other apps.");
        var decoder = new GattDecoder(src.WheelMm);
        var instances = new Dictionary<Guid, int>();
        var detach = new List<Action>();
        var poll = new List<Func<Task>>();
        bool fitness = result.Services.Any(s => Fitness(s.Uuid));
        bool streaming = false;
        try
        {
            // Establish the primary stream first. Optional battery, device info
            // and vendor characteristics may need additional round trips.
            foreach (var service in result.Services.Where(s => Inspect(s.Uuid, fitness))
                .OrderByDescending(s => Code(s.Uuid) == 0x1818).ThenByDescending(s => Fitness(s.Uuid)))
            {
                GattCharacteristicsResult found;
                try { found = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(ct); }
                catch (Exception ex) when (AccessFailure(ex)) { continue; }
                if (found.Status != GattCommunicationStatus.Success) continue;
                foreach (var ch in found.Characteristics.OrderByDescending(c => Data(c.Uuid)))
                {
                    var props = ch.CharacteristicProperties;
                    bool writable = (props & (GattCharacteristicProperties.Write | GattCharacteristicProperties.WriteWithoutResponse)) != 0;
                    Guid id = ch.Uuid;
                    if (!Measurement(service.Uuid, id, writable)) continue;
                    int instance = instances[id] = instances.GetValueOrDefault(id) + 1;
                    void Deliver(IBuffer value)
                    {
                        // WinRT may signal a second characteristic on another thread.
                        lock (decoder)
                            if (!ct.IsCancellationRequested) sample(decoder.Decode(id, Bytes(value), instance));
                    }
                    void Receive(GattCharacteristic sender, GattValueChangedEventArgs args) => Deliver(args.CharacteristicValue);
                    async Task Read()
                    {
                        try
                        {
                            var current = await ch.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(ct);
                            if (current.Status == GattCommunicationStatus.Success) Deliver(current.Value);
                        }
                        catch (Exception ex) when (AccessFailure(ex)) { }
                    }
                    bool subscribed = false;
                    if ((props & (GattCharacteristicProperties.Notify | GattCharacteristicProperties.Indicate)) != 0)
                    {
                        var mode = props.HasFlag(GattCharacteristicProperties.Notify)
                            ? GattClientCharacteristicConfigurationDescriptorValue.Notify
                            : GattClientCharacteristicConfigurationDescriptorValue.Indicate;
                        ch.ValueChanged += Receive;
                        try
                        {
                            subscribed = await ch.WriteClientCharacteristicConfigurationDescriptorAsync(mode).AsTask(ct)
                                == GattCommunicationStatus.Success;
                        }
                        catch (Exception ex) when (AccessFailure(ex)) { }
                        finally
                        {
                            if (subscribed) detach.Add(() => ch.ValueChanged -= Receive);
                            else ch.ValueChanged -= Receive;
                        }
                    }
                    if (props.HasFlag(GattCharacteristicProperties.Read) && Readable(id))
                    {
                        await Read();
                        if (!subscribed && Code(id) is 0x2a19 or >= 0x2a6c and <= 0x2a7b)
                        {
                            poll.Add(Read);
                            if (Data(id)) streaming = true;
                        }
                    }
                    if (subscribed && Data(id) && !streaming)
                    {
                        streaming = true;
                        state($"BLE · {Code(id):X4} subscribed");
                    }
                }
            }
            // A battery reply alone must not hold open a failed fitness link.
            if (detach.Count + poll.Count == 0 || fitness && !streaming)
                throw new IOException("No readable fitness measurements. Wake the sensor or disconnect other apps.");
            state($"BLE · {detach.Count} subscribed · {poll.Count} polled");
            if (src.Rssi is short dbm && src.AdvertisedAt is DateTimeOffset at)
                sample(new() { Details = { ["Advertisement RSSI"] = $"{dbm} dBm · scan at {at.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" } });
            int ticks = 0;
            while (device.ConnectionStatus == BluetoothConnectionStatus.Connected)
            {
                await Task.Delay(1000, ct);
                if (++ticks % 30 == 0) foreach (var read in poll) await read();
            }
            throw new BleDisconnectedException();
        }
        finally
        {
            foreach (var release in detach) release();
            foreach (var service in result.Services) service.Dispose();
        }
    }

    static bool AccessFailure(Exception ex) => ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException;
#endif

    public static async Task DirCon(Source src, Action<TelemetryFrame> sample, Action<string> state, CancellationToken ct)
    {
        using var client = new TcpClient { NoDelay = true };
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        setup.CancelAfter(15000);
        await client.ConnectAsync(src.Host, src.Port, setup.Token);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 12);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 3);
        using var stream = client.GetStream();
        var decoder = new GattDecoder(src.WheelMm);
        byte seq = 0;
        HashSet<Guid> active = [];
        async Task<(byte op, byte id, byte status, byte[] payload)> Read(CancellationToken token)
        {
            byte[] h = new byte[6];
            await stream.ReadExactlyAsync(h, token);
            int length = (h[4] << 8) + h[5];
            if (h[0] != 1 || length > 16384) throw new IOException("Invalid DirCon header.");
            byte[] b = new byte[length];
            await stream.ReadExactlyAsync(b, token);
            // Notifications may be interleaved with active discovery requests.
            if (h[1] == 6 && h[3] == 0 && b.Length >= 16)
            {
                var uuid = new Guid(b.AsSpan(0, 16), true);
                if (active.Contains(uuid)) sample(decoder.Decode(uuid, b[16..]));
            }
            return (h[1], h[2], h[3], b);
        }
        async Task<byte[]> Request(byte op, byte[] body)
        {
            byte[] packet = [1, op, ++seq, 0, 0, (byte)body.Length, .. body];
            await stream.WriteAsync(packet, setup.Token);
            while (true)
            {
                var reply = await Read(setup.Token);
                if (reply.op == op && reply.id == seq)
                    return reply.status == 0 ? reply.payload : throw new InvalidDataException($"DirCon error {reply.status}.");
            }
        }
        var ids = await Request(1, []);
        if (ids.Length % 16 != 0) throw new IOException("Invalid DirCon service list.");
        List<Guid> services = [];
        for (int i = 0; i < ids.Length; i += 16) services.Add(new Guid(ids.AsSpan(i, 16), true));
        bool fitness = services.Any(Fitness);
        foreach (var svc in services.Where(s => Inspect(s, fitness)).OrderByDescending(Fitness))
        {
            var id = svc.ToByteArray(true);
            byte[] chars;
            try { chars = await Request(2, id); }
            catch (InvalidDataException) { continue; }
            if (!chars.AsSpan().StartsWith(id) || (chars.Length - 16) % 17 != 0) continue;
            for (int i = 16; i < chars.Length; i += 17)
            {
                var key = chars[i..(i + 16)];
                var uuid = new Guid(key, true);
                int properties = chars[i + 16]; // DirCon read=1, write=2, notify=4
                if (!Measurement(svc, uuid, (properties & 2) != 0)) continue;
                if ((properties & 4) != 0 && active.Add(uuid))
                {
                    try { await Request(5, [.. key, 1]); }
                    catch (InvalidDataException) { active.Remove(uuid); }
                }
                if ((properties & 1) != 0 && Readable(uuid))
                {
                    try
                    {
                        var reply = await Request(3, key);
                        if (reply.AsSpan().StartsWith(key)) sample(decoder.Decode(uuid, reply[16..]));
                    }
                    catch (InvalidDataException) { }
                }
            }
        }
        if (!active.Any(Data)) throw new IOException("No compatible DirCon fitness service.");
        state($"DirCon · {active.Count} subscribed");
        while (true) await Read(ct);
    }
}

#if WINDOWS
sealed class Discovery : IDisposable
{
    BluetoothLEAdvertisementWatcher? ble;
    DeviceWatcher? dns;
    // Keep one signal snapshot per scan. Rebuilding a selected list item on
    // every advertisement interferes with the picker and implies live RSSI.
    readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, (short? level, DateTimeOffset at)> signals = new();
    public void Start(Action<Source, bool> found, Action<string> issue)
    {
        try
        {
            ble = new() { ScanningMode = BluetoothLEScanningMode.Active };
            ble.Received += (_, e) =>
            {
                var ad = e.Advertisement;
                bool meter = Power.Profiles.Any(p => ad.ServiceUuids.Contains(p.Service));
                if (meter || !string.IsNullOrWhiteSpace(ad.LocalName))
                {
                    short level = e.RawSignalStrengthInDBm;
                    var signal = signals.GetOrAdd(e.BluetoothAddress, (level is >= -127 and <= 20 ? level : null, e.Timestamp));
                    found(new(ad.LocalName, Address: e.BluetoothAddress, AddressType: e.BluetoothAddressType,
                        Rssi: signal.level, AdvertisedAt: signal.at), meter);
                }
            };
            ble.Stopped += (_, e) => { if (e.Error != BluetoothError.Success) issue("Bluetooth unavailable. Check the adapter and Bluetooth settings."); };
            ble.Start();
        }
        catch (Exception) { issue("Bluetooth scan unavailable. Check Bluetooth settings."); }
        try
        {
            const string filter = "System.Devices.AepService.ProtocolId:=\"{4526e8c1-8aac-4153-9b16-55e86ada0e54}\" AND System.Devices.Dnssd.Domain:=\"local\" AND System.Devices.Dnssd.ServiceName:=\"_wahoo-fitness-tnp._tcp\"";
            const string ip = "System.Devices.IpAddress", port = "System.Devices.Dnssd.PortNumber",
                name = "System.Devices.Dnssd.InstanceName", host = "System.Devices.Dnssd.HostName";
            dns = DeviceInformation.CreateWatcher(filter, new[] { ip, port, name, host }, DeviceInformationKind.AssociationEndpointService);
            dns.Added += (_, d) =>
            {
                var p = d.Properties;
                string? addr = p.TryGetValue(ip, out var list) && list is string[] ips
                    ? ips.FirstOrDefault(a => a.Contains('.')) ?? ips.FirstOrDefault() : list as string;
                if (string.IsNullOrEmpty(addr) && p.TryGetValue(host, out var h)) addr = h as string;
                if (!string.IsNullOrEmpty(addr) && p.TryGetValue(port, out var n) && int.TryParse(n?.ToString(), out int number) && number > 0)
                    found(new(p.TryGetValue(name, out var label) ? label?.ToString() ?? d.Name : d.Name, addr, number), true);
            };
            dns.Updated += (_, _) => { };
            dns.Removed += (_, _) => { };
            dns.Start();
        }
        catch (Exception) { issue("Network scan unavailable. Enter a DirCon address below."); }
    }
    public void Dispose()
    {
        try { ble?.Stop(); } catch { }
        try { dns?.Stop(); } catch { }
    }
}
#endif

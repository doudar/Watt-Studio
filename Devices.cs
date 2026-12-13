global using System.IO;
using System.Buffers.Binary;
using System.Net.Sockets;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

namespace WattStudio;

record Source(string Name, string Host = "", int Port = 8081, ulong Address = 0,
    BluetoothAddressType AddressType = BluetoothAddressType.Public, int AntId = 0, int AntType = 0)
{
    public string Kind => AntId != 0 ? "ANT+" : Address != 0 ? "BLE" : Host != "" ? "DirCon" : "Demo";
    public string Key => AntId != 0 ? $"ANT+ {AntType}/{AntId}" : Address != 0 ? Address.ToString("X12") : Host != "" ? $"{Host}:{Port}" : Name;
    public string Label => $"{Name} [{Kind}]";
}

static class Power
{
    public static Guid UUID(int n) => new($"{n:x8}-0000-1000-8000-00805f9b34fb");
    public static readonly (Guid Service, Guid Measurement)[] Profiles =
        [(UUID(0x1818), UUID(0x2a63)), (UUID(0x1826), UUID(0x2ad2))];

    public static int? Watts(Guid measurement, ReadOnlySpan<byte> value)
    {
        if (value.Length < 4) return null;
        int pos = 2;
        if (measurement == Profiles[1].Measurement)
        {
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(value);
            if ((flags & 64) == 0) return null;
            if ((flags & 1) == 0) pos += 2;
            for (int i = 1; i <= 5; i++)
                if ((flags & (1 << i)) != 0) pos += i == 4 ? 3 : 2;
        }
        else if (measurement != Profiles[0].Measurement) return null;
        return value.Length >= pos + 2 ? BinaryPrimitives.ReadInt16LittleEndian(value[pos..]) : null;
    }

    public static async Task Ble(Source src, Action<int> sample, Action<string> state, CancellationToken ct)
    {
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(src.Address, src.AddressType).AsTask(ct)
            ?? throw new IOException("Wake the meter and check Bluetooth.");
        foreach (var (service, characteristic) in Profiles)
        {
            var result = await device.GetGattServicesForUuidAsync(service, BluetoothCacheMode.Uncached).AsTask(ct);
            if (result.Status != GattCommunicationStatus.Success) continue;
            try
            {
                foreach (var s in result.Services)
                {
                    var found = await s.GetCharacteristicsForUuidAsync(characteristic, BluetoothCacheMode.Uncached).AsTask(ct);
                    if (found.Status != GattCommunicationStatus.Success) continue;
                    foreach (var c in found.Characteristics)
                    {
                        void Receive(GattCharacteristic sender, GattValueChangedEventArgs e)
                        {
                            using var r = DataReader.FromBuffer(e.CharacteristicValue);
                            var bytes = new byte[r.UnconsumedBufferLength];
                            r.ReadBytes(bytes);
                            if (!ct.IsCancellationRequested && Watts(characteristic, bytes) is int watts) sample(watts);
                        }
                        var mode = c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify)
                            ? GattClientCharacteristicConfigurationDescriptorValue.Notify
                            : GattClientCharacteristicConfigurationDescriptorValue.Indicate;
                        c.ValueChanged += Receive;
                        try
                        {
                            var status = await c.WriteClientCharacteristicConfigurationDescriptorAsync(mode).AsTask(ct);
                            if (status != GattCommunicationStatus.Success) continue;
                            state(characteristic == Profiles[0].Measurement ? "Cycling Power" : "FTMS");
                            while (device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                                await Task.Delay(800, ct);
                            throw new IOException("Bluetooth disconnected.");
                        }
                        finally { c.ValueChanged -= Receive; }
                    }
                }
            }
            finally { foreach (var s in result.Services) s.Dispose(); }
        }
        throw new IOException("No readable power service. Wake the meter or disconnect other apps.");
    }

    public static async Task DirCon(Source src, Action<int> sample, Action<string> state, CancellationToken ct)
    {
        using var client = new TcpClient { NoDelay = true };
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        setup.CancelAfter(15000);
        await client.ConnectAsync(src.Host, src.Port, setup.Token);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 12);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 3);
        using var stream = client.GetStream();
        byte seq = 0;
        Guid selected = Guid.Empty;
        async Task<(byte op, byte id, byte status, byte[] payload)> Read(CancellationToken token)
        {
            byte[] h = new byte[6];
            await stream.ReadExactlyAsync(h, token);
            int length = (h[4] << 8) + h[5];
            if (h[0] != 1 || length > 16384) throw new IOException("Invalid DirCon header.");
            byte[] b = new byte[length];
            await stream.ReadExactlyAsync(b, token);
            if (h[1] == 6 && h[3] == 0 && b.Length >= 16 && new Guid(b.AsSpan(0, 16), true) == selected
                && Watts(selected, b.AsSpan(16)) is int w) sample(w);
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
        var services = await Request(1, []);
        foreach (var (service, characteristic) in Profiles)
        {
            var id = service.ToByteArray(true);
            if (services.AsSpan().IndexOf(id) < 0) continue;
            try
            {
                var chars = await Request(2, id);
                var key = characteristic.ToByteArray(true);
                if (chars.AsSpan().IndexOf(key) < 0) continue;
                selected = characteristic;
                await Request(5, [.. key, 1]);
            }
            catch (InvalidDataException) { selected = Guid.Empty; continue; }
            state(characteristic == Profiles[0].Measurement ? "Cycling Power" : "FTMS");
            while (true) await Read(ct);
        }
        throw new IOException("No compatible DirCon power service.");
    }
}

sealed class Discovery : IDisposable
{
    BluetoothLEAdvertisementWatcher? ble;
    DeviceWatcher? dns;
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
                    found(new(ad.LocalName, Address: e.BluetoothAddress, AddressType: e.BluetoothAddressType), meter);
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

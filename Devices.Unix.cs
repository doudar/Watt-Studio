#if !WINDOWS
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace WattStudio;

// The Unix helper only provides OS device I/O. Filtering, decoding and recording
// use the same C# paths as WinRT and DirCon. One connection owns one helper,
// so an unavailable radio or a reconnect cannot tear down other sensors.
static class SensorHelper
{
    internal sealed record Channel(Guid Service, Guid Id, int Handle, bool Writable, bool Notify, bool Read);
    internal sealed record Message(string Kind, string Text = "", string Name = "", string Address = "",
        int Port = 0, short? Rssi = null, Guid[]? Services = null, Channel[]? Channels = null,
        Guid Id = default, int Instance = 1, string Value = "");

    static readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    static string PathToHelper()
    {
        string root = AppContext.BaseDirectory;
        string file = Path.Combine("sensors", "watt-sensors");
        var path = Path.Combine(root, file);
        if (File.Exists(path)) return path;
        if (OperatingSystem.IsMacOS() && Path.TrimEndingDirectorySeparator(root).EndsWith(".app/Contents/MacOS", StringComparison.Ordinal))
        {
            foreach (var relative in new[] { "../Resources", "../.." })
            {
                path = Path.GetFullPath(Path.Combine(root, relative, file));
                if (File.Exists(path)) return path;
            }
        }
        throw new IOException("Missing sensor helper. Use the complete Watt-Studio application package.");
    }

    internal static async Task Run(string command, string? address, Func<Message, object?> receive, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(PathToHelper())
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add(command);
        if (address != null) start.ArgumentList.Add(address);
        using var process = Process.Start(start) ?? throw new IOException("Unable to start the sensor helper.");
        string? lastError = null;
        process.ErrorDataReceived += (_, line) => { if (!string.IsNullOrWhiteSpace(line.Data)) lastError = line.Data; };
        process.BeginErrorReadLine();
        try
        {
            while (await process.StandardOutput.ReadLineAsync(ct) is string line)
            {
                var message = JsonSerializer.Deserialize<Message>(line, json) ?? throw new IOException("Invalid sensor response.");
                if (message.Kind == "error") throw new IOException(message.Text);
                var reply = receive(message);
                if (reply != null) await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(reply, json));
            }
            ct.ThrowIfCancellationRequested();
            throw new IOException(lastError ?? "Sensor helper disconnected.");
        }
        finally
        {
            // Closing the pipe also disconnects clients when the app exits unexpectedly.
            process.StandardInput.Close();
            using var grace = new CancellationTokenSource(2000);
            try { await process.WaitForExitAsync(grace.Token); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        }
    }
}

static partial class Power
{
    internal sealed record Subscription(int Handle, int Instance, bool Notify, bool Read, bool Poll, bool Data);
    internal static List<Subscription> Subscriptions(SensorHelper.Channel[] channels)
    {
        bool fitness = channels.Any(ch => Fitness(ch.Service));
        var counts = new Dictionary<Guid, int>();
        var plan = new List<Subscription>();
        foreach (var ch in channels.OrderByDescending(ch => Code(ch.Id) == 0x2a63).ThenByDescending(ch => Data(ch.Id)))
        {
            if (!Inspect(ch.Service, fitness) || !Measurement(ch.Service, ch.Id, ch.Writable)) continue;
            bool read = ch.Read && Readable(ch.Id);
            if (!read && !ch.Notify) continue;
            int instance = counts[ch.Id] = counts.GetValueOrDefault(ch.Id) + 1;
            bool poll = read && Code(ch.Id) is 0x2a19 or >= 0x2a6c and <= 0x2a7b;
            plan.Add(new(ch.Handle, instance, ch.Notify, read, poll, Data(ch.Id) || !fitness && poll));
        }
        return plan;
    }

    public static Task Ble(Source src, Action<TelemetryFrame> sample, Action<string> state, CancellationToken ct)
    {
        var decoder = new GattDecoder(src.WheelMm);
        return SensorHelper.Run("connect", src.PeripheralId ?? src.Key, message =>
        {
            switch (message.Kind)
            {
                case "inventory": return Subscriptions(message.Channels ?? []);
                case "disconnected": throw new BleDisconnectedException();
                case "ready":
                    state(message.Text);
                    if (src.Rssi is short dbm && src.AdvertisedAt is DateTimeOffset at)
                        sample(new() { Details = { ["Advertisement RSSI"] = $"{dbm} dBm · scan at {at.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" } });
                    break;
                case "data":
                    sample(decoder.Decode(message.Id, Convert.FromHexString(message.Value), message.Instance));
                    break;
            }
            return null;
        }, ct);
    }
}

sealed class Discovery : IDisposable
{
    readonly CancellationTokenSource stopped = new();
    public void Start(Action<Source, bool> found, Action<string> issue)
    {
        var token = stopped.Token;
        _ = Task.Run(async () =>
        {
            var seen = new Dictionary<string, (short? level, DateTimeOffset at)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                await SensorHelper.Run("scan", null, message =>
                {
                    if (token.IsCancellationRequested) return null;
                    switch (message.Kind)
                    {
                        case "issue": issue(message.Text); break;
                        case "dircon" when message.Port is > 0 and <= 65535 && message.Address != "":
                            found(new(message.Name, message.Address, message.Port), true);
                            break;
                        case "ble" when message.Address != "":
                            bool fitness = Power.Profiles.Any(p => message.Services?.Contains(p.Service) == true);
                            if (!fitness && string.IsNullOrWhiteSpace(message.Name)) break;
                            if (!seen.TryGetValue(message.Address, out var signal))
                                seen[message.Address] = signal = (message.Rssi, DateTimeOffset.UtcNow);
                            // Address marks BLE transport. The full native ID is the
                            // identity and reconnect key, including macOS UUIDs.
                            ulong numeric = ulong.TryParse(message.Address.Replace(":", ""), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out ulong mac) && mac != 0 ? mac : 1;
                            found(new Source(message.Name, Address: numeric, Rssi: signal.level, AdvertisedAt: signal.at)
                                { PeripheralId = message.Address }, fitness);
                            break;
                    }
                    return null;
                }, token);
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) issue(ex.Message); }
        }, token);
    }
    public void Dispose() { stopped.Cancel(); stopped.Dispose(); }
}
#endif

# Watt-Studio 1.3

**WATTS** stands for **W**attage **A**nalysis & **T**rainer **T**esting **S**tudio.

Watt-Studio is a Windows cycling power analyzer. Record up to eight power sources, overlay their readings and measure the difference against a reference meter over any interval.

![Watt-Studio comparing three simulated power meters](docs/dashboard.png)

## Get started

Use 64-bit Windows 10 (version 2004 or later) or Windows 11. [Build from source](#building-from-source) and launch `Watt-Studio.exe`. The published app includes its runtime. Select **Try demo** to explore the graphs without any hardware.

## Opening rides from CrankDelta or MeterScope

Finish any recording and close the old app before connecting the same meters. Watt-Studio reads earlier session CSVs directly. The welcome screen shows **Open CrankDelta ride** or **Open MeterScope ride** for each earlier recordings folder it finds under Documents. **Open CSV** also accepts these files. The original rides and raw logs stay in place. New recordings go to Documents\Watt-Studio\Recordings.

## First ride

1. Wake the power meters by turning the cranks. For DirCon, connect the PC and trainer to the same local network.
2. Click **Add meter** and choose a device. If a Bluetooth meter is missing, enable **Show other BLE devices**. For manual DirCon, enter the hostname or IP and the advertised TCP port. The default is 8081. Give each device a short display name if desired.
3. Repeat for up to eight sources. For ANT+, click **Scan ANT+** and select a meter by device number. You can compare one device over several transports, subject to device limits. If another app has the only available Bluetooth connection, disconnect it first. Hover over a meter's status for details.
4. Check that the meters are live and click **Record**. This starts a fresh timeline for all meters. **Stop & save** ends recording and opens review. **New ride** returns to live preview.
5. Click **Open CSV** to revisit a session. **Try demo** from the welcome screen creates a three-meter simulation. Demo recordings are marked separately.

## Receivers

**Bluetooth**. Use **Receivers** to see your Windows USB Bluetooth radios and the active adapter. Several meters can share this radio. Windows uses one Bluetooth radio at a time across the PC. See [Microsoft Bluetooth FAQ](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-faq).

**Changing Bluetooth receivers**. Finish recording and remove live BLE meters first. Have a wired keyboard or mouse available. Choosing **Switch** prompts for administrator permission and confirmation. This changes the Windows device configuration and disconnects Bluetooth peripherals across applications. Watt-Studio disables the previous radio and enables the selected one. If it starts, choose **Keep receiver** within 25 seconds to leave the new radio enabled and the previous one disabled. On failure, cancellation after switching or timeout, the app attempts to disable the selected radio and re-enable the previous one. A driver error or restart requirement can prevent the change or recovery. If necessary, re-enable the original radio under Bluetooth in Device Manager. Selecting a receiver does not install drivers.

**ANT+**. Plug in a Garmin/Dynastream ANT USB Stick 2 (0FCF:1008) or ANT USB-m (0FCF:1009) with the 64-bit libusb0 driver. Close other software using the stick. From **Add meter**, choose **Scan ANT+**. The app opens the first compatible stick and shares its continuous receive scan across ANT+ meters. The receiver is released after closing the picker and removing the last ANT+ meter. You can record BLE, ANT+ and DirCon together.

Bicycle Power supports direct watts (page 16), wheel torque (17) and crank torque (18). Torque-derived watts use changes in accumulated torque and period. The first torque message establishes a baseline. FE-C trainers use instantaneous watts on page 25. A device sending both profiles may appear twice. Other profiles, including crank torque frequency alone, are unsupported. As with BLE, quiet periods may leave gaps. ANT+ mode sends no calibration or resistance instructions to the sensors.

## Reading the chart

- Select a radio button in the comparison table to change reference. **Difference** plots each other meter minus that reference. Positive values mean the meter reads higher.
- Hover for exact values. Drag across the plot to zoom in and update the table. Right-click to undo the selection. The range controls show the latest minute, latest five minutes or the whole session.
- Graph smoothing uses a trailing average of consecutive available seconds. The table and CSV always use unsmoothed one-second values.
- **Avg W** and **Peak W** use each meter's available one-second averages. **Paired** is the time with readings from both that meter and the reference, in one-second bins. The reference row shows its own time with readings.
- **Δ W** is the mean signed difference for paired seconds. **Δ %** divides this by the reference average over those same seconds. **MAE W** is the mean absolute difference. A dash indicates an unavailable comparison.
- Alignment uses arrival time at the PC. Different transmission delays and built-in meter smoothing may produce short differences during power changes.

## Files

**Recordings folder** opens Documents\Watt-Studio\Recordings. Each ride writes two CSV files with matching names. The main CSV stores UTC, elapsed seconds and one column per meter. Multiple samples in one second are averaged. Missing values are blank. A measured zero remains zero. The last bin can be partial. **Export CSV** saves the current visible range, preserving original timestamps.

The Raw subfolder stores each individual power reading with UTC, elapsed milliseconds and a meter number. Number 1 is the first power column in the main CSV, number 2 the second, and so on. Open the main CSV in Watt-Studio. The raw file is for external analysis.

## Connections

Watt-Studio subscribes to Cycling Power Measurement (1818 / 2A63), falling back to FTMS Indoor Bike Data (1826 / 2AD2). It does not send trainer control commands. Some FTMS devices omit instantaneous power. The app retries dropped connections. Windows discovery uses BLE advertisements and DNS-SD for _wahoo-fitness-tnp._tcp on the local network.

## Building from source

Use the .NET 9 SDK on Windows x64. From the repository root, run the following commands in PowerShell. The first restore needs access to NuGet.

```powershell
dotnet publish .\Watt-Studio.csproj -c Release -o .\publish
.\publish\Watt-Studio.exe
```

## Tests

The self-test uses simulated readings, two local DirCon servers and simulated radio switches. It runs without a connected meter and leaves Windows receiver settings alone. Run it from a scratch folder to keep the example recordings and screenshots together.

```powershell
$exe = (Resolve-Path .\publish\Watt-Studio.exe).Path
$folder = New-Item -ItemType Directory -Force .\artifacts\tests
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -WorkingDirectory $folder.FullName -WindowStyle Hidden -Wait -PassThru
Get-Content .\artifacts\tests\test-result.txt
if ($test.ExitCode -ne 0) { throw 'Watt-Studio self-test failed.' }
```

These optional environment variables enable additional checks.

| Variable | Value | Check |
| --- | --- | --- |
| `WATTSTUDIO_TEST_RIDE` | Full path to an unmodified session CSV | Reopen the recording and compare its export with the original |
| `WATTSTUDIO_ANT_TEST` | `1` | Listen on the ANT+ USB stick and record a short sample if power is available |
| `WATTSTUDIO_SCAN_TEST` | `1` | Scan for nearby BLE and DirCon meters for five seconds |

## License

Watt-Studio is available under the [MIT License](LICENSE). See [Notices](Notices) for runtime licenses and third-party notices.

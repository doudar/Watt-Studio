# Watt-Studio

**WATTS** stands for **W**attage **A**nalysis & **T**rainer **T**esting **S**tudio.

Watt-Studio is a cycling and running recorder and activity analyzer for the web, Windows, macOS and Linux. Record up to eight sensors, overlay their readings and measure the difference against a reference meter over any interval.

**[Open Watt-Studio in your browser](https://doudar.github.io/Watt-Studio/)** · [Save the offline web app](https://github.com/doudar/Watt-Studio/releases/latest/download/Watt-Studio.html) · [Download the desktop app](https://github.com/doudar/Watt-Studio/releases/latest)

![Watt-Studio comparing three simulated power meters](docs/dashboard.png)

## Use the web app

Open [Watt-Studio](https://doudar.github.io/Watt-Studio/) and choose **Explore demo** to compare three simulated power meters. Try **Analysis** to find a dropout and measure the differences. A larger screen works best for detailed analysis.

If Pages opens a blank tab, try the [alternate page](https://doudar.github.io/Watt-Studio/launch.html) or [download Watt-Studio.html](https://github.com/doudar/Watt-Studio/releases/latest/download/Watt-Studio.html) from GitHub Releases. Open the saved file directly in your browser. Import, comparison and export work without a connection. Online map tiles still require internet access. Browser permissions for Bluetooth may differ for local files.

- Choose **Import files** or drop FIT, GPX or Watt-Studio CSV files onto the page. Select a CSV alongside its matching file from the `Telemetry` folder to include heart rate, cadence and other channels. You can also open a complete Watt-Studio session ZIP. The web limit is 128 MB per selection, including expanded session data.
- We recommend desktop Chrome for live recording. Other browsers and mobile devices show a dismissible **Browser support** notice. If Web Bluetooth is unavailable, **How to record live** explains your options. File comparison and the demo remain available.
- For live measurements, choose **Record via Bluetooth**. Use **Add sensor** once per device and grant access in the browser picker. Keep the screen awake and the tab visible during recording. **Stop** ends capture. Choose **Download ZIP** to save the recording with all channels and raw packets. You can return from **Review recording** to download the ZIP.
- If **Add sensor** opens no picker, check that Bluetooth is on, a receiver is enabled and the browser allows this site to use Bluetooth. On Windows, check **Device Manager → Bluetooth** if the built-in adapter was disabled or a USB receiver was unplugged. Return to the tab and try **Add sensor** again. If the picker opens but your sensor is missing, wake the sensor, disconnect it from other apps and try **Show all BLE devices**.
- The browser processes activity files and sensor data locally. Export before leaving or reloading the tab. The optional OpenStreetMap background requests street tiles online. For ANT+, DirCon, or Windows receiver management, use the desktop app.

## Get started on desktop

Choose your installer from the [latest release](https://github.com/doudar/Watt-Studio/releases/latest). Downloads appear as each platform passes its checks. If yours is still building, check [earlier releases](https://github.com/doudar/Watt-Studio/releases). Each package includes the .NET runtime. Choose **Try a demo ride** to explore the graphs without hardware.

| System | Installer | Setup |
| --- | --- | --- |
| Windows 10 version 2004 or later and Windows 11, x64 | `win-x64.msi` | Installs for your account and adds a Start menu shortcut. On the last screen, choose **Start Watt-Studio** or **View the README**, or both, then click **Finish**. |
| macOS, Apple Silicon or Intel | `osx-arm64.pkg` or `osx-x64.pkg` | Installs in Applications. Allow Bluetooth and local network access for sensor discovery. |
| Debian or Ubuntu desktop, x64 | `linux-x64.deb` | Use `sudo apt install ./Watt-Studio-*-linux-x64.deb` in the download directory. Bluetooth uses BlueZ. The desktop requires X11 or XWayland. |

Current packages have no publisher certificate. The macOS app has an ad hoc signature and is not notarized. The operating system may warn or block installation. Verify the installer against the published `SHA256SUMS.txt` before installing.

### Update the desktop app

Watt-Studio checks GitHub for the latest stable release when you open it. The check runs in the background and sends no ride or sensor data. Choose **Updates** next to the app name to check again. You can keep using the app offline.

1. Review **Release notes** or choose **Later** to hide the banner. If the installer for your system is still building, choose **View release** to see the available downloads or **Check again** later.
2. Choose **Download update**. Watt-Studio checks the file size and SHA-256 against the GitHub release, then checks the file again before opening it.
3. Save your work and choose **Open installer**. On Windows, confirm **Close and install**. On macOS and Linux, quit Watt-Studio before continuing in the installer. If setup doesn't open, choose **Show folder** to find the package.

Update controls are unavailable while recording. Stop and save the ride first. Installation always requires your action.

## Configure the dashboard

Use the pane count dropdown above the charts on the dashboard or in Compare. Choose **1 pane** and **Power (W)** for a full-height power chart. To see heart rate underneath, choose **2 panes** and select **Heart rate (bpm)** in the lower pane. Drag across either chart to inspect the same interval in both. **Make primary** moves a field to the top and uses it for the comparison table, analysis and exports.

Clear **Show** on a sensor card to hide that sensor across all panes and reports. Check it again to restore the sensor. Recording continues for every sensor. In **Analysis**, open **Sensors** to review which sources will appear in your PDF, HTML and event exports. If you hide the reference, check the newly selected reference before saving.

Open **Fields** above the cards to choose channels globally, or **Fields** on a sensor to override individual settings. **Details** shows the live sample age, rate, longest gap and notification bytes. Field presets include source exceptions, so use consistent sensor names between tests.

![Sensor-specific display rules](docs/overrides.png)

Choose **Analyze recording** after saving a desktop test or **Review recording** after stopping a browser recording. Imported files open in the comparison window. Choose a metric, select the reference sensor and drag over the chart to limit the report to an interval. Open **Analysis** to check the limits and add **Test notes**.

- **Save PDF report** creates a printable, multi-page report with comparison graphs, individual sensor results, signal quality and the test settings.
- **Save HTML report** creates one offline file with scalable graphs and data tables. Both formats use your sensor colors and unsmoothed readings. They work on desktop and in the browser without uploading the ride.
- **Events CSV** saves every flagged interval and the readings at its start. Reopen the file with **Import files** in the browser or **Open CSV** on desktop to review the event list. For charts or a new analysis, open the original activities. Use **Export selection** in the comparison window to save the aligned readings.

GPS reports show separation and path-length differences without exporting coordinates. Power reports include best efforts, energy and time in FTP zones for timed activities. See the [report guide](docs/Testing.md#comparison-reports) for the chart definitions.

![Test summary for simulated data](docs/results.png)

See the [testing guide and 50 ranked features](docs/Testing.md) for a walkthrough, shortcuts, calculations and limits.

## Compare FIT, GPX and Watt-Studio recordings

Choose **Choose files…** on the welcome screen or **Compare files** in the header. Select multiple files at once or use **Add files**. You can also drop files into the comparison window. Analysis and track drawing work offline. An optional online street layer is available.

![Running power comparison with two simulated recordings](docs/activities.png)

### Pair activities

- Choose a metric above the chart and select a reference with the circle beside a file. Each card shows its matching field. Change that field to compare channels with the same units, even when their names differ.
- Use the duplicate icon on a card to compare two channels in one file. For example, select **Running power**, duplicate the watch file and choose the Connect IQ power field on the second card.
- Recordings that overlap start aligned by UTC. Otherwise the app lines up their first samples. Use the alignment menu to switch between clock time, elapsed time and point order. A file without complete timestamps requires point order, which compares sample indices and cannot establish simultaneous readings.
- To compensate for clock delay, use **Match current signal** in the alignment menu. It compares changes over five seconds, tests shifts up to 90 seconds in either direction, and skips ambiguous or weak matches. Review the offsets before interpreting differences. Power with distinct intervals works best. You can also type an offset and press Enter. Positive values move the file later. The same offset applies across metrics. Switching alignment modes resets offsets.
- Drag over the graph to compare an interval. Switch metrics to inspect the same interval. **Difference** shows each value minus its reference. The table uses unsmoothed samples. **Paired** counts bins with both readings. Missing data stays blank. **Last** is the last available value in the selected range.
- **Export selection** saves aligned values for the current metric to CSV, including the individual source fields. GPS exports include coordinates and separation in metres. These analysis exports differ from live recording CSVs and can contain sensitive location data.

### Supported data

| Metric | How Watt-Studio reads it |
| --- | --- |
| Heart rate | Recorded beats per minute, including GPX heart rate extensions |
| Power | Recorded cycling watts, GPX power extensions and Watt-Studio recording columns |
| Cadence | Cycling RPM and running steps per minute. FIT run cadence includes fractional strides and is doubled. GPX run cadence of up to 120 from a generic cad or cadence tag is treated as strides unless explicitly marked spm. |
| Elevation | Enhanced FIT altitude when available, otherwise altitude or GPX elevation in metres |
| Distance | Cumulative kilometres. When no distance is recorded, the app sums distances between GPS fixes within each segment. |
| GPS tracks | Offline track overlay with zoom, pan and paired position separation in metres |
| FIT developer fields | Numeric record channels including Connect IQ fields appear in the metric menu with their declared units. The developer field table also shows summary values and text, up to 1,000 entries per non-chart field. |
| Running power | Native power in running sessions and recognized running-power extensions. An explicit running-power field can supply missing native values. Other watt fields can be paired manually. |

For Polar, COROS, Garmin and Wahoo watches, choose an activity export containing the original metrics. FIT is preferable when GPX omits extensions. The app reads the fields the exporter includes. It does not estimate power from speed or connect to a watch account.

### GPS comparison

![Two simulated GPS tracks following Manhattan streets beside Central Park on OpenStreetMap](docs/routes.png)

The simulated route follows Fifth Avenue and loops through Manhattan’s Upper East Side. Map data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright).

Choose **GPS tracks** in the primary pane to overlay the courses. Use the checkboxes to show or hide individual tracks. Turn on **OpenStreetMap** for the street background shown above. This requests tiles for the visible area, which reveals the approximate location and your IP address to the tile provider. Tiles are cached locally.

Scroll to zoom, drag to pan, and right-click to reset. Hover near the route for the paired positions. **Separation** charts the distance between corresponding fixes. Select an interval on this chart and return to **Tracks** to inspect the route segment. You can also display **GPS separation** in a lower pane alongside another metric. On untimed tracks, separation compares point order only.

### File limits

Compare up to eight sources. Each column of a native recording CSV counts as a source. The importer accepts uncompressed files up to 128 MB, up to 500,000 points per source, and a comparison span up to seven days. Timed samples are grouped into one-second bins. Within a bin, scalar readings are averaged, and distance and position use the last measurement. FIT workout instructions without activity records cannot be plotted.

## Opening earlier recordings

Choose **Open earlier ride** on the welcome screen to browse recordings from previous versions. This option appears when Watt-Studio finds an earlier recordings folder under Documents. If it finds both folders, choose the one to browse. **Open CSV** also accepts these files. The original rides and raw logs stay in place. New recordings go to `Documents/Watt-Studio/Recordings`.

## First ride

1. Wake the power meters by turning the cranks. For DirCon, connect the PC and trainer to the same local network.
2. Click **Add sensor** and check all the devices you want to connect. You can mix BLE, ANT+ and DirCon devices, up to eight sources in total. Choose **Scan ANT+** to find sensors by device number. If a Bluetooth sensor is missing, enable **Show other BLE devices**. For manual DirCon, enter the hostname or IP and the advertised TCP port, then click **Add to list**. The default port is 8081.
3. Each selected row has its own optional display name and wheel circumference. Click **Connect** once to start all selected sensors. You can compare a device over several transports, subject to device limits. If another app has the only available Bluetooth connection, disconnect it first. Hover over a sensor's status for details.
4. Check that the meters are live and click **Record**. This starts a fresh timeline for all meters. **Stop & save** ends recording and opens review. **New ride** returns to live preview.
5. Click **Open CSV** to revisit a session. **Try a demo ride** from the welcome screen creates a three-meter simulation. Demo recordings are marked separately.

## Diagnose Bluetooth power drops

Add your pedals over Bluetooth and confirm that watts appear. If you have a Bluetooth heart rate strap or another meter, add it too. Choose **Record**, pedal steadily and open **BLE drops** on the pedal card. The tool runs automatically, even with its window closed. It distinguishes reported disconnects from gaps of at least three seconds between power readings. A measured zero counts as data.

Choose **Save report** for a text file you can share. **Stop & save** also puts a report for all Bluetooth sensors in `Recordings/Diagnostics` on desktop. In the browser, choose **Stop** and **Download ZIP** to keep the `Diagnostics` folder. The [pedal test guide](docs/Testing.md#diagnose-bluetooth-power-drops) explains the evidence and what to try next.

## Sensor colors

Click the color square beside a sensor or activity in live preview, ride review or comparison. Choose one of eight presets or enter a custom hex color such as `#008866`, then select **Apply**. **Default** restores that source’s original color. The first three defaults are red, blue and yellow. Light traces have a darker outline and matching dark labels.

The same color follows each source across fields, charts and GPS tracks. Watt-Studio remembers custom colors by source name on this computer or in this browser. Use distinct names to keep devices separate. If local storage is unavailable, choices last for the current session. Colors are display settings and do not change recorded or exported data.

## Receivers

On macOS and Linux the system selects the Bluetooth adapter. The app bundles a sensor helper for CoreBluetooth or BlueZ and local network discovery. You do not need a separate Python installation.

**Windows Bluetooth**. Use **Receivers** to see your Windows USB Bluetooth radios and the active adapter. Several meters can share this radio. Windows uses one Bluetooth radio at a time across the PC. See [Microsoft Bluetooth FAQ](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-faq).

**Changing Windows Bluetooth receivers**. Finish recording and remove live BLE meters first. Have a wired keyboard or mouse available. Choosing **Switch** prompts for administrator permission and confirmation. This changes the Windows device configuration and disconnects Bluetooth peripherals across applications. Watt-Studio disables the previous radio and enables the selected one. If it starts, choose **Keep receiver** within 25 seconds to leave the new radio enabled and the previous one disabled. On failure, cancellation after switching or timeout, the app attempts to disable the selected radio and re-enable the previous one. A driver error or restart requirement can prevent the change or recovery. If necessary, re-enable the original radio under Bluetooth in Device Manager. Selecting a receiver does not install drivers.

**ANT+**. Plug in a Garmin/Dynastream ANT USB Stick 2 (0FCF:1008) or ANT USB-m (0FCF:1009) and use the Garmin 64-bit libusb0 driver on Windows. Linux uses libusb-1.0 and requires access to the USB device. On macOS install libusb with Homebrew for ANT+ support. Close other software using the stick. From **Add sensor**, choose **Scan ANT+**. The app opens the first compatible stick and shares its continuous receive scan across ANT+ meters. The receiver is released after closing the picker and removing the last ANT+ meter. You can record BLE, ANT+ and DirCon together.

Bicycle Power supports direct watts (page 16), wheel torque (17) and crank torque (18). Torque-derived watts use changes in accumulated torque and period. The first torque message establishes a baseline. FE-C trainers use instantaneous watts on page 25. A device sending both profiles may appear twice. Additional profiles include heart rate, speed, cadence and combined speed/cadence. Crank torque frequency alone is unsupported. As with BLE, quiet periods may leave gaps. ANT+ mode sends no calibration or resistance instructions to the sensors.

## Reading the chart

- Select a radio button in the comparison table to change reference. **Difference** plots each other meter minus that reference. Positive values mean the meter reads higher.
- Hover for exact values. Drag across the plot to zoom in and update the table. Right-click to undo the selection. The range controls show the latest minute, latest five minutes or the whole session.
- Graph smoothing uses a trailing average of consecutive available seconds. The table and CSV always use unsmoothed one-second values.
- **Avg W** and **Peak W** use each meter's available one-second averages. **Paired** is the time with readings from both that meter and the reference, in one-second bins. The reference row shows its own time with readings.
- **Δ W** is the mean signed difference for paired seconds. **Δ %** divides this by the reference average over those same seconds. **MAE W** is the mean absolute difference. A dash indicates an unavailable comparison.
- Alignment uses arrival time at the PC. Different transmission delays and built-in meter smoothing may produce short differences during power changes.

## Files

**Recordings folder** opens `Documents/Watt-Studio/Recordings`. Keep the session files and subfolders together. The main CSV stores UTC, elapsed seconds and one column per meter. Multiple samples in one second are averaged. Missing values are blank. A measured zero remains zero. The last bin can be partial. **Export CSV** saves the current visible range, preserving original timestamps.

The Telemetry subfolder holds a corresponding JSONL file with all other one-second measurements, units and sensor details, including hidden fields. Reopening the original CSV automatically reads the matching telemetry. If this file is absent, only the original power columns are available. Use **Export CSV** for a standalone table of all recorded fields or a power-only file. Only the power-only format and original session CSVs are suitable for opening as native recordings.

The Raw subfolder includes a packet CSV of sensor payload bytes and any individual RR intervals. Another CSV stores each individual power reading with UTC, elapsed milliseconds and a meter number. Number 1 is the first power column in the main CSV, number 2 the second, and so on. Open the main CSV in Watt-Studio. The raw file is for external analysis.

## Connections

Watt-Studio can subscribe to multiple measurements from a device. Supported BLE data includes Cycling Power, heart rate, CSC, running speed and cadence, battery, FTMS bike, treadmill, rower, cross trainer, stair and step climbers, environmental measurements and Location and Speed. Enter the wheel circumference when adding a wheel sensor. Left/right watts are derived when the device identifies a balance side and supplies total power. Device support varies. Unknown notifications from supported fitness devices are inspectable as bytes. Undocumented vendor-specific protocols are not automatically converted into measurements. It does not send trainer control commands. Some FTMS devices omit instantaneous power. The app retries dropped connections. Discovery uses BLE advertisements and DNS-SD for `_wahoo-fitness-tnp._tcp` on the local network.

## Building from source

The Avalonia desktop app shares its UI, sensor decoders, recorder, importers, analysis and reports between operating systems. Windows uses WinRT for Bluetooth. The macOS and Linux builds use a bundled Bleak and zeroconf process for device I/O.

Install the .NET 9 SDK and run the following from the repository root on the target OS. NuGet access is required on the first build.

```sh
dotnet publish Watt-Studio.csproj -c Release -o artifacts/publish
```

On macOS and Linux, also install Python 3.12 with venv, and run `python3.12 packaging/sensors/build.py --output artifacts/publish/sensors` before using hardware. On Linux, install binutils for PyInstaller. Launch `Watt-Studio` or `Watt-Studio.exe` in the publish directory. For macOS Bluetooth access, build the app bundle using the macOS packaging script so it contains the permission descriptions.

### Build the browser version

Use the .NET 9 SDK from the repository root. The first command installs the WebAssembly build tools for that SDK.

```sh
dotnet workload install wasm-tools --skip-manifest-update
dotnet publish Browser/Watt-Studio.Browser.csproj -c Release -o artifacts/web
python -m http.server 8080 --bind 127.0.0.1 --directory artifacts/web/wwwroot
```

Open [localhost](http://127.0.0.1:8080/). Use HTTPS for remote hosting. The server only needs to serve the published static files, including `_framework`. No .NET runtime is required on the server.

## Continuous integration and releases

The [GitHub Actions workflow](.github/workflows/ci.yml) tests branch pushes and pull requests on Windows, Linux, both Mac architectures and the browser. Desktop jobs run the headless checks and build self-contained installers. The browser job tests simulated Bluetooth devices and runs the published site under the project URL path in headless Chrome. The [Windows](packaging/windows/build.ps1), [Linux](packaging/linux/build.sh) and [macOS](packaging/macos/build.sh) scripts are also usable on their respective hosts.

A push or manual run on `main` reserves one version tag for the commit. Windows, Linux, Intel Mac, Apple Silicon Mac and the browser build and test independently. The first successful platform publishes the release. Each subsequent platform adds its download to that release and refreshes `SHA256SUMS.txt`. If a job fails or a runner is unavailable, rerun the failed jobs to fill in missing downloads. Existing installers and HTML files stay intact. Other branches and pull requests only produce temporary workflow artifacts.

The browser tests alone gate the GitHub Pages deployment. The release becomes **Latest** when the standalone web app is available for the current commit, keeping the offline download link working. Only the version and publishing jobs can write repository contents. Only the Pages deployment job receives Pages and OIDC write permissions.

The Pages build embeds scripts, compressed WebAssembly resources, fonts and notices in one HTML file. The same file ships in the GitHub Release with its checksum. CI tests it over HTTP and directly from disk with networking disabled. After deployment, a read-only job opens the public URL in Chrome, checks the commit and waits for the splash to disappear before testing the demo, imports, PDF and HTML reports, and CSV downloads.

The first tag uses the project version. The next release increments the patch number of the highest stable `vX.Y.Z` tag. Raise `Version` in `Watt-Studio.csproj` to start a new minor or major series. A rerun reuses the tag for that commit.

## Tests

With Node.js 22 and Chrome installed, test the web publish output using the following commands.

```sh
npm ci --prefix Browser/tests --ignore-scripts
node --test Browser/tests/bluetooth.test.mjs
node --test scripts/release.test.mjs
node Browser/tests/startup.mjs artifacts/web/wwwroot
node Browser/tests/smoke.mjs artifacts/web/wwwroot
node Browser/tests/package.mjs artifacts/web/wwwroot artifacts/pages
node Browser/tests/smoke.mjs artifacts/pages/index.html local
```

The self-test generates paired FIT and GPX files with a known clock delay, GPS fixes and a scaled developer field. It also uses simulated readings, local DirCon servers, simulated BLE and ANT+ messages, synthetic map responses, comparison analysis and simulated radio switches. It runs without a connected meter and leaves Windows receiver settings alone. With PowerShell 7, use the following commands. Each self-test creates an isolated directory under `artifacts/tests` for example recordings and screenshots.

```powershell
./scripts/self-test.ps1 -PublishDir ./artifacts/publish
./scripts/version.tests.ps1
```

These optional environment variables enable additional checks.

| Variable | Value | Check |
| --- | --- | --- |
| `WATTSTUDIO_TEST_RIDE` | Full path to an unmodified session CSV | Reopen the recording and compare its export with the original |
| `WATTSTUDIO_ANT_TEST` | `1` | Listen on the ANT+ USB stick and record a short sample if power is available |
| `WATTSTUDIO_SCAN_TEST` | `1` | Scan for nearby BLE and DirCon meters for five seconds |
| `WATTSTUDIO_MAP_SCREENSHOT` | `1` | Load OpenStreetMap tiles for the simulated route and save `routes-osm.png` in the test folder |

## License

Watt-Studio is available under the [MIT License](LICENSE). The [Garmin FIT SDK](https://www.nuget.org/packages/Garmin.FIT.Sdk/21.214.0) is a separate dependency governed by its [own terms](Notices/Garmin-FIT-SDK.txt). See [Notices](Notices) for runtime licenses and third-party notices.

# Watt-Studio • Sensor testing guide

## A first comparison

1. Choose **Try a demo ride**, or add a reference meter and the device under test. Start with power, heart rate and cadence. A different available field can appear automatically for a sensor that provides none of those.
2. Open **Fields** on the dashboard to choose channels globally. Each sensor card has its own **Fields** control. **Auto** follows the global choice. **Show** and **Hide** override it for that sensor. Search by name or unit. **All auto** removes overrides for matching fields. Save the configuration as a named preset to repeat the test. Live and imported fields have separate display settings.
3. Choose the pane count above the charts, then select a metric in each pane. Use **1 pane** and **Power (W)** for a full-height power chart. The number of panes available follows the fields you have enabled. Picking a metric already on screen swaps the two panes. **Make primary** brings a lower pane to the top. Choose a reference, then move the pointer or drag an interval on any chart to line up the others. Scroll to reach additional panes in a small window.
4. Press **Record**, perform the test and choose **Stop & save**. Hidden fields still record. Choose **Analyze recording** for detailed comparisons or **Compare files** to combine recordings with FIT and GPX files.
5. Check clock alignment and the reference before interpreting errors. Select **Analysis**, set limits appropriate for the test and inspect any flagged intervals. Save the PDF or HTML report and export the event table if needed. A pass rate describes the selected data and thresholds. It cannot establish the accuracy of the reference meter.

## Diagnose Bluetooth power drops

1. Wake the pedals and use **Add sensor** to connect over BLE. For a comparison, connect a BLE heart rate strap or trainer to the same computer. A second sensor is optional. On desktop, you can also record ANT+ power from the same pedals if supported.
2. Wait for watts and choose **Record**. Pedal steadily until a drop occurs. Keep the browser tab visible and the computer awake. Use **Reconnect** in the browser if needed. Desktop retries automatically.
3. Open **BLE drops** on the pedal card during the ride or just after stopping. Match the elapsed time in the timeline to the drop you noticed. Each sensor number follows the card order, starting at 1.
4. Choose **Save report** to share a snapshot for that sensor. Repeat the ride with one change at a time and compare the results.

| Observation | What to check next |
| --- | --- |
| A disconnect followed by a reconnect | The Bluetooth connection ended. Move the receiver closer, repeat, then try closing other apps that connect to the pedals. |
| Two BLE sensors disconnected within two seconds of each other | Check the shared receiver and computer sleep settings. Try another receiver or computer. |
| Another BLE sensor sent data during the gap | The receiver was still getting some readings. Compare the pedals on another receiver or over ANT+ during the same interval. |
| The pedals sent other data, unreadable power packets or unavailable watts | Check pedal firmware and compare with a second recorder. If the crank counter advanced, the pedals counted revolutions between readings. |
| The sensor sent 0 W | Check cadence and whether you were coasting. Repeated zeros under load are worth comparing with a second power meter. |
| The browser dropped queued packets | Repeat with the tab visible, then try desktop. This is a loss in the recording software. |

The gap clock starts with the first valid power measurement. It includes a gap still open at stop. Three seconds is a screening threshold. Slow updates and sensor sleep can also produce gaps. Battery readings can predate the ride. The 15% reminder is a prompt to try a fresh battery or charge. Desktop signal strength, when available, comes from discovery only. Neither a scan value nor a gap proves interference or hardware failure.

Changing sensors in preview or pressing **Record** starts a new timeline. The window shows the latest 25 events. The text file keeps the latest 250 completed events per sensor plus any open gap, with totals for the entire session. It contains timestamps and sensor numbers and omits device names, addresses, serial numbers, routes and raw packets. The full recording can include sensitive data. Share just the text file when possible.

Find the automatic report in the **Diagnostics** folder beside the saved session CSV or inside the downloaded ZIP. Open the text file directly. Reopening a recording CSV alone cannot reconstruct connection events.

## Comparison reports

Use **Show** on each card to include or exclude a sensor from all panes without changing its field settings. In **Analysis**, **Sensors** lists the sources that can supply the primary metric. Changes there also update the comparison charts. Hiding the reference selects another visible source. Keep at least one sensor selected for a report.

Choose **Save PDF report** or **Save HTML report** in **Analysis**. Saving applies edited thresholds and includes the text from **Test notes**. Each file covers the primary metric, visible sources and selected range. Use **Reset range** to include the full test. Both formats work offline.

- **Aligned readings** overlays the original comparison values after offsets. A blank segment indicates missing readings. The graphs use unsmoothed data even when the on-screen chart is smoothed. Long traces retain the endpoints and minimum and maximum of each display interval.
- **Difference from reference** shows the sensor reading minus the reference. Positive values mean the sensor reads high. The shaded band follows the greater of your absolute tolerance and the percentage of the reference magnitude. Orange marks above the graph locate flagged events, including gaps, spikes and unexpected zeros.
- **Sensor vs reference** plots pairs against a line of equality. **Bland-Altman** plots the difference against each pair's mean. The solid line marks the mean difference and the dashed lines mark the 95% limits of agreement when there are at least two pairs. Points that occupy the same drawing location can overlap. Every valid pair counts in the statistics.
- **Power profile** covers timed readings in watts. Peak windows require uninterrupted readings. In point-order comparisons the app cannot infer durations, work or time in zones.
- **GPS separation** compares distances between matched positions. Path length differences use common endpoints. The reports omit coordinates and map tiles.

PDF and HTML reports show up to 100 events in time order. Use **Events CSV** to save every flagged interval. Open the CSV in Watt-Studio to review the list without changing the current comparison. Start and last are inclusive. The two readings come from the start of the event. A blank means the reading was missing, while a zero is a measurement. Open the original activities to inspect the charts or change the thresholds.

Review sensor names, timestamps, test notes and health data before sharing reports.

## Ten rounds of prioritization

The table records the decision from each round and the resulting implementation priorities. Within each group, the leftmost feature comes first.

| Round | Decision | Ranked features |
| --- | --- | --- |
| 1 | Keep collection independent of the display. Give each unit its own scale. | **1** Searchable field inventory with units • **2** Capture hidden data • **3** Global visibility • **4** Per-source exceptions and inheritance • **5** Time-linked charts |
| 2 | Require unambiguous pedal-side information. Keep altitude separate from accumulated climbing. | **6** Left/right power and balance with provenance • **7** Heart rate, contact and RR intervals • **8** Wheel speed and cadence with rollover handling and wheel size • **9** Battery level • **10** Extended fitness machine data |
| 3 | Keep device identity and original bytes available when a value is unfamiliar. | **11** Device and notification inspector • **12** Multi-service DirCon • **13** Expanded ANT+ fitness profiles • **14** Location and environment channels • **15** Running speed and cadence |
| 4 | Preserve fields that appear late. Measure gaps without assuming their cause. | **16** Late field discovery • **17** All-field CSV • **18** Whole-session reopen • **19** Age and stale indications • **20** Sample frequency and longest inter-arrival gap |
| 5 | Make network maps opt-in. Exclude hidden tracks from the view. | **21** File-level field filtering • **22** Per-track visibility • **23** OpenStreetMap overlay and offline fallback • **24** Track length difference over paired bounds • **25** Start and finish markers |
| 6 | Show whether a test meets its limits before interpreting correlation. | **26** Adjustable absolute and relative tolerances • **27** Root mean square error • **28** 95th percentile absolute error • **29** Agreement limits • **30** Pearson correlation |
| 7 | Use the reference to distinguish missing samples and suspicious zeros from legitimate stops. | **31** Missing fraction • **32** Longest reference-covered gap • **33** Unexpected zeros • **34** Isolated error spikes • **35** Drift in bias |
| 8 | Connect findings to their intervals. Require contiguous data for sustained efforts. | **36** Jump to findings • **37** Scatter with identity line • **38** Bland–Altman plot • **39** Bias by reference range • **40** Best sustained power |
| 9 | Include context and limits in shareable results. | **41** Recorded work in kJ • **42** Time in six configurable-FTP zones • **43** Event CSV • **44** Test notes • **45** Printable HTML report |
| 10 | Keep convenience features and deeper diagnostics accessible on demand. | **46** BLE advertisement signal strength • **47** Saved field presets • **48** Keyboard shortcuts • **49** Drop files on the main window • **50** Raw packet CSV |

**Must-have** covers 1–23. **High priority** covers 24–36. **Advanced** covers 37–45. **Nice to have** covers 46–50.

## Reading the measurements

- The recorder uses one-second bins based on arrival at the computer. Missing values stay blank. A real zero counts. Distance, GPS and battery use the last reading in a bin. RR averages include every interval received. Raw packets preserve individual RR intervals in order.
- For supported balance readings the app derives side watts by multiplying total power by the indicated share. An unreferenced BLE balance cannot establish left versus right. An estimate from balance is sensitive to the meter’s rounding.
- A field's rate is the number of sample intervals divided by elapsed time between first and last samples. Rare updates can be normal for battery or environmental data. BLE RSSI describes the advertisement observed during discovery.
- For power, initial settings are 5 W or 2%, a 40 W threshold for unexpected zeros, a 50 W spike threshold and FTP of 250 W. Customize these before testing. The events list previews up to 10,000 findings. CSV includes every event.
- Error is source minus reference. Tolerance uses the larger of the absolute threshold and the relative threshold times absolute reference magnitude. Error statistics use only paired observations. Limits of agreement use mean error ± 1.96 sample standard deviations. Correlation is undefined for a constant series.
- Missing fraction uses bins with reference data as the denominator. A gap can reflect transmission, pauses, a lower sampling rate or alignment. Drift compares the last third’s bias with the first third’s. Inspect jumps and zeros before drawing conclusions.
- Work sums available watt-seconds and divides by 1,000. Partial bins count as one second. Missing readings contribute no work or zone time. Best efforts require full contiguous windows. Time-based power measures require timestamped data.

## Maps and files

Open **GPS tracks** and turn on **OpenStreetMap** to show the street layer. Scroll to zoom, drag to pan and right-click to fit. A circle marks the first visible fix and a square marks the last. Turning the layer on sends tile requests for the visible area and your IP address to OpenStreetMap. Local route drawing remains available without internet. Tiles are cached under the system’s local application data directory in `Watt-Studio/OSM`. Map data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright). See the [tile usage policy](https://operations.osmfoundation.org/policies/tiles/).

Open the original session CSV with its matching `Telemetry` subfolder to review all channels and sensor details. For a single file, choose **Export CSV → All fields**. Reopen it in Watt-Studio to compare the recorded measurements by sensor, or open it in a spreadsheet. The `Raw` directory contains individual watts and packet data. Files may include location, device identifiers and health information. Review before sharing.

| Shortcut | Main window |
| --- | --- |
| Ctrl+N | Add sensor |
| Ctrl+R | Start or stop recording |
| Ctrl+F | Global fields |
| Ctrl+O | Open recording |
| Ctrl+I | Compare files |
| Ctrl+E | Export visible interval |

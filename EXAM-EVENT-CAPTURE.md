# Capture live exam events for §5

The Windows client sends structured exam events to the existing `http://localhost:5000/telemetry` receiver. Start the Docker container that serves that endpoint and confirm its port is published on the same Windows machine as SEB. The receiver gets the usual telemetry envelope. Its `event` field contains the event type and its `data` field contains the complete §5 JSON record.

Focus monitoring also samples the active window every 500 ms. The ordinary SEB client log records when a focus event was captured and when the telemetry receiver acknowledged it with HTTP 2xx. In Docker, search for `event published: focus_change` to distinguish it from a generic `log` event containing a diagnostic message.

Peripheral inventory runs on a separate worker from the shared event queue. For a peripheral test, the ordinary client log reports `Peripheral inventory ready` after the first successful scan, `Captured peripheral_change` when SEB detects a device change, and `Docker receiver accepted peripheral_change` when the HTTP request succeeds.

## Build

On Windows, open `SafeExamBrowser.sln` in Visual Studio with the .NET Framework 4.8 SDK and targeting pack, and restore the solution's NuGet packages. The capture code is part of `SafeExamBrowser.Client` in the main solution.

For an updated installer, select **Release | x64** and build **SafeExamBrowser.Client**, **SafeExamBrowser.Runtime**, and **Setup**. Install the newly generated `Setup/bin/x64/Release/Setup.msi` on the test machine. The **SetupBundle** project is for packaging a separate installer executable.

For a local run from the build output, select **Debug | x64**, build the client and runtime, and launch the built `SafeExamBrowser.exe` with a test configuration.

## Trigger the events

| Event | Action in a local test session | What to check |
| --- | --- | --- |
| Focus change | Use a local test configuration with **Kiosk mode: None** so a second application can stay in the foreground. Switch to that window and then return to SEB. Repeat with at least 10 seconds away. | A departure at `warning`, a threshold record at `suspicious` for a prolonged loss, and a return with `duration_ms`. |
| Peripheral change | Start with a USB webcam or storage device connected. After the quiz loads, wait at least ten seconds for the initial inventory, then disconnect the device. Leave it disconnected for at least five seconds before reconnecting it. Safely eject storage devices before unplugging. | The removal and return have the same session-scoped `device_id`. A removal starts at `suspicious`; reconnection is `info`. |
| Connectivity change | In a local exam that can continue offline, disconnect all active network links, wait several seconds, and reconnect. | The recovery record has `outage_duration_ms`. It is `warning` unless there was a separate `suspicious` event during the outage. |
| Clipboard action | In the Configuration Tool, set **Security → Clipboard Policy → Block** for a local test. With SEB in the foreground, press **Ctrl+C**, **Ctrl+X**, and **Ctrl+V**. | `clipboard_action` records with `operation` set to `copy`, `cut`, or `paste`, and `blocked: true`. |
| Restricted shortcut | Disable Print Screen in the test configuration. Press and release Print Screen six times in five minutes. | Attempts 1–2 are `info`, 3–5 are `warning`, and 6 is `suspicious`. Each attempt reports `blocked: true`. |

To test a **required webcam**, get its **Device instance path** from Device Manager. Set the environment variable before launching the SEB runtime from the same PowerShell session:

```powershell
$env:SEB_EXAM_REQUIRED_WEBCAM_PNP_ID = 'paste the device instance path here'
```

Start once with it present and unplug it for at least 20 seconds to allow the inventory to observe more than 15 seconds of absence. Start a separate capture with the configured webcam already absent to exercise the startup `critical` record.

## Read the Docker logs

After triggering the events, close SEB normally. Run `docker ps` to find the receiver container name, then substitute it in this command:

```powershell
$container = 'replace-with-your-receiver-container-name'
docker logs --since 10m $container 2>&1 |
    Select-String 'event published: (focus_change|peripheral_change|connectivity_change|restricted_shortcut|clipboard_action)'
```

A publisher line confirms the event type was sent to Kafka. For §5, use the complete structured record under `data` when viewing the message payload, including the return or recovery record for timed events.

The Windows client retries transient delivery failures during the session. Normal shutdown gives delivery a final five-second retry window. Records rejected by the receiver or still pending at shutdown are saved in an `.unsent.events.jsonl` file next to the ordinary SEB client log. The fallback file is created only when needed and is not replayed automatically. Retries preserve `event_id`, so repeated requests with the same ID can be identified as one event.

## What the prototype measures

- Focus is measured at window level. Windows owned by the SEB client process count as focused, including its own dialogs. Foreground changes come from the existing Windows API wrapper. Kiosk configurations reuse the application monitor's hook; the no-kiosk mode uses an observation-only registration.
- The peripheral collector compares Plug and Play snapshots for USB peripherals and an optionally configured webcam. A device may have several Windows entries. Unclassified physical USB entries use the type `usb_device`. `required` is true only for the configured webcam. `permitted` is true under the prototype's observation policy.
- Connectivity is based on Windows network-interface availability. An active interface can still exist while the internet or Moodle is unreachable.
- Clipboard actions reflect copy, cut, and paste keyboard attempts while an SEB window is in the foreground. `blocked` reports the SEB keyboard filter decision. The Windows keyboard hook runs a message loop on its registering thread. To diagnose a missing clipboard event, search the client log for `Captured clipboard_action` and `Docker receiver accepted clipboard_action`. A permitted shortcut does not establish that the browser moved any text. This hook does not read clipboard contents or the focused field, so `field_id`, `character_count`, and `content_hash` are null.
- Shortcut records represent actual named shortcuts suppressed by the existing keyboard interceptor. It reports Print Screen, Alt+Tab, Alt+F4, and the Windows key. Attempts are counted separately for each shortcut.
- The structured record stores the SEB session ID and a session-scoped Windows-account pseudonym as `user_id`. The outer telemetry envelope uses the existing configuration key and configured custom user ID so the receiver can group it with its current telemetry. The structured record contains no raw Windows account or Plug and Play identifiers.

The `SafeExamBrowser.Client.UnitTests` project includes lifecycle and classification checks. A live Windows capture is required to exercise the native hooks, device watcher, and network callbacks.

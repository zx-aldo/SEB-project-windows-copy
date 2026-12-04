# Capture live exam events for §5

The Windows client sends structured exam events to the existing `http://localhost:5000/telemetry` receiver. Start the Docker container that serves that endpoint and confirm its port is published on the same Windows machine as SEB. The receiver gets the usual telemetry envelope. Its `event` field contains the event type and its `data` field contains the complete §5 JSON record.

## Build

On Windows, open `SafeExamBrowser.sln` with Visual Studio 2022 and restore the solution's NuGet packages. Use the fork's normal Windows solution build with the .NET Framework 4.8 Developer Pack. Select **Debug | x64**, build the runtime project and its dependencies, and launch the built `SafeExamBrowser.exe` with a test configuration. The capture code is part of `SafeExamBrowser.Client` in the main solution. The repository also contains the original standalone `seb-client-prototype` project.

## Trigger the events

| Event | Action in a local test session | What to check |
| --- | --- | --- |
| Focus change | Use a local test configuration with **Kiosk mode: None** so a second application can stay in the foreground. Switch to that window and then return to SEB. Repeat with at least 10 seconds away. | A departure at `warning`, a threshold record at `suspicious` for a prolonged loss, and a return with `duration_ms`. |
| Peripheral change | Allow a few seconds for the initial inventory, then unplug a USB webcam or storage device. Wait at least five seconds before reconnecting it. | The removal and return have the same session-scoped `device_id`. A removal starts at `suspicious`; reconnection is `info`. |
| Connectivity change | In a local exam that can continue offline, disconnect all active network links, wait several seconds, and reconnect. | The recovery record has `outage_duration_ms`. It is `warning` unless there was a separate `suspicious` event during the outage. |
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
    Select-String 'focus_change|peripheral_change|connectivity_change|restricted_shortcut'
```

This displays requests if the receiver prints incoming telemetry to its container output. For §5, use the structured record under `data`, including the return or recovery record for timed events.

The Windows client retries transient delivery failures during the session. Normal shutdown gives delivery a final five-second retry window. Records rejected by the receiver or still pending at shutdown are saved in an `.unsent.events.jsonl` file next to the ordinary SEB client log. The fallback file is created only when needed and is not replayed automatically. Retries preserve `event_id`, so repeated requests with the same ID can be identified as one event.

## What the prototype measures

- Focus is measured at window level. Windows owned by the SEB client process count as focused, including its own dialogs. Foreground changes come from the existing Windows API wrapper. Kiosk configurations reuse the application monitor's hook; the no-kiosk mode uses an observation-only registration.
- The peripheral collector compares selected USB Plug and Play devices and an optionally configured webcam. `required` is true only for the configured webcam. `permitted` is true under the prototype's observation policy.
- Connectivity is based on Windows network-interface availability. An active interface can still exist while the internet or Moodle is unreachable.
- Shortcut records represent actual named shortcuts suppressed by the existing keyboard interceptor. It reports Print Screen, Alt+Tab, Alt+F4, and the Windows key. Attempts are counted separately for each shortcut.
- The structured record stores the SEB session ID and a session-scoped Windows-account pseudonym as `user_id`. The outer telemetry envelope uses the existing configuration key and configured custom user ID so the receiver can group it with its current telemetry. The structured record contains no raw Windows account or Plug and Play identifiers.

The `SafeExamBrowser.Client.UnitTests` project includes lifecycle and classification checks. A live Windows capture is required to exercise the native hooks, device watcher, and network callbacks.

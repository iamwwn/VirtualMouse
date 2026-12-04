# Virtual Mouse

[简体中文](./README.md)

Turn an Android phone or tablet into a wireless touchpad for your Windows or Linux PC.

Hope this little tool can reach hundreds of millions of Android users around the world.

## Features

- Windows 10/11 mouse server with graphical and command-line versions.
- Linux x64 / ARM64 command-line server using `uinput`. Linux supports local IP only, with no GUI or Bluetooth.
- Native Android app (C# / .NET for Android) for 64-bit ARM64 and x86_64 devices running Android 7.0 or later, with in-app English / Simplified Chinese switching (Follow System, English, Simplified Chinese).
- Connect over a local IP network or classic Bluetooth RFCOMM. Only IP connections require a six-character pairing code. Connection controls, network/Bluetooth settings, sensitivity, handedness, and language live on a dedicated **Settings** screen.
- Tap with one finger to left-click or tap with two fingers at the same time to double-click. Taps with three or more fingers do not click.
- Stacked **Left (Not Pressed)** and **Right** buttons below the touchpad are designed for thumb operation, aligned bottom-left in Right-handed mode (default) or bottom-right in Left-handed mode. Tap **Left (Not Pressed)** to simulate pressing the left mouse button, then drag a finger on the touchpad to select content. Tap the left button again, end the touchpad gesture, or tap **Right** to release it. Tap **Right** to simulate a right mouse click.
- Move the pointer with one finger and adjust pointer sensitivity (`0.5×–3.0×`, default `2.3×`) in **Settings**. Multi-finger movement, long presses, and canceled gestures do not trigger clicks.
- One device can control the mouse at a time. The screen stays awake while connected, and the connection persists across **Settings**, screen rotation, and language switches; it disconnects when the app goes into the background, the screen locks, or the connection is lost.
- Heartbeats, message length and input range checks, connection limits, and rate limiting for failed pairing attempts.

**Bluetooth uses RFCOMM, not HID, so the Windows server must still be running. Scrolling is not supported.** Android does not need root access, and Windows does not need administrator privileges to control ordinary windows.

## Quick Start

1. On a Windows 10/11 x64 PC, double-click the [graphical server](./artifacts/server-gui/VirtualMouse.Server.Gui.exe) and select **Start service** (`启动服务`). The default port is `49527`; you can change it before starting.
2. Transfer the [Android APK](./artifacts/android/com.virtualmouse.touchpad-Signed.apk) to your phone or tablet and install it. For an IP connection, put both devices on the same trusted local network.
3. In the app, tap **Settings** (`设置`, or tap the top status bar), select **Network (LAN)** (`网络（局域网）`), enter the PC's IPv4 address, TCP port, and **six-character hexadecimal pairing code** (`0–9`, `A–F`) shown on the server, and tap **Connect** (`连接电脑`). The app returns to the main touchpad automatically after connecting. Check the server log for the connection status.
4. To disconnect, select **Stop service** (`停止服务`) or close the server window. Each time you start the service, it generates a new pairing code.

Alternatively, run the [command-line server](./artifacts/server/VirtualMouse.Server.exe) and press `Ctrl+C` to stop it. Neither portable Windows version requires a separate .NET installation. Run only one server at a time.

Older apps that use six-character pairing codes can still connect over IP. For Bluetooth without an app pairing code, update both the Windows server and the Android app (version 1.3 or later). If the binaries linked above are unavailable, follow the build instructions below.

### Bluetooth RFCOMM (No Wi-Fi Required)

1. Pair the PC and the Android device in their system Bluetooth settings. Both devices must support classic Bluetooth; BLE-only adapters will not work.
2. In the Windows GUI, select **Enable Bluetooth RFCOMM** (`启用蓝牙 RFCOMM`) before starting the service. Wait for `Bluetooth RFCOMM listening.` in the log. In the command-line version, use `--bluetooth`.
3. In the Android app, open **Settings** (`设置`) and switch the connection mode to **Bluetooth (RFCOMM)** (`蓝牙（RFCOMM）`). Tap **Select Paired Computer** (`选择已配对的电脑`), grant the **Nearby Devices** permission on Android 12 or later, pick the PC, and tap **Connect** (`连接电脑`). The app remembers the last selected computer; no IP address, TCP port, or app pairing code is needed.

Bluetooth and IP share a single controller slot. If Bluetooth fails to start, the server logs the reason and IP remains available.

### Linux Command Line (Local IP Only)

Use a Linux desktop running X11 or Wayland and a kernel with `uinput` support for `UI_DEV_SETUP`. The following permissions apply to both the .NET and Rust versions.

#### Set up `/dev/uinput` permissions

Check access from the regular account that will run the server:

```bash
ls -l /dev/uinput
test -w /dev/uinput && echo 'Writable' || echo 'Not writable'
```

If the device is missing, run `sudo modprobe uinput` and check again. If it exists but is not writable, on distributions that use udev you can grant access through a dedicated group and a persistent rule. Run these commands from the regular account's shell, not a root shell:

```bash
getent group virtualmouse >/dev/null || sudo groupadd --system virtualmouse
sudo usermod -aG virtualmouse "$(id -un)"
printf '%s\n' 'SUBSYSTEM=="misc", KERNEL=="uinput", GROUP="virtualmouse", MODE="0660"' \
  | sudo tee /etc/udev/rules.d/99-virtualmouse-uinput.rules >/dev/null
sudo udevadm control --reload-rules
sudo udevadm trigger --action=add --subsystem-match=misc --sysname-match=uinput
sudo udevadm settle
```

**Log out and back in**, use `id -nG` to confirm that `virtualmouse` is listed, and check write access again with `test -w /dev/uinput`. Once the device is writable, run the server as your regular account without `sudo`. Programs with write access can simulate system input, so grant it only to trusted accounts and do not use `chmod 666 /dev/uinput`.

#### .NET Version

On Linux, run from the project root using the .NET 10 SDK:

```bash
dotnet run --project src/VirtualMouse.Server -c Release
```

Alternatively, create a framework-dependent publish directory on any computer with the .NET 10 SDK:

```text
dotnet publish src/VirtualMouse.Server -c Release --no-self-contained -p:UseAppHost=false -o artifacts/server-linux
```

Copy the [publish directory](./artifacts/server-linux/) to Linux and run from it with the .NET 10 Runtime:

```bash
dotnet VirtualMouse.Server.dll
```

In the Android app's **Settings**, select **Network (LAN)** mode and enter the IPv4 address, TCP port (default `49527`), and six-character pairing code shown in the terminal. No app update is needed. Use `--port` to change the port or `--dry-run` to test the connection without writing to `/dev/uinput`. Press `Ctrl+C` to stop.
If needed, allow the selected TCP port only on the trusted LAN. Pointer injection still needs validation on a physical Linux desktop.

#### Rust Version (No .NET Required)

The standalone [Rust server](./src/VirtualMouse.Server.Rust/) also supports Linux x64 / ARM64, LAN IP, and the existing Android app. Set up `/dev/uinput` access as described above. If using a prebuilt binary, copy it to Linux and make it executable with `chmod +x`. To build from source, install Rust and Cargo and run the following from the project root:

```bash
cargo build --locked --release --manifest-path src/VirtualMouse.Server.Rust/Cargo.toml
./src/VirtualMouse.Server.Rust/target/release/virtualmouse-server
```

Use `--port 49528` to change the port or `--dry-run` to log input without injecting mouse events. Enter the IPv4 address, port, and six-character pairing code shown by the server in the app. The Rust version has no Bluetooth or GUI. Use different ports if running both implementations on the same machine.

### Touchpad Controls

| Action | Result |
| --- | --- |
| Slide one finger | Move the pointer; sensitivity is adjustable in **Settings** (`0.5×–3.0×`, default `2.3×`) |
| Tap with one finger | Left-click |
| Tap with two fingers at the same time, lifting both within about 300 ms | Double-click |
| Tap **Left (Not Pressed)** (`左键（未按下）`), then tap or slide one finger | Hold the left mouse button (label changes to **Left (Held)** / `左键（已按住）`); tap the left button again, lift your finger, or tap **Right** to release |
| Press **Right** (`右键`) | Release the left button if held, then right-click once |

Tapping the touchpad while a hold is active releases the button without sending an extra click. Taps with three or more fingers do not click. In **Settings → General**, you can switch between **Right-handed (Buttons bottom-left)** (default) and **Left-handed (Buttons bottom-right)** layouts, as well as adjust sensitivity and app language.

The connection stays active when navigating to **Settings**, rotating the screen, or changing the app language (any held left button is released when leaving the touchpad). The app disconnects when it goes into the background or the screen locks; reconnect after returning to the app. On disconnect or normal shutdown, the server releases the left button if it is still held.

## Build from Source

Open PowerShell in the project directory. Builds require the .NET 10 SDK.

### Windows GUI

```powershell
dotnet run --project .\src\VirtualMouse.Server.Gui -c Release
dotnet publish .\src\VirtualMouse.Server.Gui -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\artifacts\server-gui
```

### Windows Command Line

```powershell
dotnet run --project .\src\VirtualMouse.Server -c Release
dotnet run --project .\src\VirtualMouse.Server -c Release -- --port 49528
dotnet run --project .\src\VirtualMouse.Server -c Release -- --bluetooth
dotnet publish .\src\VirtualMouse.Server -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\artifacts\server-
```

### Android App

You need the .NET 10 SDK, the `android` workload, and compatible versions of the JDK and Android SDK. Use Visual Studio's Android development components or the following commands:

```powershell
dotnet workload install android
$androidSdk = Join-Path $PWD '.tools\android-sdk'
$jdk = Join-Path $PWD '.tools\jdk'
dotnet build .\src\VirtualMouse.Android -t:InstallAndroidDependencies "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -p:AcceptAndroidSDKLicenses=True
dotnet build .\src\VirtualMouse.Android -c Release "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk"
```

The dependency installation command downloads the Android SDK and JDK and accepts the Android SDK licenses. Review and accept the licenses before running it. You can choose other tool directories or omit both directory options if the SDK and JDK are already configured.

Use `com.virtualmouse.touchpad-Signed.apk` from `src\VirtualMouse.Android\bin\Release\net10.0-android\`. The app uses a local development signing key by default. Configure and safeguard your own signing key before distributing the app.

If Release packaging fails with `MSB4216` in the trimming task, disable trimming and AOT to build a larger Release APK:

```powershell
dotnet build .\src\VirtualMouse.Android -c Release "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -p:PublishTrimmed=false -p:RunAOTCompilation=false -o .\artifacts\android
```

Transfer the APK to your device and install it, or enable USB debugging, authorize the connection, and run:

```powershell
& ".\.tools\android-sdk\platform-tools\adb.exe" install -r ".\src\VirtualMouse.Android\bin\Release\net10.0-android\com.virtualmouse.touchpad-Signed.apk"
```

## Troubleshooting

- **The server does not start:** Check the GUI log. If the port is in use, stop the other server or choose a different port and enter the same port in the app.
- **The IP connection times out:** Check that both devices are on the same local network. If the server shows multiple IPv4 addresses, use the address of the network adapter connected to that network, not a VPN or virtual adapter. Guest Wi-Fi and access point isolation can block the connection.
- **Pairing fails:** Enter the current six-character code shown by the server. Restarting the service invalidates the old code. The app remembers the last IPv4 address, port, and Bluetooth device, but does not save the pairing code or reconnect automatically.
- **Bluetooth fails to connect:** Verify system Bluetooth pairing, the **Nearby devices** permission on Android 12 or later, and that the Windows log shows RFCOMM is listening. If the log says Bluetooth is unavailable, check the adapter and driver or use IP instead.

If Windows shows a firewall prompt, allow access on **private networks only**. To add a rule manually, run the following in an elevated PowerShell. Change `49527` if you configured a different port:

```powershell
New-NetFirewallRule -DisplayName "Virtual Mouse LAN" -Direction Inbound -Protocol TCP -LocalPort 49527 -Action Allow -Profile Private -RemoteAddress LocalSubnet
```

Remove the rule when no longer needed with `Remove-NetFirewallRule -DisplayName "Virtual Mouse LAN"`. Do not disable the firewall or forward the port to the public internet.

## Security and Limitations

- **TCP is not encrypted.** Pairing codes and commands travel in plaintext. Use it only on a trusted private network; it does not protect against local eavesdropping or man-in-the-middle attacks.
- Bluetooth RFCOMM relies on system-level Bluetooth link authentication and encryption, not the app pairing code. Pair only with trusted devices.
- Do not expose the server on public Wi-Fi or on the internet. Keep the current pairing code private.
- After five failed IP pairing attempts, the server pauses pairing for new IP connections for 30 seconds. Bluetooth is unaffected. Restarting the server generates a new pairing code.
- The server accepts up to eight connections, with a 10-second authentication deadline and a 15-second idle timeout after authentication.
- The app sends a heartbeat every five seconds. The server accepts at most 500 control messages per second. Slow connections, invalid messages, or rate limit violations cause a disconnect and an error. Queued clicks are not replayed after reconnecting.
- The Windows secure desktop, sign-in screen, and UAC prompts are not supported. An ordinary process cannot control higher-privilege windows. Input failures are logged and the connection is dropped; running the server permanently as administrator is not recommended.
- The PC needs an unlocked interactive desktop. Both Windows versions run in the current user's session, not as a background Windows Service.
- Guest networks, access point isolation, VPNs, sleep, and firewalls can interfere with IP connectivity.
- Rotating the Android device or switching the app language recreates the activity while preserving the active connection, automatically releasing any held left button and resetting touch state to prevent stale input; backgrounding the app or locking the screen disconnects.

## Verification

The tests do not require third-party test packages:

```powershell
dotnet run --project .\tests\VirtualMouse.Tests -c Release
```

Tests cover gestures, cancellation, long presses, touch jitter, protocol boundaries, and TCP loopback authentication, input forwarding, controller exclusivity, button release, rate limiting, invalid messages, and shutdown. Tests also use the app's transport code to check message order, splitting large movement deltas, accumulating fractional movement, authentication errors, and send queue backpressure. They record input instead of moving or clicking the real mouse.

To observe protocol traffic without affecting the mouse, run:

```powershell
dotnet run --project .\src\VirtualMouse.Server -c Release -- --dry-run
```

The Windows GUI has been checked for custom ports, port conflicts, TCP pairing, logging, stopping, and restarting. Real pointer movement, double-clicks, right-clicks, and Wi-Fi disconnections still need testing on an Android device and an interactive Windows desktop. Bluetooth SDP advertising, Android permissions, and left-button release when Bluetooth is switched off also need testing on devices that support classic Bluetooth.

## Project Layout and Protocol

- [`src/VirtualMouse.Core`](./src/VirtualMouse.Core): Shared JSON protocol, client transport, connection validation, and platform-independent gesture recognition.
- [`src/VirtualMouse.Server`](./src/VirtualMouse.Server): TCP, Windows RFCOMM, pairing, Windows `SendInput`, and Linux `uinput`.
- [`src/VirtualMouse.Server.Gui`](./src/VirtualMouse.Server.Gui): Windows GUI that shares the command-line server implementation.
- [`src/VirtualMouse.Android`](./src/VirtualMouse.Android): Native Android touchpad UI, dedicated Settings screen (network/Bluetooth/sensitivity/handedness/language), session lifecycle management, and touch input.
- [`tests/VirtualMouse.Tests`](./tests/VirtualMouse.Tests): Executable unit and integration test suite.

TCP and RFCOMM use the same UTF-8 byte stream protocol (version 2). Each line contains one JSON message, limited to 256 characters excluding the newline:

```json
{"type":"auth","token":"A1B2C3","version":2}
{"type":"left_down"}
{"type":"move","dx":12,"dy":-5}
{"type":"left_up"}
{"type":"click","button":"left"}
{"type":"click","button":"double"}
{"type":"click","button":"right"}
{"type":"ping"}
```

For IP, use the pairing code shown by the server instead of the example above. For Bluetooth, the handshake is `{"type":"auth","version":2}` with no `token`. Send input only after receiving `{"type":"ready","version":2}`. Movement deltas are integers from `-256` to `256` per axis per message. The app splits larger movements across messages.

The server replies to a heartbeat with `{"type":"pong"}`. An error reply has the form `{"type":"error","error":"error_code"}` and is followed by a disconnect. Malformed messages, timeouts, and system input failures close the connection directly and are logged on the PC.

## Note

Why is the default port `49527`? In Chinese, `49527` sounds like "is 9527" (*shì 9527*), paying homage to the classic line *"9527 is your lifelong code name"* from the film *Flirting Scholar* (《唐伯虎点秋香》).

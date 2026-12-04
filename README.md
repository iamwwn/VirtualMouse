# 虚拟鼠标

[English](./README_EN.md)

将 Android 手机或平板变成 Windows 或 Linux 电脑的无线触控板（鼠标）。

希望这个小工具能被全球亿万 Android 用户使用到。

## 当前支持

- Windows 10/11 电脑端鼠标服务，提供图形界面和命令行版本。
- Linux x64 / ARM64 命令行服务使用 `uinput`，支持局域网 IP；暂不支持 Linux GUI 或蓝牙。
- 原生 Android App（C# / .NET for Android，Android 7.0 及以上的 64 位 ARM64 / x86_64 设备），支持简体中文 / English 界面切换（跟随系统、简体中文、English）。
- 支持局域网 IP 和经典蓝牙 RFCOMM。仅 IP 连接需要输入 6 位配对码；连接、网络/蓝牙、灵敏度、左右手模式和语言均集中在独立设置页。
- 单指轻点 = 左键单击；双指**同时轻点** = 左键双击；三指及以上轻点不触发点击。
- 主界面下方提供上下排列、供大拇指操作的「左键（未按下）」和「右键」按钮，可在设置中切换右手（按键在左下角，默认）或左手（按键在右下角）模式。点击「左键（未按下）」可模拟按下鼠标左键，此时可用手指在触控区域拖动来选中内容；再次点击左键按钮、触控板手势结束或点击「右键」时松开。点击「右键」可模拟鼠标右键单击。
- 单指滑动 = 相对移动指针，可在设置中调整灵敏度（`0.5×–3.0×`，默认 `2.3×`）。
- 多指移动、长按、取消手势不会误触发单击；多指滑动暂不映射为滚动。
- 一次只允许一个设备控制；已连接时保持屏幕常亮，在主界面与设置页之间以及横竖屏/语言切换时保持连接，App 进入后台、锁屏或断线后释放连接。
- 心跳检测、消息长度限制、输入范围检查、连接数限制及配对失败限流。

**蓝牙使用 RFCOMM，不是 HID，仍需启动 Windows 服务端。暂不支持滚轮。**
手机 App 不需要 root，电脑端正常控制普通窗口不需要管理员权限。

## 快速开始

1. 在 Windows 10/11 x64 电脑上双击[图形版服务端](./artifacts/server-gui/VirtualMouse.Server.Gui.exe)，点击「启动服务」。默认端口为 `49527`，可在启动前修改。
2. 将 [Android APK](./artifacts/android/com.virtualmouse.touchpad-Signed.apk) 传到手机或平板安装。使用 IP 连接时，让设备与电脑连接同一可信局域网。
3. 打开 App，点击顶部「设置」（或状态栏）进入设置页，连接方式选择「网络（局域网）」，输入窗口中显示的电脑 IPv4、TCP 端口和 **6 位十六进制配对码**（`0–9`、`A–F`），点击「连接电脑」。连接成功后会自动返回主触控界面；连接状态也可在电脑端日志中查看。
4. 点击图形版的「停止服务」或关闭窗口可断开连接。每次启动服务都会生成新配对码。

也可使用[命令行版服务端](./artifacts/server/VirtualMouse.Server.exe)，按 `Ctrl+C` 停止。两种便携版均无需安装 .NET，只需运行其中一个。
图形版与命令行版使用同一协议；已使用 6 位配对码的旧 App 可继续通过 IP 连接。使用免应用配对码的蓝牙连接，请同时更新 Windows 服务端和 Android App（1.3 或以上）。
如果本地没有上述文件，请按下文从源码构建。

### 蓝牙 RFCOMM（不需要 Wi-Fi）

1. 在 Windows 和 Android 的系统蓝牙设置中先将两台设备配对。两端都需要支持经典蓝牙，只有 BLE 的适配器不适用。
2. 图形版启动前勾选「启用蓝牙 RFCOMM」，再点击「启动服务」。看到日志 `Bluetooth RFCOMM listening.` 后即可连接；命令行版可用 `--bluetooth` 启用。
3. 打开 App 的「设置」，将连接方式切换为「蓝牙（RFCOMM）」，点击「选择已配对的电脑」并允许「附近设备」权限（Android 12 及以上），选中电脑后点击「连接电脑」。App 会记住上次选择的电脑；不需要填 IP、TCP 端口或应用配对码。

蓝牙与 IP 共用鼠标控制权，同一时间只允许一个设备控制。蓝牙服务启动失败会写入日志，IP 连接仍可用。

### Linux 命令行（仅局域网 IP）

需要运行 X11 或 Wayland 的 Linux 桌面，以及支持 `UI_DEV_SETUP` 的 `uinput` 内核设备。以下权限配置适用于 .NET 版和 Rust 版。

#### 配置 `/dev/uinput` 权限

用将要运行服务端的普通账户检查：

```bash
ls -l /dev/uinput
test -w /dev/uinput && echo '可写' || echo '不可写'
```

如果设备不存在，先运行 `sudo modprobe uinput` 加载模块，然后再检查。如果设备存在但不可写，在使用 udev 的发行版上，可用专用组和持久化规则授权。请在该普通账户的终端执行以下命令，不要先切换到 root：

```bash
getent group virtualmouse >/dev/null || sudo groupadd --system virtualmouse
sudo usermod -aG virtualmouse "$(id -un)"
printf '%s\n' 'SUBSYSTEM=="misc", KERNEL=="uinput", GROUP="virtualmouse", MODE="0660"' \
  | sudo tee /etc/udev/rules.d/99-virtualmouse-uinput.rules >/dev/null
sudo udevadm control --reload-rules
sudo udevadm trigger --action=add --subsystem-match=misc --sysname-match=uinput
sudo udevadm settle
```

**注销并重新登录**后，运行 `id -nG` 确认包含 `virtualmouse`，再用 `test -w /dev/uinput` 检查写权限。确认可写后，用普通账户运行服务端，无需 `sudo`。能写入此设备的程序可以模拟系统输入，请只给可信账户授权，不要使用 `chmod 666 /dev/uinput`。

#### .NET 版

在 Linux 上从项目根目录运行（需要 .NET 10 SDK）：

```bash
dotnet run --project src/VirtualMouse.Server -c Release
```

也可在任意支持 .NET 10 SDK 的电脑上生成依赖运行时的发布目录（以下命令使用相对路径）：

```text
dotnet publish src/VirtualMouse.Server -c Release --no-self-contained -p:UseAppHost=false -o artifacts/server-linux
```

将[发布目录](./artifacts/server-linux/)复制到 Linux，在该目录运行（需要 .NET 10 Runtime）：

```bash
dotnet VirtualMouse.Server.dll
```

在 Android App 的「设置」中选择「网络（局域网）」模式，填写终端显示的 IPv4、TCP 端口（默认 `49527`）和 6 位配对码。无需更新 App。可用 `--port` 修改端口，或用 `--dry-run` 验证连接但不写入 `/dev/uinput`。按 `Ctrl+C` 停止。
如需放行防火墙，只对可信局域网开放所用的 TCP 端口。Linux 鼠标注入仍需在实机桌面验证。

#### Rust 版（无需 .NET）

独立的 [Rust 服务端](./src/VirtualMouse.Server.Rust/) 同样支持 Linux x64 / ARM64、局域网 IP 和现有 Android App。沿用上面的 `/dev/uinput` 权限配置。若使用预编译文件，复制到 Linux 后先用 `chmod +x` 添加执行权限。若从源码构建，安装 Rust 和 Cargo 后在项目根目录执行：

```bash
cargo build --locked --release --manifest-path src/VirtualMouse.Server.Rust/Cargo.toml
./src/VirtualMouse.Server.Rust/target/release/virtualmouse-server
```

使用 `--port 49528` 可更改端口，使用 `--dry-run` 可只记录输入而不注入鼠标事件。连接方式不变：在 App 中输入服务端显示的 IPv4、端口和 6 位配对码。Rust 版不支持蓝牙或 GUI；与 .NET 版同时运行时请使用不同端口。

### 触控板操作

| 操作 | 效果 |
| --- | --- |
| 单指滑动 | 移动指针，可在设置中调整灵敏度（`0.5×–3.0×`，默认 `2.3×`） |
| 单指轻点 | 左键单击 |
| 双指同时轻点（约 300 毫秒内抬起） | 左键双击 |
| 点击「左键（未按下）」，再轻点或单指滑动 | 按住左键（按钮显示「左键（已按住）」）；再次点击左键按钮、抬手或点击「右键」时松开 |
| 点击「右键」按钮 | 如果左键正按住，先松开；然后右键单击一次 |

按住左键时轻点触控板只会松开已按住的左键，不产生额外点击；三指及以上轻点不触发点击。可在「设置 → 通用设置」中切换右手（按键在左下角，默认）或左手（按键在右下角）模式，并调整灵敏度与界面语言。
在主界面与设置页之间切换、旋转屏幕或切换语言时会保持连接（离开主界面会自动松开已按住的左键）；App 进入后台或锁屏后会断开，回到前台需重新连接。连接结束或正常停服时，电脑端会释放仍按住的左键。

## 从源码构建

在项目目录打开 PowerShell。构建需要 .NET 10 SDK。

### Windows 图形版

```powershell
dotnet run --project .\src\VirtualMouse.Server.Gui -c Release
dotnet publish .\src\VirtualMouse.Server.Gui -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\artifacts\server-gui
```

### Windows 命令行版

```powershell
dotnet run --project .\src\VirtualMouse.Server -c Release
dotnet run --project .\src\VirtualMouse.Server -c Release -- --port 49528
dotnet run --project .\src\VirtualMouse.Server -c Release -- --bluetooth
dotnet publish .\src\VirtualMouse.Server -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\artifacts\server
```

### Android App

需要 .NET 10 SDK、`android` 工作负载、兼容的 JDK 和 Android SDK。
可使用 Visual Studio 的 Android 开发组件，或：

```powershell
dotnet workload install android
$androidSdk = Join-Path $PWD '.tools\android-sdk'
$jdk = Join-Path $PWD '.tools\jdk'
dotnet build .\src\VirtualMouse.Android -t:InstallAndroidDependencies "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -p:AcceptAndroidSDKLicenses=True
dotnet build .\src\VirtualMouse.Android -c Release "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk"
```

依赖安装命令会下载 Android SDK / JDK 并接受 Android SDK 许可；运行前请确认接受相关许可。
可更换本地工具目录；已配置 SDK/JDK 的环境不必传这两个目录参数。
APK 位于 `src\VirtualMouse.Android\bin\Release\net10.0-android\` 下，
选择 `com.virtualmouse.touchpad-Signed.apk`。
默认使用本机开发签名；正式分发前请配置并妥善保管自己的签名密钥。

若 Release 构建因裁剪任务主机报错 `MSB4216`，可关闭裁剪和 AOT 生成体积较大的 Release APK：

```powershell
dotnet build .\src\VirtualMouse.Android -c Release "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -p:PublishTrimmed=false -p:RunAOTCompilation=false -o .\artifacts\android
```

将 APK 传到手机安装，或在开启 USB 调试、授权连接后：

```powershell
& ".\.tools\android-sdk\platform-tools\adb.exe" install -r ".\src\VirtualMouse.Android\bin\Release\net10.0-android\com.virtualmouse.touchpad-Signed.apk"
```

## 连接排查

- **服务启动失败：**查看图形版日志。如果端口被占用，请停止另一个服务端，或更换端口并在 App 中填写相同端口。
- **连接超时：**确认手机和电脑位于同一局域网。若电脑显示多个 IPv4，使用连接该局域网的网卡地址，不要选 VPN 或虚拟网卡地址。访客 Wi-Fi 和 AP 隔离也可能阻断连接。
- **配对失败：**使用服务端当前显示的 6 位配对码；重启服务后旧码失效。App 会记住上次的 IPv4、端口和蓝牙设备，但不保存配对码，也不会自动重连。
- **蓝牙连接失败：**确认设备已在系统中配对、Android 已允许「附近设备」权限、Windows 已启用 RFCOMM 并显示监听成功。若日志提示蓝牙不可用，检查适配器和驱动，或改用 IP。

Windows 首次弹出防火墙提示时，仅允许**专用网络**。如需手动放行，可在管理员 PowerShell 执行（默认 `49527`，改过端口时请同步修改）：

```powershell
New-NetFirewallRule -DisplayName "Virtual Mouse LAN" -Direction Inbound -Protocol TCP -LocalPort 49527 -Action Allow -Profile Private -RemoteAddress LocalSubnet
```

不再使用时，可用 `Remove-NetFirewallRule -DisplayName "Virtual Mouse LAN"` 删除此规则。不要关闭整个防火墙或配置公网端口转发。

## 安全与限制

- 当前 TCP 协议**没有加密**，配对码与指令均在网络中明文传输，仅用于可信的家庭/办公专用局域网。不能防御同网段窃听者或中间人。
- 蓝牙 RFCOMM 依赖系统蓝牙链路认证和加密，不校验应用配对码。请只与可信设备配对。
- 不要在公共 Wi-Fi 或公网开放服务。配对码相当于本次服务的控制凭据，不要分享。
- 累计 5 次 IP 配对失败后，新 IP 连接暂停配对 30 秒，不影响蓝牙连接；重启服务会更换配对码。
- 服务最多接纳 8 个连接；认证限时 10 秒，已认证会话 15 秒无消息即断开。
- 手机每 5 秒发心跳，每秒最多接受 500 条控制消息。网络过慢、无效消息或超限会断开并明确报错，不在重连后重放积压点击。
- Windows 安全桌面、登录界面、UAC 提示不支持；普通权限进程无法控制更高权限的窗口。输入失败会写入电脑端日志并断开，不建议为此长期以管理员运行服务。
- 电脑要处于解锁的交互式桌面；图形版和命令行版都运行在当前用户会话中，不是后台 Windows Service。
- 手机与电脑即使连接同一 Wi-Fi，访客网络/AP 隔离也可能阻断通信；VPN、睡眠及防火墙也可能影响连接。
- 横竖屏切换或切换应用语言重建页面时会保持当前连接，并自动释放按住的左键、重置触摸状态，以防状态残留；App 退到后台或锁屏后会断开连接。

## 验证

无需第三方测试包：

```powershell
dotnet run --project .\tests\VirtualMouse.Tests -c Release
```

测试覆盖手势、取消/长按/抖动、协议边界，以及真实回环 TCP 的认证、输入转发、单控制端互斥、释放、限流、非法消息和停服行为。
还使用 App 的实际传输类验证输入顺序、移动分包、小数位移累积、认证报错和发送队列背压。
测试使用记录输入接收器，**不会移动或点击真实鼠标**。

如需手动观察协议而不影响电脑鼠标：

```powershell
dotnet run --project .\src\VirtualMouse.Server -c Release -- --dry-run
```

图形版已验证自定义端口、端口占用报错、TCP 配对、日志、停止及重启。
实际移动、双击、右键和 Wi-Fi 断开行为仍需在 Android 真机与 Windows 交互式桌面上联调。
蓝牙 SDP 广播、Android 连接权限和关闭蓝牙时释放左键，也需要在两台支持经典蓝牙的设备上实测。

## 结构与协议

- `src\VirtualMouse.Core`：共用 JSON 协议、客户端传输、连接配置校验、与平台无关的手势识别器。
- `src\VirtualMouse.Server`：TCP、Windows RFCOMM、配对、Windows `SendInput` 和 Linux `uinput`。
- `src\VirtualMouse.Server.Gui`：Windows 图形界面，共用命令行版的服务。
- `src\VirtualMouse.Android`：原生 Android 主触控界面、独立设置页（网络/蓝牙/灵敏度/左右手模式/中英文切换）、会话生命周期管理与触控输入。
- `tests\VirtualMouse.Tests`：可执行的单元/集成测试。

TCP 和 RFCOMM 使用相同的 UTF-8 字节流协议：每行一条 JSON，最长 256 字符（不含换行符），版本 2：

```json
{"type":"auth","token":"电脑显示的配对码","version":2}
{"type":"left_down"}
{"type":"move","dx":12,"dy":-5}
{"type":"left_up"}
{"type":"click","button":"left"}
{"type":"click","button":"double"}
{"type":"click","button":"right"}
{"type":"ping"}
```

蓝牙连接的握手为 `{"type":"auth","version":2}`，省略 `token`；IP 连接必须提供正确的配对码。收到 `{"type":"ready","version":2}` 后才能发送输入。
移动量为整数，每轴每条消息范围 `[-256,256]`；更大的移动由 App 分包。
心跳响应为 `{"type":"pong"}`。错误响应使用 `{"type":"error","error":"错误码"}`，
随后关闭连接；格式损坏、超时或系统输入失败直接断开并在电脑端记录原因。

## Note

为什么默认端口是 `49527`？它的中文谐音是「是 9527」，致敬电影《唐伯虎点秋香》中的经典台词：“9527 就是你的终身代号”。

[回到首页](../README.md) · **简体中文** · [English](development.en.md)

# 构建与测试

从仓库根目录执行以下命令。只想用 PactLock，可以直接[下载正式版](https://sloan-yang.com/application/PactLock#download)。桌面安装包和 APK 不需要另装 Node.js。

## Android 界面与客户端协议

使用 Node.js 20 或更新版本，建议 Node.js 22。运行一次依赖安装，再构建并测试。

```sh
npm ci --ignore-scripts
npm test
```

`node build.js` 只将 `android/ui/` 打包到 APK 内置资源 `android/app/src/main/assets/keeper.html`。界面只在应用的 WebView 内启动，沿用旧版本机来源，覆盖安装后保留原设备密钥和配对。构建会校验本地二维码组件的散列，内含 qrcode-generator 2.0.4 和 jsQR 1.4.0。[第三方许可证](https://github.com/Sloan-Yang/PactLock/blob/main/android/ui/vendor/LICENSES.txt)

`tests/local-client.cjs` 在 `build/test-clients/` 里生成 Playwright 测试专用文件，不随应用分发。`tests/android-asset.cjs` 使用 APK 内置资源检查宿主限制、离线功能与升级后的配对和密钥。Windows 和 SwiftUI 安装包不含 HTML。

## Windows 桌面版

在装有 .NET Framework 4.8 的 Windows x64 上使用 64 位 Windows PowerShell 5.1 的 STA 会话。确认本地开发脚本获准运行，再执行以下命令。

```powershell
./windows/build.ps1
./tests/Desktop.ps1
./tests/Windows.ps1 -OfflineOnly
```

输出为 `dist/PactLock.exe`，附中英文说明。编译时 `BuildQr.ps1` 获取固定版本 ZXing.Net 0.16.11，校验 NuGet 包和程序集的 SHA-256。二维码库和许可、WPF 资源、签名组件与验证样本都嵌入 EXE。首次使用无需下载工具。构建本身不会创建证书或部署系统策略。

`DeviceInbox` 负责 HTTPS 和 WebSocket。`NativeMail` 复用旧版 DPAPI 资料，设备绑定、收件箱、回复和加密发件箱在本机持久化。`DeviceVault` 分开保存本机路径、保管密钥和恢复包。旧版浏览器桥只用于 `tests/PairBridge.cs` 的互通测试。

`SignedProtection.Lock` 在策略回读、样本拦截与 6 个原件通过现场检查后写入 `.wdac-live`。`StartupCheck` 仅为该委托添加当前账户的临时登录入口。以完整内核启动时间为准，核验激活事件、拦截与原件后写入 `.wdac-boot`。成功、失败、委托结束或编号变化都会清理对应入口。打开客户端时也会补查。普通用户复查不修改策略和 ACL，恢复操作仍走原有管理员校验。

Windows 在发出邀请前确定防护方式。`windows/GameSetup.cs` 为普通英雄联盟委托使用独立的 Pact1 标签和安装标识。`tests/GameSetup.ps1` 检查目录选择、6 个原件的执行权限、在线和离线许可。`tests/PolicyTransport.cs` 用独立设备资料验证保管与回传。已有签名记录不会在检查失败后切换模式。

`windows/LeagueSigner.cs` 从嵌入的 `windows/Policies` 规则生成两份固定策略。它先校验模板，再使用 Windows CNG 和 .NET SignedCms 签发、验签。先完成恢复策略，再处理防护策略。保管端无需 ConfigCI 或 SignTool。构建后在独立 PowerShell 会话运行 `./tests/BundledSigner.ps1`，可用临时测试密钥验证打包的 EXE。

[Windows 签名测试](https://github.com/Sloan-Yang/PactLock/actions/workflows/windows-custody.yml)在一次性 GitHub 托管运行器上操作实际的证书窗口，检查取消、创建与重试。`tests/ReferenceSigner.ps1` 仅用作对照。测试用相同的证书和委托编号，比对内置实现与 ConfigCI、SignTool 输出的 XML、编译结果和签名文件，最后清理测试密钥。部署、重启和恢复使用模拟状态。请勿在日常电脑上测试签名策略部署。参见[签名防护指南](windows-wdac.md)。

`windows/PolicyFiles.cs` 使用 Windows 报告的系统分区，只读核对同一策略编号的系统目录和 EFI 文件。两份文件并存时内容必须相同。`tests/PersistenceTest.cs` 覆盖单份、双份、冲突和缺失。`tests/PolicyTransport.cs` 使用独立的设备身份和 DPAPI 存储，模拟签名策略提交后首次回读中断。它分别验证Android 许可、旧版文件许可、保管端直接回传和离线双文件交接。

Windows 在接收、验签、保存许可时不更改程序执行权限。应用从仍有效的委托和签名许可重建待办。只有用户在对应程序页点「确认解锁」后，才执行权限恢复。应用重启、切换标签、刷新、收到重复许可都不会代替确认。`tests/Release.ps1` 在独立的临时目录中使用打包的 WPF 窗口和两个测试 EXE 检查这些状态。

新版 Android 保管端可在原始许可后发送独立的加密 `unlock-watch` 请求。Windows 校验原保管设备、配对和委托，保存并验证许可后回传 `unlock-ready`。两条消息均关联原许可的信封编号，不能授权解锁。旧设备可继续使用原 `grant` 或 `response`。保管端只在收到对应的 `released` 后显示「对方已解锁」。

`wdac-recovery-request` 使用现有的 v2 加密消息，含原 `Pact1-release`、策略组合的 SHA-256 摘要和请求序号。保管端核对原设备、配对、委托签名和已保存的恢复包，复用原许可分片回传。补取请求不会签发新的授权。手动同意解锁时才签发新许可。锁定端先核对完整包并落盘，再由用户确认 Windows 操作。

`windows/AuthorizedRelease.cs` 把恢复访问和撤回策略分开。管理员进程核验原许可、签名恢复包、策略文件、当前启动的 3099 加载事件和内置样本，恢复执行权限后记录 `.wdac-access`。桌面进程用当前用户的权限复查 6 个原件和加载记录。直接部署通过后即结束委托，向保管人确认解锁。`RetireClosed` 只处理已结束的委托，要求完整启动晚于恢复记录和策略文件写入，重新核对签名、编号、加载和撤回结果。清理不会更改游戏文件权限。

`tests/SignedFlow.cs` 和 `tests/PolicyTransport.cs` 覆盖同次开机解锁、旧版恢复、中断续办、延迟到达的系统记录、解锁确认去重、重新锁定和旧策略清理的相互隔离。测试使用真实临时文件权限和签名，模拟策略宿主及重启。

## macOS 桌面版

原生客户端使用 Swift、SwiftUI 和 CryptoKit。安装 Xcode 命令行工具后可以直接运行 `bash macos/build.sh --app-only`，再运行 `open dist/PactLock.app`。制作 DMG 时，在 Python 3.12 虚拟环境中执行以下命令。

```sh
python3 -m pip install --only-binary=:all: --require-hashes -r macos/requirements.txt
bash macos/build.sh
```

`dist/PactLock-macOS.dmg` 同时支持 Apple 芯片和 Intel。构建脚本会核验两种架构和本地签名。运行 `bash tests/native-mac.sh` 测试本机锁定和离线恢复。装有 Node.js 22 时还会用旧版的记录格式测试升级。运行 `bash tests/macos-views.sh` 检查 SwiftUI 界面和二维码。

## Android 客户端

准备 JDK 17、Android SDK 35 与 Gradle 8.9。

```sh
node build.js
gradle -p android assembleDebug
```

调试包在 `android/app/build/outputs/apk/debug/`。发布构建可在 Linux 执行 `bash android/package-release.sh`，需设置 `ANDROID_HOME`，安装 Build Tools 35.0.1，并将 `PACT_SIGNING_DIR` 指向仓库外保存自己签名材料的目录。目录应含 `PactLock.p12`（别名 `pactlock-release`）和 `store.pass`。单独备份签名材料，不要提交。

## 端到端测试

查看[副本与重装防护验收步骤](testing-copy-protection.md)，涵盖 Windows 程序识别、Android 本机应用锁和 macOS 副本匹配。

按[服务端文档](https://github.com/Sloan-Yang/PactLock/blob/main/server/README.md)准备 Python 环境、PostgreSQL 和 Playwright。服务测试脚本会启动临时数据库和 API。不要使用个人资料或生产数据库。

```sh
npx playwright install --only-shell chromium
node tests/offline.cjs
node tests/device.cjs
node tests/android-asset.cjs
python server/tests/with_service.py python -m pytest server/tests -q
python server/tests/with_service.py node tests/pairing.cjs
python server/tests/with_service.py node tests/direct.cjs
python server/tests/with_service.py node tests/fallback.cjs
```

| 平台 | 测试方法 |
| --- | --- |
| Windows | 安装 Chrome 后执行 `python server/tests/with_service.py powershell -NoProfile -File tests/Windows.ps1`。`NativeInterop.cs` 在两个进程中检查身份、配对、拒绝、回复、离线重连和解绑。`native-client.cjs` 验证原生客户端与移动端共享协议的双向互通。 |
| macOS | 将 `RUNNER_TEMP` 设为独立的临时目录，运行 `python server/tests/with_service.py bash tests/macos-desktop.sh`，测试挂载、安装、本机锁定、代管、取消、重启和解锁。 |
| Android | 使用装有 APK 的独立 Android 15 AOSP 模拟器，界面为英语，建议 540 × 1080、240 dpi。执行 `PACT_ANDROID_SERIAL=emulator-5582 python server/tests/with_service.py node tests/android.cjs`，替换模拟器编号。它会通过系统文件管理器保存临时密钥并验证授权，允许通知时还会检查通知。测试后丢弃模拟器。 |

## 发布与网络复测

- **下载检查** 用 `node tests/mac-download.cjs v0.7.0 --download` 验证官网的两个下载入口、DMG 格式与 SHA-256。发布新版本时替换标签。省去 `--download` 只检查链接。
- **本地丢包模拟** 在支持非特权用户命名空间、`unshare`、`ip` 和 `tc netem` 的 Linux 上以普通用户运行 `python3 tests/tunnel-loss.py`。脚本在隔离网络中依次让一条、四条和八条回环连接丢包，检查重连与退出，不需要隧道令牌。
- **公网联调** 仅在获准向正式服务发送合成消息时使用。先执行 `node build.js`，再用 Node.js 22 和 Playwright 运行 `node tests/public-session.cjs --public 120`。末尾数字是发起申请前的秒数，范围 60 到 7200。可用 `PACT_BROWSER` 指定浏览器。测试使用两个临时资料，检查扫码、回执、拒绝、批准和解绑，并报告连接与同步次数。测试设备登记按服务端保留规则清理。

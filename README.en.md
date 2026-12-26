<p align="center">
  <a href="README.md" lang="zh-CN">简体中文</a> · <strong>English</strong>
</p>

<h1 align="center">PactLock</h1>

<p align="center">
  <strong>Lock the game. Take back your time.</strong><br>
  Choose a game or app that distracts you. Let someone you trust hold the key.
</p>

<p align="center">
  Download ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock.exe" title="Download for Windows"><strong>Windows</strong>&nbsp;<sub>EXE</sub></a> ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock-macOS.dmg" title="Download for macOS"><strong>macOS</strong>&nbsp;<sub>DMG</sub></a> ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock-Android.apk" title="Download for Android"><strong>Android</strong>&nbsp;<sub>APK</sub></a>
  <br>
  <sub>Free and open source · No account needed · Pair from anywhere</sub>
  <br>
  <sub><a href="https://github.com/Sloan-Yang/PactLock/blob/main/LICENSE">MIT license</a> · <a href="docs/privacy.md">Privacy policy</a> · <a href="docs/code-signing.md">Code signing policy</a></sub>
</p>

<p align="center">
  <a href="https://sloan-yang.com/pactlock/league-tour-en.mp4"><img src="docs/assets/league-preview-en.webp" width="100%" alt="Choose standard protection for League of Legends, pair with a friend, lock the game and unlock it with their approval"></a>
</p>

<p align="center">
  <a href="https://sloan-yang.com/pactlock/league-tour-en.mp4"><strong>▶ Watch the 40-second demo in 1080p</strong></a> ·
  <a href="https://sloan-yang.com/application/PactLock-EN">Website</a> ·
  <a href="https://sloan-yang.com/application/PactLock-EN#faq">FAQ</a>
</p>

Want to take a break from **League of Legends** until your last exam? Select the game folder on Windows, choose **使用普通防护** (standard protection), invite a friend to hold the key and confirm the lock after they accept. When you're ready to play again, your friend approves from their phone and you confirm the unlock on your PC.

**Pair once.** When both devices are online, PactLock delivers your friend’s approval automatically. You don’t need to send key files. Your friend can see the app name but can’t control your computer. Unlocking still requires their approval, even after the time you agreed on. [How to unlock offline](docs/guide.en.md#offline)

## Try it without locking anything

Open PactLock on both devices. The interface is in Chinese. The labels below match the buttons you'll see.

1. **Open the pairing screen.** On both devices, open PactLock. Choose **代管朋友程序** on Windows or **朋友设备** on Mac or Android.
2. **Pair once.** Either person selects **生成配对码**. The other enters the 12-character code or scans the QR code within five minutes. Compare all four groups of characters over a call. Confirm on both devices only if they match.
3. **Try a handoff and an unlock.** On the Windows keeper tab, choose **… → 管理朋友设备 → 测试配对**, then **委托保管** next to your friend. On a Mac, choose **测试配对** next to their device. After they accept, request a test unlock. Finish when you see **测试通过** on Windows or **双向签名核验通过** on Mac.

[Watch the demo with English captions](https://sloan-yang.com/application/PactLock-EN#guide) · [I was asked to hold a key](docs/guide.en.md#keeper) · [Where is the code?](docs/guide.en.md#pair)

## Lock your first app

| Step | On your device | On your friend's device |
| --- | --- | --- |
| Pick an app | Quit the app. On Windows, choose **其他程序 → 选择新程序**, check the EXE path and click **邀请保管**. On Mac, use **选择应用**, pick the `.app` and send the request. On Android, choose **锁本机 → 选择应用**, grant the permissions and invite a friend. | Check the person and app. Tap **同意保管** on a computer or **直接保管** on Android. |
| Lock | Once the receipt arrives, check the app and click **确认锁定**. Look for **已锁定**. | Save a private backup of this app's `.pkey` file. |
| Unlock | Click **申请解锁**. After approval, **confirm on Windows or Android with 确认解锁**. A Mac restores access automatically after verification. | Approve or decline the request, or send approval directly when the time comes. |

<p align="center">
  <a href="docs/assets/android-keeper.png"><img src="docs/assets/android-keeper.png" width="30%" alt="A friend can approve FocusDemo.exe on Android"></a>
  <a href="docs/assets/confirm-unlock.png"><img src="docs/assets/confirm-unlock.png" width="67%" alt="The matching Windows record remains locked until the owner confirms"></a>
</p>

> **Wait for your friend to back up the key before confirming a lock.** Restrictions on original desktop files survive restarts and network outages. If the key and its backup are lost, the server cannot replace them. You can cancel before locking. Once locked, unpairing or pairing again won't replace the original approval. [Unlock offline](docs/guide.en.md#offline)

## Choose a device

Download the [version for your device](https://sloan-yang.com/application/PactLock-EN#download). You and your friend can use different operating systems.

| Feature | Windows | macOS | Android |
| --- | :---: | :---: | :---: |
| Lock your own apps | ✅ | ✅ | ✅ |
| Hold keys for a friend | ✅ | ✅ | ✅ |
| Approve a remote unlock | ✅ | ✅ | ✅ |
| Manage key files offline | ✅ | ✅ | ✅ |
| System-wide WDAC protection | ✅ | ❌ | ❌ |

Windows 10 / 11 x64, macOS 13 or newer (Apple silicon and Intel), and Android 9 or newer. The Windows executable is unsigned. Apple has not notarized the Mac app. [Install or upgrade](docs/guide.en.md#install) · [Release notes and checksums](https://github.com/Sloan-Yang/PactLock/releases)

**Copies and reinstalls.** Keep the protection process running in the Windows tray or Mac menu bar to close recognized copies after launch. Android checks the package and signing identity in your current profile. Keep usage access, display over other apps and the foreground service enabled. [How it works](docs/guide.en.md#lock)

Unlock before updating, moving or uninstalling an app. Choose only nonessential apps you have permission to manage. A local administrator can still change device permissions.

**Playing League of Legends on the China servers?** Open **英雄联盟**, click the folder path and check the installation directory before inviting a friend. PactLock checks your PC and lets you choose the protection level for this lock.

- **Standard protection (使用普通防护)** covers the six original files in that installation. The tray guard closes recognized copies and reinstalls after launch. Your friend can use a phone.
- **Advanced protection (启用高级防护)** uses signed WDAC policies. It requires Secure Boot and a separate Windows PC for signing. It affects every account and may affect other regions. Full reboot and recovery on physical hardware remain unverified. Use an isolated, restorable test PC and [read the recovery guide](docs/windows-wdac.en.md) first.

## Help and development

[User guide and FAQ](docs/guide.en.md) · [Website](https://sloan-yang.com/application/PactLock-EN) · [Report a problem](https://github.com/Sloan-Yang/PactLock/issues) · [Build and test](docs/development.en.md) · [Self-hosting and API](https://github.com/Sloan-Yang/PactLock/blob/main/server/README.md)

[Home](../README.en.md) · [简体中文](guide.md) · **English**

# PactLock user guide

Choose someone you trust. Agree on when to unlock and how to handle an urgent request. Try the test flow first. Use PactLock only with consent on a device you control.

The apps use Chinese labels. The steps below include the exact labels you'll see.

[Install](#install) · [Pair and test](#pair) · [Lock my app](#lock) · [Hold a key](#keeper) · [Unlock](#unlock) · [Work offline](#offline) · [Upgrade](#move)

<a id="install"></a>

## What should each person install?

Each of you can use Windows, macOS or Android. Open both apps. They connect automatically and can be on different networks.

Before opening the app, read the [privacy policy](privacy.md) and [Code signing policy](code-signing.md). PactLock is applying to the SignPath Foundation for future Windows releases.

| Device | Install | Role |
| --- | --- | --- |
| Windows 10 / 11 x64 | [Download the EXE](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.0/PactLock.exe). Keep it in a stable location and double-click it. | Lock an `.exe`, hold a key, or sign a dedicated Windows policy. |
| macOS 13 or later | [Download the DMG](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.0/PactLock-macOS.dmg). Drag PactLock into Applications, eject the disk image and launch from Applications. | Lock a third-party `.app` you own or hold keys. One build supports Apple silicon and Intel. |
| Android 9 or later | [Download the APK](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.0/PactLock-Android.apk) and install it on the phone. | Lock third-party apps on the phone, keep keys, approve or decline requests and work with files offline. |

The Windows app has no publisher signature. The Mac app is locally signed and has not been notarized by Apple. Check the [release checksums](https://github.com/Sloan-Yang/PactLock/releases/tag/v0.7.0). If macOS cannot verify the app, check its source and read [Apple's guidance](https://support.apple.com/en-us/102445). Stop if the system reports malware or a damaged file.

> **League of Legends on the China servers**　Click the folder path on the game tab. Select the folder containing both Game and LeagueClient. Choose **使用普通防护** to let a friend help from a phone. Standard protection locks the six originals and the tray guard closes recognized copies and reinstalls after launch. For **启用高级防护** (signed WDAC), read the [protection and recovery guide](windows-wdac.en.md) first and use only an isolated, restorable test PC.

<a id="pair"></a>

## Try both directions before locking an app

This test never changes application permissions. If you have tested this pair before, [choose an app](#lock).

### 1. Find the pairing code

| Device | If you want to run a test | If a friend asked for help |
| --- | --- | --- |
| Windows | Open **代管朋友程序**. If already paired with someone else, choose **… → 管理朋友设备 → 添加设备**. | Open **代管朋友程序** too. |
| Mac | Open **朋友设备** in the top right. | Open the same **朋友设备** panel. |
| Android | Start the test from a computer. | Open **朋友设备**. Tap **＋ 添加设备** if you have already paired with someone else. |

**Only one person selects 生成配对码** (Generate code). Share the 12-character code privately. The other person enters it within five minutes and selects **连接朋友**. You can also scan the QR code on a phone or select an image of it. Generate a new code if it expires.

<p align="center">
  <a href="assets/friend.png"><img src="assets/friend.png" width="69%" alt="Generate or enter a code in the Windows app"></a>
  <a href="assets/android-pair.png"><img src="assets/android-pair.png" width="26%" alt="Android code entry, image import and camera controls"></a>
</p>

### 2. Verify both devices

Compare the four groups of characters on screen, in person or on a call. **Confirm on both devices only if every group matches.** Otherwise cancel and start over. A nickname helps you recognize the device next time. It stays on your device.

[Windows fingerprint screen](assets/pair-confirm.png) · [Mac Devices panel](assets/mac-devices.png)

### 3. Send a test request and get approval

1. On Windows open **代管朋友程序 → … → 管理朋友设备**. Click **测试配对** beside **添加朋友**, then **委托保管** next to your friend. On Mac select **测试配对** beside their device.
2. Your friend checks the test ID and selects **同意保管** on a computer or **直接保管** on Android. The receipt confirms they saved the test key.
3. Select **申请测试解锁** on Windows or **测试解锁** on Mac. Have your friend check the ID and approve the request.
4. Look for [测试通过 on Windows](assets/trial-passed.png) or **双向签名核验通过** on Mac. Finish the test. You keep the pairing, and the app will create a separate key for each real lock.

[Watch the 40-second walkthrough](https://sloan-yang.com/application/PactLock-EN#guide)

<a id="lock"></a>

## Lock an app on my device

**Quit the target app first.** Pick a nonessential app you have permission to manage. Avoid operating system, login, security, maintenance and emergency tools.

| Windows | Mac |
| --- | --- |
| Open **锁定本机程序 → 其他程序**. Select **选择新程序**, then an `.exe` on a local fixed NTFS drive. Check the path and click **邀请保管**. With several contacts, use **选择朋友**. If the list is empty, use **配对朋友** first. | Open **锁定本机程序 → 选择应用**. Choose a third-party `.app` owned by your account, pick your friend and select **发送保管申请**. System apps, links, nested apps, apps inside Library and PactLock itself are excluded. |
| The default lock affects all users of that file. | The lock applies to the selected app's main executable for your account. |

Ask your friend to [accept and back up the key](#keeper). When the receipt arrives, **check the application and path, then click 确认锁定**. Wait for **已锁定**. Restrictions on original desktop files survive a restart, network outage or quitting PactLock.

**On Android**

1. Pair in **朋友设备**. Open **锁本机**, grant usage access and allow display over other apps. Usage records stay on the device.
2. Tap **选择应用** and check the third-party app name and package. Tap **邀请保管**. Confirm with **确认锁定** after the receipt arrives. You can cancel with **取消委托** before confirming.
3. A lock screen appears when the app opens. To regain access, tap **申请解锁**. After approval, tap **确认解锁** on the phone.

**Copies, moves and reinstalls**

- The Windows tray and Mac menu bar guards close recognized copies and reinstalls in the current account after launch. Save your work first. When the guard quits, the original file stays restricted. For older standard locks, select **检查防护** on Windows or **启用副本防护** on Mac.
- Android recognizes reinstalls by package and signing identity within the current profile. Keep both permissions and the foreground service enabled. If the service stops, tap **恢复防护** in **锁本机**. Modified apps, other profiles and apps that reject overlays may be outside its scope.
- Unlock before updating, moving or uninstalling an app. If you have moved a desktop original, return it to its original location to restore its permissions.

[Find the Windows program picker](assets/new-program.png) · [See the League folder selector and standard lock notice](assets/league-standard.png)

<details>
<summary>Wrong app, different friend or missing key before locking</summary>

Select **取消锁定** on the app card before final confirmation. The pairing and exported files stay intact. Old receipts and late replies will be ignored. Delivered invitations cannot be recalled. [Windows example](assets/cancel-lock.png) · [Mac example](assets/mac-cancel-lock.png)

If your friend still has the right key, use the matching receipt. If neither of you has it, choose **重新生成密钥** or cancel with **取消锁定** and invite your friend again before locking.

Once a lock has started, even partially, or a signed policy has been submitted, keep all records and contact the original holder. Changing holders, resetting the key or unpairing cannot end it.

</details>

<a id="keeper"></a>

## My friend asked me to hold a key

Your key lets you approve a request to unlock one app. You can see the app name and request ID. You cannot control your friend's computer remotely.

| Your device | Accept an invitation | Save a backup |
| --- | --- | --- |
| Windows | Click **查看** in the banner or the number beside **代管朋友程序**. Check the details and select **同意保管**. | Use **… → 备份密钥**, checking the app and ID. |
| Mac | Open **代管朋友程序** and choose **同意保管**. | Open **… → 备份保管密钥** beside the entry. |
| Android | Check the invitation in **朋友设备** and tap **直接保管**. | Open **我代管的程序 → 备份密钥**. |

Your device generates a unique key for each real lock and sends the receipt automatically. **Keep a separate backup of the `.pkey` somewhere only you control.** Tell your friend once that is done. Never send them the private key. Clearing app data, reinstalling or losing the device can cost you the key. The server cannot replace it.

When you agree to unlock, select **给朋友解锁** on Windows or Android, or **同意解锁** on Mac. You can act first, or approve or decline an incoming request. Check the app and ID. You cannot revoke a signed approval remotely.

[Incoming request on Windows](assets/request-banner.png) · [Key backup on Android](assets/android-keeper.png)

<a id="unlock"></a>

## My friend approved. Why is the app still locked?

**Check the device that has the lock.** Windows or Android waits for you to click **确认解锁**. Mac restores access automatically after verifying the approval. Only a signed WDAC lock for League also requires a matching recovery package and system confirmation.

| Message | What to do |
| --- | --- |
| 许可等待发送 | Open the holder's app with an internet connection. The approval is queued. |
| 许可已发送 | Open PactLock on the locked device and let it receive the approval. |
| 已送达，等待对方在 Windows 上确认解锁 | The computer verified the approval. The person at the PC needs to confirm. |
| 已获授权，等待你确认 | Click **查看** in the Windows banner, check the app and path and click **确认解锁**. You can also confirm directly on the app card. |
| 等待确认解锁 | On Android, open **锁本机**, check the app and tap **确认解锁**. |
| 解锁许可已保留 | You chose **稍后** (Later). Click the number beside **锁定本机程序** to return to this approval. |
| 对方已解锁 | The computer restored access and sent confirmation back. |

[Windows banner](assets/permission-banner.png) · [Confirmation on the locked computer](assets/confirm-unlock.png)

<a id="offline"></a>

## Unlock offline

- **Already delivered.** An ordinary Windows lock can be confirmed offline. The holder receives completion when the PC reconnects.
- **Still in transit.** Both apps sync unexpired messages when they reconnect. Ordinary messages last seven days by default. Ask again from the same record after expiry.
- **Only file transfers are available.** Your friend can issue an approval using the original key.

| File | Who keeps it |
| --- | --- |
| `.pkey` | The holder's original private key. Back it up separately. |
| `.receipt` | Your friend sends this to let you start a lock. |
| `.release` | Your friend sends this to approve the end of one specific lock. |
| `.plrestore` | For signed Windows policies only. Your friend backs it up and sends it with the matching approval when unlocking. |

**For an existing lock**, your friend opens the original `.pkey` in **代管朋友程序 → … → 打开离线密钥** on Windows, **代管朋友程序 → 打开离线密钥** on Mac, or **离线文件** on Android. Ask them to generate a `.release` and deliver it privately. In the matching record on Windows, choose **导入解锁许可** or press Ctrl+O to import it and click **确认解锁**. On Mac select **导入许可**. On Android, open **锁本机**, tap **导入离线许可** on the matching app, pick the file and tap **确认解锁**. [Offline League recovery](windows-wdac.en.md)

**To start offline**, choose the program or game folder on Windows and press Ctrl+S or **生成锁定密钥** on Mac. Transfer the `.pkey` privately. After confirming your friend saved it, remove local, trash and synchronized copies from your side. Your friend signs a `.receipt`. Import it and confirm the lock. Existing Pact1 files remain compatible.

<a id="move"></a>

## Upgrades and troubleshooting

**Unlock the target before moving, updating or uninstalling it.** Back up every `.pkey` and matching `.plrestore` first. Keep records and signing certificates. Re-pairing does not transfer keys.

- **Windows** — Quit the old version from the tray using **退出 PactLock** or Ctrl+Q. Open the new app with the original account. The window's × button hides it in the tray. Keep `%LOCALAPPDATA%\PactLock\Records`.
- **Mac** — Quit the old app with ⌘Q. Keep the old app and `~/Library/Application Support/PactLock/Records`. When moving to the native app for the first time, pair again. Old contacts and held keys do not migrate automatically. An approval signed with the original key still works.
- **Android** — Update in place with an APK signed by the same publisher. Back up your keys before uninstalling an incompatible debug build. Keep Android System WebView up to date.
- **Earlier storage** — If the only copy of a key is in your old browser profile, [export existing keys and recovery files](https://sloan-yang.com/application/PactLock/backup) on that device and profile before clearing data. Complete the old unlock offline with the original key, then pair your installed apps. Old pairing codes cannot be reused.

<a id="remove"></a>

### Removing PactLock from Windows

First unlock your apps and check that access is restored. If you hold the only key for a friend, confirm with them that their app is unlocked or another working backup exists. If you used signed WDAC protection, follow the [recovery guide](windows-wdac.en.md) and confirm policy retirement with the administrator before removing PactLock. Deleting the EXE cannot restore permissions or retire a policy.

Unpair if needed, then choose **退出 PactLock** in the tray. If the copy guard still appears, select **退出本次副本防护**. You can now remove the portable `PactLock.exe`. Records under `%LOCALAPPDATA%\PactLock` and exported backups remain separate. Keep them until you have verified that nobody needs them for recovery.

### I can't find a request or reply

Open PactLock on the original devices. Check the Windows tray or Mac menu bar and Dock. Android alerts depend on notification permissions and background restrictions. Periodic sync (**定时同步**) also delivers messages. If you only saved a file and never sent a receipt, choose **已有密钥** on the holder's device and select the original file. Unpairing clears pending deliveries and does not unlock an app.

On Mac, if permissions cannot be changed, check app ownership and **System Settings → Privacy & Security → App Management**. Keep the original directory and record after an interruption and follow the prompts to resume.

### Privacy and support

Devices encrypt, sign and verify messages locally. The server handles public device keys, bindings, timing and message sizes. It cannot sign an unlock approval. When [reporting an issue](https://github.com/Sloan-Yang/PactLock/issues), include the OS version, steps and redacted screenshots. Keep codes, keys, approvals, recovery packages and personal records private.

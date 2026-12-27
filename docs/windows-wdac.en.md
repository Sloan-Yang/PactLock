[Home](../README.en.md) · [简体中文](windows-wdac.md) · **English**

# Windows protection for League of Legends

## Select the installation before inviting a friend

Quit the China client, launchers and updater. In **锁定本机程序 → 英雄联盟**, click the folder path and select the directory containing both Game and LeagueClient. Verify the location before sending an invitation. PactLock remembers your choice. To change it, first cancel a pending setup or finish unlocking an active one.

PactLock checks your PC before an invitation or offline export. If the folder was detected automatically, the prompt appears when you start setup. You can also open **启用高级防护** at the bottom of the game tab. Closing the dialog stops the current action. You can change your choice until you create the delegation.

![Protection options on a PC that supports direct deployment](assets/protection-direct.png)

- **使用普通防护 (standard protection)** restricts the six original files on a fixed local NTFS drive. Keep the tray guard running to close recognized copies and reinstalls after launch in your account. A friend using Windows, Mac or Android can hold the key. Unlock with their approval and your confirmation on this PC.
- **启用高级防护 (advanced protection)** uses signed WDAC to block matching programs before launch. A friend must sign on a separate Windows PC. On supported PCs, confirm the lock locally and grant administrator access for automatic deployment and verification. If the prompt says **需要管理员部署**, arrange deployment and recovery with the administrator first. An existing signed lock keeps its original protection even if a later check fails.

**If Secure Boot is off**, the dialog shows the [manual steps](assets/protection-manual.png). Back up your data and BitLocker recovery key first. Opening Windows Recovery does not restart your PC. Follow the manufacturer's guidance and [Microsoft's Secure Boot guide](https://support.microsoft.com/en-us/windows/security/secure-boot-enablement-guide). Do not switch a legacy BIOS installation directly to UEFI.

On supported ThinkPads, **检查并设置** checks firmware and disk prerequisites with administrator access. A firmware change requires a second confirmation. Restart at your convenience and reopen PactLock to verify the result. This step alone never deploys a game policy. You can choose standard protection without changing the firmware.

The deployment and recovery steps below apply to **signed protection**.

> [!WARNING]
> This policy affects every user of the computer and can affect other regions of the game. An incorrect policy or removal procedure can prevent Windows from booting. **Full reboot and policy retirement on physical hardware remain unverified.** Only use an isolated, restorable test PC with everyone's consent. Read [Microsoft's signed policy guidance](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/deployment/use-signed-policies-to-protect-appcontrol-against-tampering) before proceeding.

<a id="recovery-cleanup"></a>

## Do I have to restart to unlock?

**A green 已解锁 means you can play immediately.** After your friend sends the approval and matching recovery package, select **确认解锁** and confirm the Windows administrator prompt. PactLock verifies the active recovery policy, runs a built-in probe and checks execution rights on all six current game files. Direct deployments close the delegation and notify the holder as soon as these checks pass. You can start a new lock in the same session.

![Verified access and the option to start a new lock](assets/unlocked.png)

**Upgrading an existing lock.** Quit the old tray app and open [PactLock.exe](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.2/PactLock.exe) under the original Windows account. Keep the records, pairing and recovery package. An existing approval is still valid.

| Status | Next step |
| --- | --- |
| 可以解锁 | Select **继续解锁**. Once the recovery policy is active, PactLock can restore the remaining execution rights. |
| 已放行 | Select [**完成解锁**](assets/recovery-allowed.png) to close the previous delegation. Even after a game update, if all six files pass verification you can lock again immediately with no further approval for the old release. After a full restart, select **完成清理**. |
| 恢复待核对 | If game files are missing or invalid, let the update finish or repair the game, then select **刷新状态**. If Windows has yet to confirm policy activation, keep your records and select **继续核对** later. |
| 旧版防护待清理 | A legacy copy policy remains. Restart as prompted and select **继续解锁**. |

**Cleanup can wait.** [Microsoft’s removal guidance](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/deployment/disable-appcontrol-policies) requires a full restart after the signed update to deactivate firmware protection before removal. On a direct deployment, the next confirmed lock after that restart will attempt to verify and retire eligible recovery policies. Keep the records and never delete system files manually.

**Managed deployments.** On Windows 10 and Windows 11 before 24H2, the original administrator updates the policy. Select **继续解锁** when the administrator has activated the update. If it is effective immediately and the checks pass, you can play. Keep the record, choose **核对清理进度** after the next full restart, and have the administrator retire the policy through the original channel. That retirement requires another restart and verification.

<a id="paired-recovery"></a>

## Approved, but still waiting for the recovery package?

The `.release` records the holder’s consent. The `.plrestore` contains the signed recovery policy and the original policy prepared at signing. Keep both files and the existing pairing. Renaming an approval cannot provide the missing policy.

1. Quit older versions from the system tray on both PCs. Open [PactLock.exe](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.2/PactLock.exe) with the original Windows accounts and stay online for automatic sync.
2. A valid approval lets the owner retrieve the linked archive from the original holder automatically. The holder must still have the archive and the original association. Reconnect to retry, or select **重新请求**.
3. To send directly, the holder checks the contact and delegation in **代管朋友程序** and selects **给朋友解锁**. Opening the original backup key also recognizes the paired contact. A lock interrupted after guard delivery supports this path.
4. Once both items are verified, select **确认解锁** (**继续解锁** in earlier versions) and confirm the Windows prompt. Green **已解锁** means you can play. Managed deployments still require the original administrator.

![The owner has a verified approval and is waiting for the encrypted recovery package](assets/paired-recovery.png)

### Recovering from an older .release or working offline

The holder opens the original `.pkey` under the original signing account and selects **导出解锁文件**, or **… → 离线导出解锁文件** for a paired entry. Choose a new destination. PactLock writes and verifies a matching `.plrestore` and `.release`. An existing valid approval with the same name is preserved.

If asked, select the original `Keep-xxxxxxxx.plrestore` saved at signing. An older default backup next to the selected key is also recognized. Send both unlock files through a trusted channel and retain the private key. The owner places them in one folder and selects either with **导入解锁文件** or Ctrl+O. With a saved approval, select the recovery file alone under **… → 离线导入恢复包**. If the original account and independent backup both lack the recovery package, retain all records and contact the device administrator.

![The offline holder can export both verified unlock files in one step](assets/unlock-files.png)

### Missing .cip file or 0 / 6 originals

Windows may already be enforcing a signed policy. The count refers only to permissions on the six originals. The app checks [the Windows and EFI locations](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/deployment/deploy-appcontrol-policies-with-script#deploying-signed-policies) read-only and stops on conflicting copies.

For an approved release, follow the recovery steps above. To finish an interrupted lock, choose **继续锁定** to verify the submission and complete file restrictions. If an older version was only waiting for its reboot check, opening the upgraded client checks the existing protection without deploying it again.

## Does my friend need Windows?

| Task | What your friend needs |
| --- | --- |
| Hold a standard app key or sign an approval | Windows, macOS or Android. |
| Create and sign the game policy and its recovery | A separate Windows 10 or 11 x64 PC, including Home. The app includes certificate creation and policy signing. |
| Approve recovery later | The original paired device with the original key and the matching recovery package. This can be a Mac or an Android device. |

There are two private keys. Your friend uses the **app key** (`.pkey`) to sign a receipt or an approval for one lock. The **policy signing key** stays in the certificate store on their Windows PC. Both the lock and recovery policies are signed in advance. Later, your friend can send the pre-signed recovery package (`.plrestore`) without moving the policy signing key.

With just one Windows PC and one Mac, you can practice pairing and use standard app locks. You still need a second Windows PC to sign this policy.

## Check the target PC

Use `winver` to check the Windows version. Both paths require x64, UEFI Secure Boot, Windows PowerShell 5.1, administrator confirmation under the same account, and readable full-boot logs. Keep the game on a fixed local NTFS drive. Keep the installation directory and the records under `%LOCALAPPDATA%\PactLock\Records` intact.

| Target | How PactLock handles deployment |
| --- | --- |
| Windows 10 1903–22H2 or Windows 11 21H2–23H2 | Export a signed `.cip`. An administrator must deploy, update, and withdraw it through the same management channel. PactLock verifies it after restart using the Code Integrity logs. |
| Windows 11 24H2 and later | After administrator confirmation, PactLock uses CiTool and verifies enforcement immediately. It rechecks after the next full restart and sign-in. |
| Windows 10 1809 and earlier, or unmet prerequisites | No new signed lock. You can still practice pairing or use standard mode on supported devices. |

PactLock assigns a separate policy ID to each lock. See Microsoft's [feature availability](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/feature-availability), [deployment guidance](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/deployment/deploy-appcontrol-policies-with-script), and [policy retirement requirements](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/deployment/disable-appcontrol-policies). Exporting a file alone does not activate a policy. Existing records retain their original deployment method after an OS upgrade.

## Prepare the signing PC

Your friend needs a separate Windows 10 or 11 x64 PC (including Home), .NET Framework 4.7.2 or later and access to their own Personal certificate store and Windows key storage. PactLock includes the fixed game rules and signs locally through Windows. Signing requires no SDK, additional tools, scripts or Windows edition upgrade. The online service relays encrypted messages. The policy signing key stays on the signing PC.

<a id="signing-tools"></a>

### An older build reports missing ConfigCI or SignTool

If the previous version says **签名证书已就绪** (certificate ready), **keep the certificate, pairing, request and original `.pkey`**. Upgrading the signing PC alone resolves that prompt. Update both PCs to the current release to request recovery files automatically.

1. On the signing PC, exit the old app from the system tray. Run [PactLock.exe](https://github.com/Sloan-Yang/PactLock/releases/download/v0.7.2/PactLock.exe) under **the same Windows account**.
2. In **代管朋友程序**, verify the friend and request ID, then select **签发并回传** (sign and return). PactLock reuses the dedicated certificate for that request. For an expired request, the owner can select **重新申请签名** or **发送签名请求**.
3. Confirm signing. PactLock saves the encrypted recovery package under your Windows account and returns the lock package. Use **… → 备份密钥** and **备份恢复包** to keep independent backups. For a signing test, stop before **确认锁定** on the target.


### Create a signing certificate for the first time

For paired custody, choose **保管并签发** and review the scope. PactLock reuses the dedicated certificate for this delegation or creates one when needed. For offline signing, open the original key, choose **签发 WDAC 策略** and select the `.plwdac` file. Choose or create the certificate when prompted.

![Create a dedicated certificate for an offline request](assets/create-certificate.png)

Windows CNG creates a separate 3072-bit, non-exportable, signing-only RSA key for each request. The three-year SHA256RSA self-signed test certificate goes into the current user's Personal store. Retain that Windows profile through verified recovery. Keep the signing key, PIN and certificate store backups on the key holder's side. The certificate does not establish Microsoft trust in PactLock.

For offline signing, a certificate administrator can provision a compatible certificate. Use **选择已有证书** to select a valid SHA256RSA end-entity code-signing certificate with a non-exportable local signing key of 2048, 3072 or 4096 bits.

If creation or retrieval fails, check the original account, system time and permissions. Keep the original records and keys intact. Managed PCs may require administrator assistance.

## Use paired Windows devices

1. Quit the previous tray app on both PCs. Run PactLock under the original Windows accounts. On the target, close the game and its launchers. Open **锁定本机程序 → 英雄联盟**, click the folder path, check the installation directory and choose **启用高级防护**. Pair once or use an existing friend. Check the device and select **邀请保管** or **选择朋友**.
2. In **代管朋友程序**, the friend checks the person, game and ID. **保管并签发** approves this single delegation. Only its first matching signing request can use that approval within two minutes. After a timeout, restart or retry, approve the new request with **签发并回传**.
3. PactLock saves the recovery package locally and returns only the lock package. The friend uses **… → 备份密钥** and **备份恢复包** to safeguard the `.pkey` and `.plrestore` and opens **查看签名证书指纹**.
4. The owner selects **确认锁定** after delivery. Check the game folder, policy scope and certificate SHA-256 in the administrator dialog. Compare the full fingerprint with the friend by phone or in person before confirming.
5. **Direct deployment.** The indicator turns green after policy readback, the block probe and checks of all six originals succeed. At the next sign-in after a full restart, PactLock rechecks Windows activation events, blocking and file restrictions. Only a failed check raises an alert.
6. **Managed deployment.** Save the `.cip`, arrange deployment with your administrator, restart and select **核验或导出**. Export alone cannot establish enforcement.

![Friend approves one paired policy request](assets/league-approve.png)

![Live lock and one unlock request button](assets/locked.png)

For direct deployment, the confirmation describes a temporary per-user startup entry named `PactLock - Verify game protection`. Signing out, sleeping and Fast Startup cannot satisfy the check. PactLock removes the matching entry after observation, a delegation change or release. If the executable moved or startup was disabled, opening PactLock catches up. Observation cannot deploy or remove a policy.

PactLock stays connected in the tray. Messages normally expire after seven days. Use **重新申请签名** or **发送签名请求** to retry. A new request supersedes old replies. **重新回传** resends the package already approved.

## Exchange files or use a non-Windows key holder

If the original paired device is a Mac or an Android device, keep that pairing. Your friend can securely transfer their backup of the original `.pkey` to a separate Windows PC they control for signing.

1. After receiving a receipt on the target, press Ctrl+S to export the signing request and give the `.plwdac` request to the original key holder. For a fully offline lock, first select the directory, press Ctrl+S to export the key, transfer the `.pkey` securely, remove local copies, and import their `.receipt`.
2. On their Windows PC, the friend opens the original `.pkey`, chooses **签发 WDAC 策略**, and selects the request and certificate. Save and independently back up the `.plrestore`. Send **only the `.plguard`** to the owner at this stage.
3. The owner uses **导入并锁定** or presses Ctrl+O to import the package and completes the fingerprint and deployment checks above.
4. Once the original paired device receives the lock notice, the friend can select **关联恢复包** beside the matching entry and choose its `.plrestore`. They can later approve recovery from that device. Pairing another device does not transfer an existing lock to it.

## Restore access

1. On the original paired device, the friend selects **给朋友解锁**. The signed approval and the linked recovery package travel together. For a fully offline lock, send both the `.release` and matching `.plrestore` through a trusted channel. An approval alone cannot retire a signed policy.
2. The owner waits for both items or imports them, selects **确认解锁**, then confirms the Windows administrator prompt. PactLock checks the approval, both policy signatures, the certificate, and the installed policy. A managed deployment requires the administrator to install the verified, higher-version recovery policy through the original channel. Once activated, select **继续解锁**.
3. PactLock verifies the active recovery policy, runs a harmless probe and restores execution rights only on originals belonging to this lock. PactLock checks the product information and execution rights of replacements without changing their permissions. When **已解锁** is green, you can play. [Follow the cleanup instructions for your deployment](#recovery-cleanup) later.

## If something goes wrong

- **Before commitment** you can replace the key on an unrestricted request, even if a receipt or guard is cached. Once deployment starts or is handed off, keep the original records and contact the administrator. An uncertain installation must be checked before a retry.
- **After an interruption** reopen the same record and follow the verification prompts. If a file is missing, a signature differs, or Windows cannot confirm activation, preserve all records and backups. Contact the certificate and device administrators. Do not manually remove policy files or disable Secure Boot.
- **Legacy locks** using file permissions or earlier unsigned protection retain their original approval path. After upgrading to signed protection, recovery requires both approval and the matching recovery package.

## What the checks cover

The lock restricts six original executables on the selected installation. Five internal file names are also subject to system-wide rules. The generic TCLS sign-in program is restricted only at its original location. PactLock won't terminate a running game. An optional block notification uses a visible user event task. Disable it before moving PactLock.

The app checks the policy template, the update signer, both device identifiers, and the local certificate stores. Those checks cannot establish physical separation or guarantee protection against a fully privileged administrator. Automated tests compare both signed policies byte for byte against Microsoft tooling and simulate policy activation and restarts.

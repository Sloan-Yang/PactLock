[PactLock](../README.en.md) · [简体中文](#zh) · [Code signing policy](code-signing.md)

# PactLock privacy policy

This policy covers the Windows, macOS and Android clients and the public PactLock relay. It describes PactLock 0.7.1 as of 27 December 2026.

**The app connects automatically when opened online, even before you pair.** It contacts `api.sloan-yang.com` to register the device and check for messages. No personal account is required. If you want to use only [offline files](guide.en.md#offline), keep the device offline while using PactLock. The Windows app has no in-app switch to disable sync. It retries when connectivity returns.

## Who can see what

| Recipient | Information and purpose |
| --- | --- |
| Your device | PactLock keeps device keys, local contact labels, lock records and the location or identity of selected apps. Windows uses account-bound data protection for the device profile and key vault. Protect any exported key and recovery files separately. |
| Your chosen friend | Devices encrypt and sign requests and responses. The other device can read the selected app's name, request identifiers, approval status and any associated recovery messages sent to it. Your friend can approve or refuse a request. Pairing gives them no remote desktop access. |
| PactLock relay | The service authenticates devices and routes messages using device IDs, public keys, pairing proofs, sender and recipient IDs, timestamps, message sizes and encrypted messages. It processes source IP addresses for abuse prevention and stores hashed rate-limit identifiers. The relay does not receive the private keys used to sign unlock approvals. |

For copy protection, the desktop guard checks running applications locally and can close matching copies. Android uses the permissions you grant to check app usage and the identity of the foreground package locally. PactLock does not send a list of running apps to the relay.

The public relay uses [Cloudflare](https://www.cloudflare.com/privacypolicy/) for network delivery. Cloudflare can process connection information such as IP addresses. If you use [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) for downloads, feedback or stars, GitHub handles those visits under its own policy.

## Product statistics

The relay uses registrations, confirmed pairings and successful syncs to count new, paired and daily active devices and day-seven returns in Beijing time. Background syncs count. A device record keeps its latest sync date and whether it has paired or reported a successful lock. The private dashboard receives totals. It cannot connect a download to a device.

**Sharing your platform, PactLock version and successful locks is optional and off by default.** Switch 分享使用统计 on or off in the Windows tray menu, the Mac menu bar icon, or at the bottom of the Android pairing page. Reports use the existing authenticated connection. A random event number prevents duplicate lock counts. Reports exclude app names, file paths, lock identifiers, keys and messages. Turning sharing off stops new reports and leaves previous totals intact.

The [download site](https://sloan-yang.com/application/PactLock-EN) counts page views, installer clicks and requests via download links and the Android QR code. A random daily browser value in local storage helps count unique visitors. The site replaces it on a new day, honors Do Not Track and Global Privacy Control and sends no browser value with link or QR requests. Hosting and delivery providers process connection details. Clear site storage to remove the local value. The relay clears daily deduplication hashes after the day ends. Aggregate counts are kept without an expiry. A request does not establish that installation succeeded.

## Retention and controls

- Pairing codes expire after five minutes. The service keeps confirmed pairings until unpaired. Unpairing removes that link and its queued messages from the live database. It leaves local locks and copies already received by either party in place.
- The relay clears the encrypted payload when the recipient acknowledges delivery. It retains delivery metadata for duplicate detection until expiry. Clients normally set a seven-day expiry. The server accepts delivery windows of up to 30 days and periodically removes expired entries.
- The relay removes device records older than 30 days when they have no pairing, invitation or active replay protection records. Separate server backups and local exports may outlast these periods. See the [service implementation](https://github.com/Sloan-Yang/PactLock/blob/main/server/pactlock/service.py).
- On Windows, closing the window can leave PactLock connected in the tray. Choose **退出 PactLock** to stop sync. The separate copy guard has its own exit control. See [removing PactLock](guide.en.md#remove) before deleting files.

For privacy questions, contact [the maintainer](https://github.com/Sloan-Yang). Keep codes, private keys, personal records, unredacted screenshots and recovery packages out of public issues.

<a id="zh"></a>

## PactLock 隐私说明

本说明适用于 Windows、macOS、Android 客户端和 PactLock 公共转发服务，内容对应 2026 年 12 月 27 日发布的 PactLock 0.7.1。

**联网打开应用时，即使还没有配对，客户端也会自动连接 `api.sloan-yang.com`，注册设备并检查消息。** 无需个人账号。Windows 版当前没有关闭同步的独立开关。如果只想使用[离线文件](guide.md#offline)，请在使用期间保持设备离线，恢复联网后应用会自动重试。

### 谁可以看到哪些信息

- **本机**保存设备密钥、联系人备注、委托记录、所选应用的位置或标识。Windows 使用当前账户的数据保护功能保存设备资料和密钥库。请单独保管导出的密钥和恢复文件。
- **配对的朋友**能看到发给自己的应用名称、请求编号、授权状态和相关恢复消息。双方设备对消息加密、签名并验签。朋友可以批准或拒绝申请，配对不会授予远程桌面权限。
- **转发服务**使用设备编号、公钥、配对凭据、收发双方标识、时间、消息长度和密文来认证设备并投递消息。服务会处理来源 IP 以限制滥用，限流表保存经过散列的标识。签发解锁许可的私钥不会交给转发服务。

桌面端的副本防护在本机检查运行中的应用，可以关闭匹配的副本。Android 在授权后于本机检查应用使用情况和前台应用身份。运行中的应用列表不会发给转发服务。

公共转发服务使用 [Cloudflare](https://www.cloudflare.com/privacypolicy/) 提供网络传输，可能由其处理 IP 等连接信息。访问 [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) 下载、反馈或收藏时，适用 GitHub 的隐私政策。

### 产品统计

服务使用已有注册、双方确认配对和同步记录，按北京时间统计新增、配对、日活跃设备及第 7 日留存。后台同步也计入活跃。设备记录保留最近同步日期、是否完成过配对和是否上报过锁定成功。私有看板只展示汇总数字，无法把某次下载和具体设备关联起来。

**系统、PactLock 版本和锁定成功次数由用户自愿分享，默认关闭。** 可在 Windows 托盘图标右键菜单、Mac 菜单栏图标或 Android 配对页底部切换「分享使用统计」。上报使用已有设备身份认证，锁定事件带一个随机编号用于去重。不含程序名、文件路径、委托编号、密钥或消息内容。关闭后停止新上报，已汇总的数字会保留。

[官网](https://sloan-yang.com/application/PactLock)统计页面访问、下载按钮点击、固定下载链接和 Android 二维码请求。网页在浏览器本地存储一个每日随机标识，用于当天访客去重，跨日访问时替换。清除站点数据可删除此标识。网页遵循「请勿跟踪」及全球隐私控制信号。固定链接和二维码请求不发送访客标识。网站托管和网络服务商会处理连接信息。服务在当天结束后清理去重散列，长期保留按天汇总的数字。下载请求无法证明安装成功。

### 保存期限和用户选择

- 配对码五分钟后失效。已确认的配对保留到解绑为止。解绑会从在线数据库删除该关系及排队中的消息，双方已收到的内容和本机锁定仍然保留。
- 收件端确认送达后，服务清除消息密文，保留投递记录用于去重，直到消息到期。客户端默认投递期限为七天，服务端最多接受三十天，过期记录会定期清理。
- 创建超过三十天、没有配对关系、邀请和有效防重放记录的设备资料会被清理。服务器备份和本机导出文件可能保留更久。可查看[服务端实现](https://github.com/Sloan-Yang/PactLock/blob/main/server/pactlock/service.py)。
- Windows 关闭窗口后应用可能仍在托盘联网，选择「退出 PactLock」可停止同步。副本防护有独立的退出操作。删除文件前请查看[移除说明](guide.md#remove)。

隐私问题可联系[项目维护者](https://github.com/Sloan-Yang)。请勿在公开反馈中上传配对码、私钥、个人记录、未遮挡的截图或恢复包。

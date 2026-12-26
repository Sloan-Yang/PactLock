<p align="center">
  <strong>简体中文</strong> · <a href="README.en.md" lang="en">English</a>
</p>

<h1 align="center">网瘾戒毒锁 · PactLock</h1>

<p align="center">
  <strong>把冲动锁住，把时间还给自己。</strong><br>
  锁定那些让你无法自拔的游戏和应用，把解锁的权力交给你信任的人。
</p>

<p align="center">
  免费下载 ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock.exe" title="下载 Windows 版"><strong>Windows</strong>&nbsp;<sub>EXE</sub></a> ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock-macOS.dmg" title="下载 macOS 版"><strong>macOS</strong>&nbsp;<sub>DMG</sub></a> ·
  <a href="https://sloan-yang.com/pactlock/download/PactLock-Android.apk" title="下载 Android 版"><strong>Android</strong>&nbsp;<sub>APK</sub></a>
  <br>
  <sub>免费开源 · 无需注册 · 支持异地配对</sub>
  <br>
  <sub><a href="https://github.com/Sloan-Yang/PactLock/blob/main/LICENSE">MIT 许可证</a> · <a href="docs/privacy.md#zh">隐私说明</a> · <a href="docs/code-signing.md#zh">Code signing policy（签名政策）</a></sub>
</p>

<p align="center">
  <a href="https://sloan-yang.com/pactlock/league-tour.mp4"><img src="docs/assets/league-preview-zh.webp" width="100%" alt="选择英雄联盟目录和普通防护，配对朋友并委托保管，最后由朋友批准、本机确认解锁"></a>
</p>

<p align="center">
  <a href="https://sloan-yang.com/pactlock/league-tour.mp4"><strong>▶ 观看 1080p 演示 · 40 秒锁定与解锁英雄联盟</strong></a> ·
  <a href="https://sloan-yang.com/application/PactLock">官网</a> ·
  <a href="https://sloan-yang.com/application/PactLock#faq">常见问题</a>
</p>

想等考完试再玩**英雄联盟**？你在 Windows 上选好游戏目录，点「使用普通防护」，邀请朋友保管密钥，对方同意后点「确认锁定」。考完试，朋友在手机上点「给朋友解锁」，你在电脑上点「确认解锁」，就能重新打开游戏。

**两台设备只需配对一次。** 在线时，PactLock 会自动把朋友的解锁许可发回你的设备，不用手动传文件。朋友能看到应用名称，不能远程操作你的电脑。什么时候解锁由你们约定，到点后仍需朋友同意。[离线时怎么解锁？](docs/guide.md#offline)

## 第一次用，先试一次配对

这次演练不会锁住任何程序。你和朋友各准备一台设备。

1. **打开配对页。** 两端都打开 PactLock。Windows 点「代管朋友程序」，Mac 或 Android 打开「朋友设备」。
2. **两人配对。** 一方点「生成配对码」，另一方在 5 分钟内输入 12 位码或识别二维码。通话核对四组字符，全部相同再各自确认。
3. **试一次保管和解锁。** Windows 在代管页点「… → 管理朋友设备 → 测试配对」，选好朋友后点「委托保管」。Mac 点朋友旁的「测试配对」。朋友同意后，申请测试解锁。看到「测试通过」或「双向签名核验通过」就可以结束演练。

[看锁定演示](https://sloan-yang.com/application/PactLock#guide) · [我收到了保管邀请](docs/guide.md#keeper) · [配对码在哪里？](docs/guide.md#pair)

## 锁住一个应用

| 什么时候 | 你在本机做什么 | 朋友做什么 |
| --- | --- | --- |
| 选好应用 | 退出目标程序。Windows 选「其他程序 → 选择新程序」，核对 EXE 路径，再点「邀请保管」。Mac 点「选择应用」，选好 `.app` 后发送保管申请。Android 点「锁本机 → 选择应用」，按提示授权，再邀请朋友。 | 核对名字和应用，电脑点「同意保管」，Android 点「直接保管」。 |
| 开始锁定 | 收到回执后，核对应用并点「确认锁定」。看到「已锁定」就完成了。 | 把这次的 `.pkey` 密钥备份到自己保管的安全位置。 |
| 想再打开 | 点「申请解锁」。**Windows 和 Android 还要在本机点「确认解锁」**。Mac 验证许可后自动恢复。 | 可以同意或拒绝申请，也可以在约定时间主动发出解锁许可。 |

<p align="center">
  <a href="docs/assets/android-keeper.png"><img src="docs/assets/android-keeper.png" width="30%" alt="朋友在 Android 上为 FocusDemo.exe 点给朋友解锁"></a>
  <a href="docs/assets/confirm-unlock.png"><img src="docs/assets/confirm-unlock.png" width="67%" alt="Windows 已收到同一份授权，应用仍锁定，右下方可选稍后或确认解锁"></a>
</p>

> **锁定前请确认朋友已经备份密钥。** 电脑上的原件限制在断网和重启后仍然生效。密钥和备份都丢失时，服务器无法补发。正式锁定前可以取消。锁定后，解绑或重新配对都不能替代原保管人的授权。[断网怎么解锁？](docs/guide.md#offline)

## 选哪个版本

两人分别[下载自己设备对应的版本](https://sloan-yang.com/application/PactLock#download)，可以使用不同的系统。

| 功能 | Windows | macOS | Android |
| --- | :---: | :---: | :---: |
| 锁定自己的应用 | ✅ | ✅ | ✅ |
| 代管朋友的应用 | ✅ | ✅ | ✅ |
| 远程批准解锁 | ✅ | ✅ | ✅ |
| 离线密钥管理 | ✅ | ✅ | ✅ |
| WDAC 整机防护 | ✅ | ❌ | ❌ |

支持 Windows 10 / 11 x64、macOS 13 及以上（Apple 芯片和 Intel）、Android 9 及以上。Windows 程序尚无发布者签名，Mac 应用尚未经过 Apple 公证。[安装与升级](docs/guide.md#install) · [版本说明与校验值](https://github.com/Sloan-Yang/PactLock/releases)

**副本与重装**　Windows 托盘或 Mac 菜单栏中的防护程序会在识别到副本启动后将它关闭。Android 需要使用情况访问、悬浮窗权限和前台服务，可拦截当前用户下包名和签名匹配的重装应用。[查看使用条件](docs/guide.md#lock)

更新、移动或卸载前请先解锁。只用于自己有权管理的非关键程序，完整管理员权限仍可能改变本机限制。

**要锁国服英雄联盟？** 在「英雄联盟」页点击文件夹路径，选好安装目录再邀请朋友。PactLock 会先检查电脑条件，再让你选择这次的防护方式。

- **普通防护**　限制当前目录的 6 个原件，托盘防护会关闭可识别的副本和重装版本。朋友可以用手机代管。
- **高级防护**　使用签名 WDAC 策略，在游戏启动前拦截。需要安全启动和另一台 Windows 签发，对全机生效，可能影响其他区服。实机重启和完整恢复尚未验证，仅限可还原的隔离测试机。[查看防护与恢复指南](docs/windows-wdac.md)

## 更多帮助

[使用指南与常见问题](docs/guide.md) · [官网](https://sloan-yang.com/application/PactLock) · [报告问题](https://github.com/Sloan-Yang/PactLock/issues) · [构建与测试](docs/development.md) · [自建服务与 API](https://github.com/Sloan-Yang/PactLock/blob/main/server/README.md)

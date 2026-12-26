[PactLock](../README.en.md) · [简体中文](#zh) · [Privacy policy](privacy.md)

# Code signing policy

**The Windows executable is unsigned.** PactLock is applying to the SignPath Foundation for future Windows releases. Check the [release notes and SHA-256 checksums](https://github.com/Sloan-Yang/PactLock/releases) for the version you downloaded. If the checksum differs or a promised signature is missing or invalid, stop and report the download source and version.

## Proposed Windows signing process

1. [@Sloan-Yang](https://github.com/Sloan-Yang) maintains the repository, reviews outside contributions and is the release approver. Signing requires multi-factor authentication on GitHub and SignPath.
2. [GitHub Actions](https://github.com/Sloan-Yang/PactLock/actions/workflows/clients.yml) builds and tests `PactLock.exe` from the public repository. Only the project's own Windows executable is in scope. The approver must check the source revision, build result, product name and version before manually approving each signing request.
3. For each signed release, the maintainer will verify the Authenticode signature and timestamp, publish the checksum of the final file and identify the publisher in the release notes.

The following credit applies only to releases signed through the program after approval.

> Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

Signatures on unlock approvals and [Windows application control policies](windows-wdac.en.md) use separate keys. The release certificate would never be used for those operations.

PactLock's own code is available under the [MIT license](https://github.com/Sloan-Yang/PactLock/blob/main/LICENSE). The [Windows QR library](https://github.com/Sloan-Yang/PactLock/blob/main/windows/ZXing-LICENSE.txt) and [Android QR libraries](https://github.com/Sloan-Yang/PactLock/blob/main/android/ui/vendor/LICENSES.txt) retain their upstream licenses.

<a id="zh"></a>

## Windows 发布签名政策

**Windows 版尚无发布者签名。** PactLock 正在申请 SignPath Foundation 的开源签名服务，供后续 Windows 版本使用。请核对下载版本对应的[发布说明与 SHA-256 校验值](https://github.com/Sloan-Yang/PactLock/releases)。如果校验值不符，或发布说明标为已签名但文件缺少有效签名，请停止使用并反馈下载来源和版本。

[@Sloan-Yang](https://github.com/Sloan-Yang) 负责维护代码、审核外部贡献和批准发布。计划启用签名时，维护者须在 GitHub 和 SignPath 启用多因素认证，逐次核对源码提交、[自动构建与测试](https://github.com/Sloan-Yang/PactLock/actions/workflows/clients.yml)结果、产品名及版本，再人工批准签名。签名只涵盖本项目的 `PactLock.exe`。发布前会验证签名与时间戳，并公布最终文件的校验值和发布者。

申请获批并实际签名的版本将注明由 SignPath.io 免费提供代码签名，证书由 SignPath Foundation 提供。解锁许可与 [Windows 整机防护策略](windows-wdac.md)使用独立的密钥。详情见[隐私说明](privacy.md#zh)。

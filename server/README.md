# PactLock 设备服务

FastAPI 负责设备认证、双向绑定、转发加密消息以及 WebSocket 提醒。PostgreSQL 持久保存公开设备凭据、双方签名和待投递的密文。锁定记录和签发解锁许可的私钥由客户端保管。服务端没有修改电脑权限、代签许可、找回私钥或下载密钥的接口。

## Ubuntu 一键部署

支持普通用户拥有的 Ubuntu 22.04 或 24.04 x86_64 服务器。以下命令假设已经配置了名为 `my-server` 的 SSH 别名、登录凭据和可信主机指纹。检查目的路径，使用本项目专用目录。

```bash
bash server/deploy.sh my-server
# 在 WSL 中复用 Windows OpenSSH 和已经配置的别名
PACT_SSH=ssh.exe bash server/deploy.sh my-server
```

默认目录是远程用户的 `$HOME/Workspace/PactLock`。可用第二个参数指定另一个专用目录。部署脚本只上传源码、清单、测试和可选的依赖缓存。在服务器本地也可进入已经放好服务端源码的目录运行 `bash install.sh`。重复运行会保留数据库、配置和本地备份，更新服务文件并重启 API。依赖升级前先备份。若检测到 PostgreSQL 运行包版本变更，安装程序会提示先备份并停止原实例。

服务器需要 Bash、curl、tar、dpkg-deb、flock、Python 3 及 venv、Ubuntu 的 PostgreSQL 动态库依赖、用户级 systemd。部署脚本不要求 Docker、root 或系统 PostgreSQL 实例。运行时从 PGDG 提取经 SHA-256 核对的 PostgreSQL 17 和 libpq，在独立虚拟环境中用锁定散列安装 Python 依赖。网络受限时，可事先将与系统匹配的 `deploy/*.packages` 所列 deb 放在 `cache/`，并在相同 Python 版本与平台上运行以下命令准备 `cache/wheelhouse/`。

```bash
python3 -m pip download --only-binary=:all: --no-deps --require-hashes -r requirements.txt -d cache/wheelhouse
```

| 位置 | 内容 |
| --- | --- |
| `pactlock/`、`tests/`、`deploy/` | Python 应用、建表脚本、兼容性测试、软件包清单 |
| `.venv/`、`runtime/pg17/`、`cache/` | 虚拟环境、独立数据库程序和依赖缓存 |
| `data/postgres/`、`run/` | 数据库集群、权限为 0700 的 Unix 套接字和安装锁 |
| `config/api.env`、`services/`、`logs/` | 私有配置、用户服务定义、运行日志 |
| `backups/` | 仅由手动备份命令产生的数据库快照 |

用户服务只在 systemd 的用户目录创建链接。程序、数据、配置、依赖和应用日志保留在部署目录。检查 `loginctl show-user "$USER" -p Linger`，结果应为 `yes`，以便服务器重启或 SSH 注销后继续运行。若为 `no`，请由服务器管理方按本机管理要求启用用户驻留。

```bash
cd "$HOME/Workspace/PactLock"
systemctl --user status pactlock-postgres pactlock-api
curl --noproxy '*' -fsS http://127.0.0.1:18761/healthz
tail -n 40 logs/api.log
bash backup.sh
```

健康检查应返回 `{"service":"pactlock","protocol":2}`。API 仅绑定 `127.0.0.1:18761`。数据库关闭 TCP，使用 Unix 套接字和 peer 身份映射。应用以独立的非超级用户 `pactlock_api` 工作。备份脚本生成 pg_dump 自定义格式并验证目录清单。备份含设备关系和密文，需限制访问和保留时间。实施恢复前先将快照还原到新的隔离数据库核查，避免覆盖在用数据。数据库备份无法恢复保管人的私钥。检查磁盘空间和日志大小，尤其是在多人共享的服务器上。

## 公网服务与本机联调

官方客户端启动时自动连接 `https://api.sloan-yang.com` 与 `wss://api.sloan-yang.com/v2/events`。短暂断网后自动补收未过期消息。无法联网时，仍可离线签发许可。服务管理人员可检查[健康状态](https://api.sloan-yang.com/healthz)。

如需单独调试后端，可在有服务器访问权限的开发电脑上使用本机端口转发。

```bash
ssh -NT -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -L 127.0.0.1:18761:127.0.0.1:18761 my-server
```

转发仅供开发人员检查后端，发布版没有服务器切换入口。调试时访问 `http://127.0.0.1:18761/healthz`。端到端回归使用 `server/tests/with_service.py` 启动的临时服务及独立数据库。关掉转发再运行测试，避免端口冲突。Windows 测试专用编译符号为 `PACT_LOCAL_FIXTURE`，Android 界面和跨端协议测试使用 `tests/local-client.cjs` 准备的独立副本。

## 获得学校网络许可后启用 Cloudflare Tunnel

常规部署和测试不会打开隧道或修改 DNS。先确认学校允许该用途、目标域名和对外提供的服务范围。使用已获准的 Cloudflare 账户和可路由的 DNS 区域，参阅 [Cloudflare 的隧道配置](https://developers.cloudflare.com/tunnel/setup/) 和 [DNS 路由](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/routing-to-tunnel/dns/)。域名若由其他供应商托管，先核对 [部分区域接入条件](https://developers.cloudflare.com/dns/zone-setups/partial-setup/)，保留原站点和邮件记录。不要直接替换整域 NS，也不要覆盖仍在使用的 API 记录。

1. 在 Cloudflare 创建独立的远程管理隧道，将唯一公开应用 `api.sloan-yang.com` 路由至 `http://127.0.0.1:18761`，启用 WebSocket，禁用接口缓存。不要为数据库、SSH 或其他端口添加路由。
2. 通过安全渠道将隧道令牌写入 `config/tunnel.token`，仅由服务用户拥有，权限 0600。令牌不要写入命令行、仓库、截图或聊天。脚本会在确认许可且令牌就绪后下载 [cloudflared 2026.12.2](https://github.com/cloudflare/cloudflared/releases/tag/2026.12.2)，核对 SHA-256 后装入 `runtime/cloudflared`。网络受限时可预先放入 `cache/cloudflared-linux-amd64-2026.12.2`。已有运维人员自行核验、支持 [--token-file](https://developers.cloudflare.com/tunnel/reference/run-parameters/) 的 `runtime/cloudflared` 时沿用该文件。
3. 在部署目录执行 `bash tunnel.sh --school-approved`。它通过用户级 systemd 启动隧道服务，并允许本机连接器传入来源 IP 供限流使用。API 仍仅在回环地址监听。
4. 从不同网络验证 `curl -fsS https://api.sloan-yang.com/healthz`，再打开两台设备上的应用，检查实时上线、消息送达、离线补收、拒绝与同意。公网服务需要 HTTPS 和 WSS，客户端不会跟随重定向。
5. 停止连接器时运行 `bash tunnel.sh stop`，再按实际需要从 Cloudflare 移除公开路由并吊销令牌。不会更改本地锁定。

默认通过 TCP 7844 建立 HTTP/2 隧道，客户端仍使用 HTTPS 和 WebSocket。一个 `pactlock-tunnel` 服务管理同一隧道的[两个连接器实例](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/configure-tunnels/tunnel-availability/)，错开启动。每个实例独立重连。学校的出口、服务器和数据库仍为两者共用，整条线路中断时可能暂时无法访问。

连接器可能仍显示运行，但 TCP 数据已经无法送达。默认模式下，`deploy/tunnel_guard.py` 每两秒检查自己启动的连接器所拥有的 TCP 7844 连接。若同一实例全部已建立的连接连续两次都有积压数据且各自至少发生三次未恢复的重传超时，只重建该实例。每个实例两次启动至少间隔 20 秒。检测依赖 Linux 的 [TCP 状态表](https://docs.kernel.org/networking/proc_net_tcp.html)。没有观察数据、无流量或部分连接超时时不会主动断开。连接器退出后也会独立补起。检查不需要额外的公网探测地址或管理员权限。

若本机健康检查正常而公网返回 502，检查 `logs/tunnel.log` 中的 `Reconnecting`、`Registered tunnel` 和 `TCP sampling unavailable`，再核对 [Cloudflare 出站要求](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/configure-tunnels/tunnel-with-firewall/)。网络支持时可用 `PACT_TUNNEL_PROTOCOL=auto bash tunnel.sh --school-approved` 启用自动选择，也可指定 `quic`。这两种模式只启动一个原生连接器，由 cloudflared 自行恢复。更新已启用的隧道配置后，重新执行带许可参数的命令以应用更新。API 已启用代理时，切换传输只重启隧道服务，原有消息会在客户端重连后补收。

## 协议和持久化

所有签名均用 ECDSA P-256 和 SHA-256。传输层公钥为未压缩 65 字节 SEC1 点，签名采用 64 字节 P1363 编码，二进制字段用无填充 Base64URL。下列 `LF` 表示单字节换行，末尾不追加换行。摘要除另有约定均为 SHA-256 的小写十六进制。原有 Pact1 文件继续使用原始 Base64 和 CNG blob。

设备生成独立的签名密钥与 ECDH 密钥。设备编号为 `SHA256(PactLock/v2/device LF signing LF agreement)`。每个 POST 使用 JSON 正文和 `X-Pact-Device`、`X-Pact-Time`、`X-Pact-Nonce`、`X-Pact-Signature`。签名输入为 `PactLock/v2/http LF POST LF /v2/操作名 LF 设备编号 LF 秒级时间 LF 随机数 LF SHA256(原始请求正文字节)`。服务器接受前后 120 秒，16 字节随机数按设备唯一，至少保留 6 分钟。即使业务操作失败也不重复使用。

| 路由 | 正文或连接方式 | 返回或作用 |
| --- | --- | --- |
| GET `/healthz` | 无 | 协议版本及数据库就绪状态 |
| POST `/v2/register` | `signing, agreement` | 验证设备标识和签名后幂等注册 |
| POST `/v2/invite` | `digest` | 仅保留最近一枚 5 分钟配对码的承诺值 |
| POST `/v2/claim` | `digest` | 事务内消耗配对码，返回待核对的 `link` |
| POST `/v2/cancel` | `digest` | 发码人取消邀请码，或任一参与者取消尚未完成的配对 |
| POST `/v2/confirm` | `link, proof` | 保存一方确认签名，双方确认后激活绑定 |
| POST `/v2/unlink` | `link` | 参与方解除绑定，清除这条绑定上的待投递消息 |
| POST `/v2/send` | `id, link, to, ephemeral, iv, expires, box, signature` | 验签、检查成员和期限、持久入队，再通知对方 |
| POST `/v2/sync` | `ack`，最多 64 个消息编号 | 本设备的绑定和最多 32 条未确认消息，确认后清除对应密文 |
| POST `/v2/pending` | `{}` | 返回本设备最多 64 个未确认消息编号 `ids`，供 Windows 提醒使用，不返回或确认密文 |
| POST `/v2/ticket` | `{}` | 30 秒一次性 WebSocket 凭据 |
| WS `/v2/events` | 首个文本帧提交凭据 | 只返回 `ready`、`sync` 事件，不在 URL 中携带凭据 |

12 位随机配对码使用 32 字符字母表，二维码仅编码 `PACTLOCK:2:` 与配对码。承诺值为 `SHA256(PactLock/v2/code LF code)`。绑定双方通过独立通话核对 `SHA256(PactLock/v2/pair LF link LF owner LF guest LF digest)` 的前 16 位十六进制。双方分别签署 `PactLock/v2/bind LF link LF owner LF guest LF digest LF 本机编号`。本机先记住自己确认的对方设备标识，再校验两份签名。新设备或丢失身份时需要重新绑定。

发送端为每条消息生成临时 P-256 ECDH 密钥，与收件设备的长期 ECDH 公钥计算共享秘密。用 HKDF-SHA-256 派生 256 位 AES-GCM 密钥，salt 为随机 12 字节 IV，info 和附加认证数据均为以下 ASCII 文本。

```text
PactLock/v2/seal LF link LF id LF sender LF to LF ephemeral LF iv LF expires
```

发送端再对该文本追加 `LF box` 后签名。接收端按本机已核对的设备公钥验签并解密。除申请、引用申请编号的签名回复和拒绝外，PactLock 还支持锁定通知、主动签发的许可、签名恢复包分片和解锁完成通知。只有匹配原绑定、原保管设备和本机有效锁定的许可才能触发恢复，接收端仍要用原委托公钥验证 Pact1 签名。Windows 另行核验签名恢复包和系统策略状态。

联系人备注、设备私钥、应用路径、程序文件和 .pkey 不上传。服务器可以看到公钥、绑定关系、收发标识、消息长度、时间和来源地址等元数据。服务中断或转发方丢弃消息会影响可用性。持有收件设备长期私钥的一方可解开此前保存给该设备的密文。

客户端先把待发密文写到本地，发送重试复用原消息编号。收件侧先保存消息和待确认编号，再发确认。服务器清除密文后保留编号摘要到消息过期，用来去重。默认投递窗口为 7 天，服务端最长允许 30 天。设备在线时，WebSocket 只作通知，断线按指数退避重连，同时定期拉取。服务固定运行单个 ASGI 进程，同进程发送实时提醒，跨进程扩容前需增加事件广播。未引入外部推送服务或常驻移动端后台进程。

数据库结构见 [schema.sql](pactlock/schema.sql)。建表和迁移受事务锁保护。每台设备最多 32 个绑定，收件箱最多 512 条未确认消息。签名请求、邀请码尝试和 WebSocket 连接按设备或来源限流，窗口存入 PostgreSQL，超限返回 429 和 Retry-After。接口限制 12 KiB 正文和 8192 字符密文，拒绝额外字段，不在错误响应中回显上传内容。过期消息、凭据和未完成的配对定时清理。设备注册开放，公网部署还应按学校要求配置入口流量限制、运维监控和磁盘配额。

## 自动化测试

开发机需要 Python 3.12、PostgreSQL 17 的命令行工具、Node.js 22 和 Chromium。以下从项目根目录运行。测试服务使用临时数据库和本机端口 18761，测试前先关闭占用该端口的开发转发。可用 `PACT_PGBIN` 指定 PostgreSQL 的 bin 目录。

```bash
python3 -m venv .venv
. .venv/bin/activate
python -m pip install --no-deps --only-binary=:all: --require-hashes -r server/requirements.txt
python -m pip install -r server/requirements-test.txt
npm ci --ignore-scripts
npm test
npx playwright install --only-shell chromium
python server/tests/with_service.py python -m pytest server/tests -q
python server/tests/with_service.py node tests/pairing.cjs
python server/tests/with_service.py node tests/fallback.cjs
node tests/offline.cjs
node tests/device.cjs
```

后端集成测试在 Linux 或 macOS 上运行，使用临时集群中的独立数据库。若自行指定 `PACT_TEST_DSN`，只使用有 CREATEDB 权限的开发数据库，不要连接在用实例。断线测试会在隔离的浏览器资料中模拟 WebSocket 受阻、双方断网和保管端退出。

运维人员另可手动运行 `node tests/pairing.cjs --public` 检查正式公网入口。此命令会在公网服务注册临时测试设备、收发合成请求并在测试结束时解绑，无需提供任何个人密钥。常规 CI 使用本地临时服务，不会连接正式接口。桌面端测试见 [项目说明](../README.md)。

## 私有数据看板

升级前运行 `bash backup.sh`。启动时自动迁移。进入服务器部署目录，运行 `.venv/bin/python -m pactlock.admin` 获取一次性登录码，两分钟内粘贴到[产品看板](https://api.sloan-yang.com/admin)。请勿在网址、脚本或聊天中保存登录码。数据库只存凭据散列。会话最长 7 天。如设备丢失或从备份恢复，可在数据库执行 `DELETE FROM admin_access` 使所有登录码和会话失效。自建服务需更新 main.py 中的管理页面和官网来源。

- `POST /metrics/site` 接收官网访问和下载事件，限制来源、字段和请求频率。公开统计可能受拦截或自动请求影响。
- `POST /v2/usage` 复用设备认证和防重放协议。只接受平台、三段版本和可选的随机锁定事件编号。客户端默认关闭。
- `POST /admin/report` 仅接受同源请求和有效会话。按北京时间查询近 7、30 或 90 天的聚合数据。管理浏览器另从 GitHub 读取公开下载量。
- 历史注册和配对只能统计迁移时仍保留的记录。指标与数据保留范围见[隐私说明](../docs/privacy.md#zh)。

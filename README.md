<p align="center">
  <img src="assets/usagepeek-logo.png" width="72" alt="UsagePeek 图标">
</p>

<h1 align="center">UsagePeek</h1>

<p align="center">一个 Windows 托盘用量查看器。随时查看额度、Token 活动和 API 等价费用估算。</p>

<p align="center">
  <a href="https://github.com/Supaio/UsagePeek/releases/latest/download/UsagePeek.exe">GitHub 下载</a> ·
  <a href="https://gitlab.com/Supaio/usagepeek/-/releases/permalink/latest/downloads/UsagePeek.exe">GitLab 下载</a> ·
  <a href="https://github.com/Supaio/UsagePeek/releases/latest">版本说明</a>
</p>

| 浅色主面板 | 深色费用明细 |
| :---: | :---: |
| <img src="assets/screenshot.png" width="370" alt="UsagePeek 浅色主面板，显示额度、成本估计和 Token 热力图"> | <img src="assets/screenshot-dark.png" width="370" alt="UsagePeek 深色主面板，已展开本机用量和重置卡到期时间"> |

*截图使用示例数据。*

## 快速开始

1. 在 Windows 10 或 Windows 11 下载 `UsagePeek.exe`，放到可写的个人目录后运行。UsagePeek 使用系统的 .NET Framework，单文件即可启动。
2. 新用户默认进入桌宠模式。点击桌宠或托盘图标打开用量详情，从面板顶部选择服务。
3. 在目标服务登录后，按下表连接。点击面板右下角的刷新按钮即可同步。

在托盘右键菜单打开「设置与诊断」，可切换经典面板、调整桌宠、选择浅色或深色主题，也可以跟随系统并开启登录后自启动。

## 用量来源

| 来源 | 可查看的数据 | 连接方式 |
| --- | --- | --- |
| **Codex** | 账号额度、Credits、重置卡、官方账号累计与本机会话统计 | 安装并登录 Codex Windows 桌面版。UsagePeek 读取桌面版的本地后端。 |
| **Gemini 网页版** | 5 小时和每周额度、重置时间及页面提供的会员等级 | 在 Chrome、Edge 或受支持的 Gemini Windows 客户端中保持已登录的用量页可见，然后刷新。 [Gemini 官方用量页](https://gemini.google.com/usage) |
| **Antigravity** | Gemini 和 Claude／GPT 两组订阅额度、AI Credits、会员等级与本机会话统计 | 优先读取已登录的桌面版。退出后，已登录的官方 CLI 可每 10 分钟静默同步或手动刷新。后台结合可用模型、额度窗口和同一周内核实的等级标注「推断」。无法细分时显示 Free / Plus 或 Pro / Ultra。会员和 AI Credits 以桌面版核实结果为准。 |
| **Claude Code** | 本机会话和子智能体用量、模型占比、额度及可用的网关支出上限 | 本机用量来自会话记录。同步额度时，在 Claude Code 页点击「复制连接设置」，将 `statusLine` 合并到设置文件，再重启 Claude Code。 [Claude Code 状态栏文档](https://code.claude.com/docs/en/statusline) |
| **中科大 DeepSeek** | 待接入 | 入口已预留。 |

编辑 Claude Code 配置时，请保留已有设置。移动 `UsagePeek.exe` 后，可重新复制连接设置以更新路径。

## 常用操作

- **看额度**。查看各用量窗口的剩余量、重置倒计时和消耗节奏。Codex 账户卡显示重置卡数量，点击日期可看具体到期时分。检测到新卡发放，或有效重置卡进入到期前 24 小时后成功刷新时，托盘会发出提醒并记住已提醒的批次。
- **核对 Token 与金额**。展开成本卡的「明细」，查看今天、昨天和近 30 天的本机 Token 与费用估算。点击币种可切换 USD／CNY，点击累计估算可查看账本对账。
- **查历史和模型**。从「用量历史」查看每日 Token、额度变化及本机会话排行。点开会话可看输入、缓存、输出与子智能体分项。「模型占比」按各模型使用的 Token 汇总。
- **看输出速度**。Codex、Antigravity 和 Claude Code 的 TPS 图展示最近 30 秒的本机采样，读数为近 5 秒输出均速，可切换 K 线、柱形或折线。
- **用桌宠看状态**。有鲸鱼娘趴趴、菲比啾比、ChatGPT 娘、Claude 娘、奶蛙和 Clawd 六种外形。气泡轮换 Codex 与 Antigravity 的额度恢复时间，有任务时可显示合计 TPS。点额度圆环刷新，点角色打开详情，快速左右移动鼠标可摸头。大小、气泡口径、置顶和自动移动均可调整。

## 数据口径与隐私

- **官方账号累计**来自 ChatGPT 账号的 Codex 活动，可能包含其他设备用量。界面会在缺少官方累计时使用本机累计。
- **本机账本**在本机处理会话的用量元数据，去重后按 Windows 本地日期汇总。恢复旧日志或重复刷新时会与账本核对。
- **API 等价估值**按各模型的公开 API 单价计算。`≈` 表示估算，`≥` 表示已知价格部分的金额下限，缺少价格的模型会标记为待补价。人民币金额使用参考汇率换算。
- **自动核价**随用量同步检查已使用厂商的价表。正常情况下复用 24 小时内的缓存，遇到缺价模型会提前查询，同一厂商两次请求至少间隔 10 分钟。程序只下载 OpenAI、Google 和 Anthropic 的公开文档，在本机匹配型号和单价。核实后自动补齐缺价记录，已入账的估值和 Token 数保持不变。
- **本机数据目录**为 `%LOCALAPPDATA%\UsagePeek`，保存缓存、账本、历史与显示偏好。诊断报告包含版本、连接、价格覆盖和显示状态，并对本机路径做脱敏处理。

## 刷新与更新

**用量自动同步**在启动时运行一次，之后每 10 分钟一起刷新 Codex、Gemini 网页版、Antigravity 和 Claude Code，隐藏面板或桌宠也会继续。手动刷新全部来源后重新计时。断网时暂停并保留上次读数，恢复联网后只补同步一次。TPS 采样和重置倒计时仍按秒更新。

**额度暂时读不到**时，先确认对应服务已登录。Codex 可先打开或更新 Windows 桌面版，Gemini 需保持用量页可见，Antigravity 的 AI Credits 需要桌面版提供。同步失败时可继续查看已有记录，状态与上次更新时间见面板底部。

**检查新版本**可使用托盘右键菜单的「联网检查更新」。程序默认读取 GitLab 的更新清单，下载完成后核对 SHA-256，经确认后替换当前 EXE。新版本未能启动时会自动回滚。

Release 附带 `SHA256SUMS.txt`。「关于 UsagePeek」可以复制正在运行的 EXE 校验值。 [GitHub Releases](https://github.com/Supaio/UsagePeek/releases) · [GitLab Releases](https://gitlab.com/Supaio/usagepeek/-/releases)

<details>
<summary>自定义路径与更新源</summary>

- `CODEX_HOME` 指定 Codex 数据目录，默认使用 `%USERPROFILE%\.codex`。
- `CLAUDE_CONFIG_DIR` 指定 Claude Code 配置目录。
- 外部更新清单可用 `USAGEPEEK_UPDATE_URL` 指定，也可把清单的 HTTPS 地址写入 `%LOCALAPPDATA%\UsagePeek\update-url.txt`。 [更新清单示例](update-manifest.example.json)

</details>

## 从源码构建

在 Windows 上进入仓库根目录，使用 .NET Framework 编译器构建并运行。

```powershell
.\build.cmd
.\bin\UsagePeek.exe
```

运行回归测试并生成界面预览。

```powershell
.\tests\run.ps1
.\tests\render.ps1
```

## 许可与鸣谢

UsagePeek 的自有源码和文档采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)，属于源码可用许可。第 2 条明确排除 Anthropic 及条款列明的其他主体，涵盖模型训练、知识蒸馏、评估等用途。独立用户仍可用 UsagePeek 查看 Claude Code 用量。再分发时须保留版权声明、许可声明和第 2 条限制。

已发布的 v4.1.2 及更早版本保留[原 MIT 许可](licenses/UsagePeek-through-v4.1.2.txt)。第三方代码、图标和桌宠素材的权利归属与许可见[第三方声明](THIRD_PARTY_NOTICES.md)。

UsagePeek 是独立的 Windows/C# 实现，托盘交互与用量展示参考了 [OpenUsage](https://github.com/robinebers/openusage)。鲸鱼娘形象鸣谢 **ZipZipPipe**，Clawd 动画鸣谢 **Clawd Tank**。

欢迎反馈问题，附上复现步骤或脱敏诊断会更容易定位。如果 UsagePeek 对你有用，也欢迎点个 Star。 [GitHub Issues](https://github.com/Supaio/UsagePeek/issues)

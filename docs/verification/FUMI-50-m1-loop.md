# FUMI-50 · M1 桌宠文字陪伴闭环（骨架）验证

> 分支：`feat/FUMI-50-m1-loop`（本地叠在 `feat/FUMI-46-vrm-avatar` / PR #9 之上，待 PR #9 合并后 rebase 到 `main` 再开 PR）
> 目标：按 FUMI-50 卡片把 M1 的 UI / 引导 / 流式聊天 / 悬浮坞 / 兜底先做成可运行的骨架；队友未交付的部分先用 Mock/占位并明确标注。

## 1. 为什么要叠在 PR #9 分支上

FUMI-50 需要「更大透明窗 + 动态点击穿透」和 `VrmAvatarAdapter`，这些都在 FUMI-46 PR #9 里、尚未合并进 `main`。因此本分支从 `feat/FUMI-46-vrm-avatar` 拉出，避免与 #9 重复改 `Platform`；PR #9 合并后再 rebase 到 `main` 提 FUMI-50 的 PR。

## 2. 本轮已实现

- **UI 层 `Xiaosu.UI`**（新程序集，`Assets/_Project/UI/`，程序化 UGUI，无预制体/字体资产；运行时用系统 CJK 字体 `Microsoft YaHei / PingFang SC / ...` 动态字体）：
  - `M1UiRoot`：首次引导卡片（主动互动开关、可选语气偏好、保存/跳过）、开蛋按钮、头顶聊天气泡 + 状态行、底部输入框 + 发送/取消/重试、悬浮坞（静音、暂停互动、休息提醒、复位、退出）、紧急求助卡片；`ContainsScreenPoint` / `IsPointerOverInput` 供窗口动态命中与输入框激活判定。
  - `ChatOrchestrator`（纯 C#）：基于 `ILLMProvider` + `CompanionStreamTagParser` 的流式回合编排；跨分片标签解析、取消/换代隔离（迟到分片丢弃）、重试、空回复与错误映射为友好提示、`ISafetyGate` 本地安全闸（在调用模型前执行，断网也能弹紧急卡片）。
  - `OnboardingController`（纯 C#）：`Welcome → Egg → Hatching → Companion`，支持填偏好与跳过两条路径、取消破壳。
  - `RestReminder`（纯 C#）：用户设定的 1/5 分钟休息提醒；仅在用户开启主动互动时开口。
- **`Xiaosu.Core`**：`CompanionPreferences` 增加 `RestReminderMinutes`（兼容旧数据，`InMemoryStore` 的 JsonUtility 读写已覆盖）。
- **`Xiaosu.Platform`**：
  - `IDesktopWindowOverlay` 新增 `SetActivatable(bool)`（编辑聊天输入框时临时去掉 `WS_EX_NOACTIVATE` 并前置窗口，离开后恢复不抢焦点）与 `ResetPosition()`（悬浮坞「复位」：脱离目标窗口并回到默认右下角）。
  - `WindowsDesktopWindow`：`WM_MOUSEACTIVATE` 按 `_activatable` 返回 `MA_ACTIVATE/MA_NOACTIVATE`；`ApplyStyles` / 样式自愈按 `_activatable` 处理 `WS_EX_NOACTIVATE`。`NullDesktopWindow` / `MacDesktopWindow` 补齐接口（mac 未实测）。
- **`Xiaosu.Bootstrap`**：
  - `M1PetHost` + 场景 `M1PetDemo.unity`（340×480 DIP 透明窗、动态命中共用角色命中 + UI 交互区、指针视线、引导/聊天/悬浮坞/提醒/紧急卡接线）。
  - `ScriptedLlmProvider`：本地确定性流式桩（中文分片 + 行内 `[emotion:..]`/`[action:..]`；关键词触发慢流/断网错误/空回复）。
  - `DemoKeywordSafetyGate`：占位关键词闸（仅用于演示离线紧急卡片，**非** FUMI-47 正式五类安全规则）。
  - `DesktopPetBuild`：`CreateM1DemoScene` / `BuildWindowsM1`（输出 `Build\Win64\XiaosuM1Pet.exe`）。
- `Packages/manifest.json` 显式加入 `com.unity.ugui` 2.0.0（原本已是传递依赖）。

## 3. 明确占位 / 待接入（等队友交付）

| 模块 | 当前实现 | 待接入 |
|---|---|---|
| 大模型对话 | `ScriptedLlmProvider` 本地桩 | FUMI-47 真实 `ILLMProvider`（云端/本地流式） |
| 五类安全守护 / 危机隔离 | `DemoKeywordSafetyGate` 关键词占位 + `StubSafetyGate` 默认文本 | FUMI-47 正式安全分类、危机隔离标记与标准话术；FUMI-48 保证危机轮次不落盘 |
| 本地存档 | `InMemoryStore`（**重启不恢复**，仅会话内） | FUMI-48 SQLite 存档 + 密钥安全存储 + 小镇/危机隔离 |
| 视觉规范 | 占位配色/字号/卡片样式 | FUMI-49 气泡 / 悬浮坞 / 紧急提示卡规范与字体授权 |
| 真实窗口跟随 | 沿用 FUMI-45/46 Platform（角色底部偏移 350 DIP） | 与 FUMI-50 录屏一并复测 |
| macOS | 未实现/未测 | FUMI-74 / 后续 |

## 4. 打开 / 构建 / 运行

Unity **6000.3.28f1**，URP **17.3.0**。仓库根目录执行：

```powershell
$unity = 'C:\path\to\6000.3.28f1\Editor\Unity.exe'
$root = (Get-Location).Path
New-Item -ItemType Directory "$root\Logs" -Force | Out-Null

& $unity -batchmode -quit -projectPath $root `
  -executeMethod Xiaosu.Bootstrap.Editor.DesktopPetBuild.CreateM1DemoScene `
  -logFile "$root\Logs\FUMI-50-scene.log"

& $unity -batchmode -quit -projectPath $root `
  -executeMethod Xiaosu.Bootstrap.Editor.DesktopPetBuild.BuildWindowsM1 `
  -logFile "$root\Logs\FUMI-50-build.log"

& $unity -batchmode -nographics -projectPath $root -runTests -testPlatform EditMode `
  -testResults "$root\Logs\FUMI-50-EditMode.xml" -logFile "$root\Logs\FUMI-50-EditMode.log"
```

运行（临时验证样例 Seed-san.vrm 未入库，见 FUMI-46 文档）：

```powershell
# 交互模式
.\Build\Win64\XiaosuM1Pet.exe -vrm E:\path\to\Seed-san.vrm

# 脚本化演示（约 15 秒：跳过引导 → 开蛋 → 正常流式 → 取消 → 紧急卡 → 断网错误 → 坞开关 → 退出）
.\Build\Win64\XiaosuM1Pet.exe -demoCycle -vrm E:\path\to\Seed-san.vrm
```

日志：`%USERPROFILE%\AppData\LocalLow\Xiaosu\Xiaosu Companion\Player.log`（`[Xiaosu.FUMI-50]` 前缀）。

## 5. 检查表与实测结果

环境：Windows 11 26200 / 125% / Unity 6000.3.28f1 / URP 17.3.0 / RTX 4060 Laptop（2026-12-18）。

| # | 检查项 | 标准 | 结果 |
|---|---|---|---|
| 1 | 编译 / 依赖 | UGUI 2.0.0 + UniVRM 解析，0 error | 通过 |
| 2 | EditMode 测试 | 全量（旧 26 + 新 9） | **35/35 通过** |
| 3 | `BuildWindowsM1` | 构建成功，产物 `XiaosuM1Pet.exe` | 通过（约 101 MB） |
| 4 | 首次引导（跳过） | 欢迎卡片可见；点「跳过，直接领蛋」→ Egg 阶段 | 通过（交互脚本 + 截屏） |
| 5 | 首次引导（填偏好） | 主动互动开关、语气偏好输入可填并保存到 `IMemoryStore`（重启恢复待 FUMI-48） | 代码路径 + 单测（OnboardingController） |
| 6 | 开蛋闭环 | 点蛋/按钮 → Hatching（蛋晃动）→ Character → Companion UI（气泡/输入/悬浮坞出现） | 通过（交互脚本 + 截屏） |
| 7 | 流式气泡 + 标签 | 流式出字、`[emotion:happy]`/`[action:wave]` 从文本剥离并驱动表情/动作 | 通过（demoCycle：`turn1 text=我在呢，慢慢来。今天也辛苦了，先歇一会儿吧。`；单测） |
| 8 | 输入交互 | 指针移到输入框时窗口可激活不抢焦点（平时恢复 `WS_EX_NOACTIVATE`）；点击聚焦、粘贴文本、Enter 发送 | 通过（交互脚本：paste `hello` → `send: hello` → `chat state=Completed`） |
| 9 | 取消 / 隔离 | 慢速流中途点「取消」→ `chat state=Cancelled`，旧分片不串入下一轮 | 通过（demoCycle + 单测 2 例） |
| 10 | 重试 | 取消/失败后点「重试」重发上一条 | 通过（单测） |
| 11 | 断网 / 空回复兜底 | 网络不可达 → `我这边连不上网络，检查一下网络后再试一次吧。`；空回复 → `晓苏刚才没有回复内容，请重试。` | 通过（demoCycle 日志 + 单测） |
| 12 | 紧急求助卡 | 本地安全闸命中（不调用模型）→ 置顶卡片显示求助提示，角色停表演；点「我已知晓」恢复 | 通过（交互脚本 + 截屏 `emergency card shown/dismissed`） |
| 13 | 悬浮坞 | 静音/取消静音、暂停互动/继续互动、休息提醒 关/1分/5分、复位、退出；状态刷新 | 通过（交互脚本暂停开关；demoCycle 坞切换日志；复位/退出代码路径） |
| 14 | 休息提醒 | 到时且开启主动互动才开口；未开启时静默记日志 | 通过（单测 RestReminder；宿主逻辑） |
| 15 | 退出/释放 | `Ctrl+Alt+Q` 退出，日志 `disposed avatar, ui, chat and overlay` | 通过 |
| 16 | macOS | 真机验证 | **未测** |
| 17 | 真机完整录屏 | Win/Mac 完整流程录屏 | **待补**（等 47/48/49 接入后录正式版） |

### 自动化交互脚本（本机临时脚本，不入库）

- 启动 → 等待 `Avatar ready` → 点击「跳过，直接领蛋」→ 点击「点击开蛋」→ 悬浮/点击输入框 + 粘贴「hello」+ Enter → 等流式完成 → 点「暂停互动」两次 → 输入敏感紧急示例（占位闸）→ 关闭紧急卡 → `Ctrl+Alt+Q`：**11/11 PASS**。
- 截屏核对：欢迎引导卡片、破壳中、伙伴态（气泡+角色+输入栏+悬浮坞）、紧急求助卡、断网红色提示与坞状态文字。

## 6. 已知限制 / 未测项

- `InMemoryStore` 不落盘：重启恢复设置/聊天记录/破壳档案要等 FUMI-48。
- 输入框聚焦依赖窗口临时可激活；正式 IME 中文输入体验与录屏待人工复测（自动化脚本用剪贴板粘贴绕过输入法）。
- 气泡/悬浮坞/紧急卡为占位视觉，等 FUMI-49 规范。
- 本轮未改 Multica 卡状态/结构/计划；未开 PR（待 PR #9 合并后 rebase 到 `main` 再提交 FUMI-50 PR）。

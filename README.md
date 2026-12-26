# PCS — Personal Course Sidekick

## 基于图像识别编写，可有效面对各种复杂情况和持续更新的混淆和防御措施，避免持续维护
个人刷课助手：Windows 上的超星学习通课程自动化工具。按一个「开始」，它会自己刷视频、做章节测验、提交，然后走到下一节。

> 本工具仅用于个人学习辅助。使用前请确认你已获得课程账号的合法使用权，并遵守平台规则；因使用本工具的后果由使用者自行承担。

## 这是什么

- **一键长草**：点「打开课程」→ 登录超星 → 勾选要做的事 → 开始。
- **刷视频**：自动播放与保活（自动阶梯：play() → 静音 play() → 点播放按钮 → 告警）。
- **章节测验**：截图交给 AI（API 或 DeepSeek 网页端）→ 自动勾选 → 回读 `input:checked` → AI 视觉复核（代码 + 图像双校验）→ 自动提交 → 下一节。
- **任务工坊 / 答题设置 / 设置**：可自定义任务步骤、AI 接口和截图/输入方式。

当前版本 **6.6.2**。版本还不稳定，运行时建议让窗口始终在视野内。

## 主要能力

- 浏览器 CDP 截图与输入（默认，不需要窗口在前台）
- 章节测验自动答题：严格 `题号|答案` 格式 → 宽松兜底 → 重发；填完做 AI 视觉复核，一致才提交
- 图像识别填写：代码没填满时，让 AI 给坐标点击
- DeepSeek 网页端自动开启「深度思考」；上传失败兜底（120 秒超时，每轮 3 次失败清空输入框重发，最多 3 轮）
- 等待下一节 / 借道视频页等流程兜底；重试超限时右下角托盘气泡提示
- 每个版本首次启动显示免责声明（需勾选「我已阅读并同意」并滚到底）

## 运行环境

- Windows 10 / 11（x64）
- .NET Framework 4.8
- Microsoft Edge（通过 CDP 连接）
- 可选：DeepSeek API Key，或先登录 chat.deepseek.com

## 下载与使用

1. 到 GitHub 的 **Releases** 下载 `PCS-6.6.2.zip` 并解压（不要单独下载 exe）。
2. 双击 `Start.cmd`（推荐）或 `PCS5.exe`。
3. 首次启动读完免责声明，勾选「我已阅读并同意」后点同意。
4. 在「一键长草」页点「打开课程」→ 在弹出的浏览器里登录超星。
5. 勾选要做的行为（必选项不勾，「开始」是灰的）→ 点「开始」。

运行中的数据都在 exe 同目录的 `个人配置\` 里（设置、运行记录、识别记录等）。

## 从源码构建

需要 .NET Framework 4.8 自带的 `csc.exe`（路径见 `tools\Build.ps1`）。在项目根目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File tools\Build.ps1 -ProjectRoot .
powershell -ExecutionPolicy Bypass -File tools\Verify.ps1 -ProjectRoot .
powershell -ExecutionPolicy Bypass -File tools\Package-Dist.ps1 -ProjectRoot .
```

- 构建产物：`build\bin\PCS5.exe`
- 打包产物：`dist\PCS-<版本>.zip`
- 自检 `--selftest` 的目录参数要传**绝对路径**（相对路径有一个已知的旧崩溃）；`Verify.ps1` 会自动用绝对路径。

## 目录结构

```
src\Pcs.Core   核心：浏览器 CDP、页面识别、AI 服务等
src\Pcs.App    WinForms 界面与流程
tests\         单元测试
tools\         Build / Verify / Package-Dist / Check-Sensitive / Make-Icon
docs\          开发与变更文档
distfiles\     发布附带说明与保活脚本
```

## 隐私与安全

- 不收集、不上传账号密码与课程内容；API Key 用 Windows 当前用户加密保存。
- 只在你主动填写接口与密钥后，才向指定的 AI 服务发送题目截图。
- 提交前可跑一次敏感信息自检：`tools\Check-Sensitive.ps1`。
- 软件运行会调用剪贴板（把题目截图贴给网页 AI），运行时请不要复制粘贴别的内容。

## 已知限制

- 只适配超星学习通（chaoxing），页面改版可能失效。
- 只支持单选题、多选题、判断题；填空/简答等题型会停下提示。
- DeepSeek 网页端偶尔会拒绝回答（命中拒绝语会重发，超过次数停下提示）。
- 当前版本不稳定，使用时请在视野内，别完全放任。

## 免责声明

本工具仅用于个人学习辅助。使用前请确认你已获得课程账号的合法使用权，并遵守平台规则；因使用本工具产生的后果由使用者自行承担。请跟随界面提示一步步操作。当前版本不稳定，使用时请让窗口保持在视野内。软件运行时会调用剪贴板，请勿在运行时复制或粘贴其他内容。

## License

MIT — 见 [LICENSE](LICENSE)。

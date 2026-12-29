# Codex Context Meter

Windows 上的 Codex 上下文用量浮窗。默认背景透明度为 100%，跟随右上角的“分享”按钮，停靠在其左侧，拖到任意屏幕后会记住位置。独立运行，无需修改客户端。

## 使用

从 [Releases](https://github.com/ztkyimijiba-cloud/codex-context-meter/releases/latest) 下载 Windows x64 压缩包，解压到可写目录，双击 `ContextMeter.exe`，再切回 ChatGPT 桌面应用里的 Codex 本地会话。程序没有数字签名，也可以自行编译。

| 操作 | 功能 |
| --- | --- |
| 按住左键拖动 | 固定到新的屏幕位置，重启后保留 |
| 拖动左右边缘或上下边缘 | 独立调整宽度或高度 |
| 拖动四角 | 按当前比例整体缩放 |
| 右键 → 整体大小 | 选择 65% 到 300% 的预设比例，或恢复默认大小 |
| 右键 → 背景透明度 | 拖动滑块实时预览，0% 为不透明，100% 时背景近乎不可见，仍可拖动。文字与圆环保持清晰 |
| 右键 → 恢复默认透明度 | 将透明度恢复为 100% |
| 单击 | 展开或收起已用量、剩余量和更新时间 |
| 悬停 | 查看具体 token 数 |
| 右键 | 恢复跟随分享按钮、仅显示圆环、设置登录启动或退出 |

绿色表示低于 70%，黄色表示 70% 至不足 90%，红色表示至少 90%。切到其他应用时自动隐藏。

## 数据与限制

每 0.9 秒检查本机当前会话，读取最新的 `token_count` 记录，用 `last_token_usage.total_tokens / model_context_window` 估算用量。未发送草稿和仍在生成的内容可能暂未计入。它不统计费用或账户额度。

通过 Windows UI Automation 定位右上角的分享按钮，找不到时使用窗口右上角的备用位置，以只读方式查询 Codex 本机 SQLite 数据库并读取会话日志末尾。优先使用 `CODEX_HOME`，默认使用用户目录下的 `.codex`。不上传数据。位置、尺寸和背景透明度在重启后保留。关闭右键菜单时保存透明度。内容等比缩放，单独拉宽或拉高会增加留白。拖动后在程序旁生成 `position.txt`。登录启动默认关闭，启用时会在当前用户的启动文件夹创建快捷方式。

本项目由社区独立开发。适配 Windows 10/11 x64、.NET Framework 4.8 和进程名为 ChatGPT 的桌面客户端。依赖客户端内部的路由和数据格式，版本变化可能影响显示。多窗口时按最后记录的本地会话显示。没有用量记录时请先发送一条消息。如果位置异常，可退出后删除 `position.txt`。

## 构建与测试

在 Windows 下运行 `build.cmd`。脚本使用系统自带的 .NET Framework C# 编译器，输出 `bin\ContextMeter.exe` 并执行 `--self-test`。测试覆盖拖动、点击阈值、宽高调节、四角缩放、滑块与像素透明度、位置和尺寸保存、复位、多屏边界和用量解析。无需安装 NuGet 包。

卸载前在右键菜单中关闭登录启动，再退出并删除解压目录。

## English

A local Windows overlay for Codex chats in the ChatGPT desktop app. By default it sits left of Share with a transparent background. Drag the center to pin, edges to resize, or corners to scale. Click for details, or right-click to adjust background transparency and reset settings. It estimates context usage from the latest local token event. The UI is in Chinese. Run `build.cmd` on Windows x64 to compile and test. No network calls.

MIT License

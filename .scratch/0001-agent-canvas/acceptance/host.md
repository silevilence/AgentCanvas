# Codex 真实调用

2026-12-28，Windows 11 x64，AgentCanvas 1.0.0 的 4f56154 版本，Release。使用本机 Codex CLI 0.147.0 的 `exec --json`。工作目录为空，`--ephemeral --ignore-user-config` 保留既有登录并隔离配置。配对密钥仅通过进程环境传入，连接一次性 `127.0.0.1` 端口的 Streamable HTTP。测试结束关闭监听。未修改日常配置。

## 实际结果

- **模型可以看图。** 只给模型一份位图的只读 ID 和“读五位数”的要求。文件名、对象、标题和提示词里都没有答案。它调用 `read_canvas` 的 `image` 输出后读出 22646，与[唯一线索](07-challenge.png)相同。
- **CLI 最终答复是文字。** 四个成功的 MCP 结果均带 PNG。所测 CLI 的最后一条消息为四行文字，未内嵌图片。下方为[脱敏调用记录](07-host.txt)中的回复，三个不同的只读 ID 用 A、B、C 代指。没有传播编辑凭据。其他聊天界面是否内联展示需要分别验证。
- **纯文本可以交付。** 自动从真实回复提取三份 ID，逐一在同一测试目录的 Avalonia 窗口按 Ctrl+V 打开，确认只读状态。图 A 是[两个矩形](07-rect.png)，位置分别为 (20,30) 和 (240,110)，大小均为 150 × 80。[打开后的桌面](07-rect-desktop.png)与预期一致。图 B 与 C 具有相同的画布 ID、网格对象和高亮位置，版本从 1 到 2。25 格中只有第 2 行第 4 列变动，说明同步变化。可查[揭晓后的桌面](07-answer-desktop.png)。

```text
CODE=22646
RECT=[A]
PUZZLE=[B]
ANSWER=[C]
```

| 题目只读快照 B | 答案只读快照 C |
| --- | --- |
| ![题目](07-question.png) | ![答案](07-answer.png) |

## 遇到的问题

非交互 CLI 默认两轮都未完成修改。第二轮捕获到宿主返回 `user cancelled MCP tool call`，题目仍为 v1。按已授权的合成数据范围，给临时服务的单项 `apply_changes` 指定本次运行许可，仅暴露读图、新建与修改三个工具，命令沙箱仍为只读。第三轮完成 4 次调用且全部检查通过。普通使用应在宿主中按需要确认写入。配置选项见 [Codex 配置参考](https://developers.openai.com/codex/config-reference/)。

## 单独复查

自动测试不会运行真实模型。仅在同意使用现有登录和模型额度时，设置 `AGENTCANVAS_EVIDENCE` 为测试输出路径，再运行 `dotnet run --project tests/AgentCanvas.Acceptance -c Release -- host <本机 codex.exe 路径> --allow-synthetic-edit`。样本和临时配对均重新生成。没有连接个人数据目录。

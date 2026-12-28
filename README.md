# AgentCanvas

一块可以和 Agent 一起改的本地画板。拖出一个登录窗口，在截图上圈出问题，或让 Agent 分两步画出题目和解答。每一笔、每个文字框和每个图形都可以单独编辑。Windows x64 版使用 F#、Avalonia、FuncUI 和本机 SQLite。

[下载 Windows x64 版](https://github.com/silevilence/AgentCanvas/releases/latest) · [更新日志](changelog.md) · [快速上手与快捷键](docs/quick-start.md) · [内置组件与图库格式](docs/components.md) · [38 项开发计划](.scratch/0001-agent-canvas/plan.md) · [综合验收](.scratch/0001-agent-canvas/acceptance/report.md)

![实际画板中的可编辑登录示例](.scratch/0001-agent-canvas/acceptance/38-login.png)

## 安装和试用

1. Windows x64 发布包使用电脑上的运行库。请从[微软 .NET 10 下载页](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)安装 Windows x64 版 **.NET Runtime 10** 和 **ASP.NET Core Runtime 10**。已安装 .NET 10 x64 SDK 可以直接使用。详见[微软的安装程序对照表](https://learn.microsoft.com/zh-cn/dotnet/core/install/windows)。
2. 在 [GitHub Releases](https://github.com/silevilence/AgentCanvas/releases/latest) 的附件中下载文件名以 `-win-x64.zip` 结尾的压缩包。
3. 完整解压，保留目录中的所有文件，双击 **AgentCanvas.exe**。

第一次先点 **登录示例** 拖动按钮，或者点 **填格示例**，选中网格后点 **演示解答**。用 Ctrl+V 粘贴截图，按 P 画笔迹。按 V 选中某一笔后按 Delete，只删除这一笔。Ctrl+C 会先预览，确认复制后即可粘贴到聊天框。

无需账号或网络。默认数据目录是 `%LOCALAPPDATA%\AgentCanvas`。单独测试可用 `AgentCanvas.exe --data-dir "D:\AgentCanvas-Test"`。退出后备份整个数据目录，其中含图片、授权和本机配对密钥。

## MCP 连接与交付

首次使用时服务关闭。点右上角 **MCP 未开启 → 开启服务**，把 **复制 Codex 配置** 或 **复制 JSON** 得到的连接信息放进客户端设置。默认是 `http://127.0.0.1:37861/mcp`，使用 Streamable HTTP 和 Bearer 配对。连接配置含密钥，请勿粘贴到对话。使用在线模型前检查分享内容，普通遮盖仍可能保留底图信息。

- **只读 ID** 固定复制时的版本。Agent 可读取或另建副本，在副本里演示修改。
- **可编辑 ID** 持续跟随原图。持有者可以读到后续修改，也能改动原图。在 **复制 ID → 管理授权** 中单独撤销。新建快照不会撤销已有编辑权限。
- **聊天端交付** 优先返回 PNG 和 `readId`。即使客户端只显示文字，用户也能复制完整 ID，在画板上按 Ctrl+V 打开。请将 `editId` 留在工具调用中。

| 工具 | 用法 |
| --- | --- |
| `find_components` | 按 `query` 或 `category` 查找内置及已开放的组件。自建和导入的组件默认私有。 |
| `create_canvas` | 提交 `items`，默认返回画布信息、只读 ID 和 PNG。需要继续编辑时传 `editable: true`。 |
| `read_canvas` | 用 `canvas_id` 读取。可选 `output` 为 `both`、`objects` 或 `image`，可选 `object_id` 和缩略图比例 `scale`。 |
| `apply_changes` | 传可编辑 ID、最近读取的 `base_version` 和 `changes`。整批成功或整批拒绝。冲突后重新读取再决定如何调整。一次写入可整体撤销。 |
| `copy_canvas` | 从指定 ID 授权的版本创建独立画布，返回新画布的只读与编辑 ID。 |

### 一次出题，一次揭晓

第一次调用 `create_canvas`。行列从 1 开始，单格里的数字用字符串表示。

```json
{
  "title": "第二行缺几",
  "editable": true,
  "items": [{
    "kind": "grid", "rows": 5, "columns": 5, "labels": true,
    "caption": "每行填入 1 到 5。第二行少了哪个数？",
    "cells": [
      {"row": 2, "column": 1, "text": "2"},
      {"row": 2, "column": 2, "text": "3"},
      {"row": 2, "column": 3, "text": "4"},
      {"row": 2, "column": 4, "text": "?", "fill": "#FFE39C", "emphasis": true},
      {"row": 2, "column": 5, "text": "1"}
    ]
  }]
}
```

保存题目的 `readId`。用返回的 `editId`、`version` 和 `items[0].id` 填好第二次调用 `apply_changes` 的参数。下面假设版本仍是 1。

```json
{
  "canvas_id": "<editId>",
  "base_version": 1,
  "changes": [
    {"op": "set_cell", "id": "<网格对象 ID>", "row": 2, "column": 4, "text": "5", "fill": "#00786D"},
    {"op": "update", "id": "<网格对象 ID>", "caption": "已有 2、3、4、1，只缺 5。"}
  ]
}
```

第二次会给出新的 `readId`。两个 ID 分别打开题目和答案。[实测 Codex CLI 0.147.0](.scratch/0001-agent-canvas/acceptance/host.md) 能识别工具返回的 PNG。即使允许直接展示图片，所测最终回复仍用文字和只读 ID 交付。

### 画线框和批注

- 放置查到的组件用 `{"kind":"component","componentId":"<组件编号>","x":30,"y":20}`。有文字标签的组件可传 `text`。
- 同批前一个对象可标 `"key":"A"`。下一个对象可用 `"place":{"below":"A","gap":16,"align":"right"}`。连线用 `{"kind":"arrow","from":{"target":"A","edge":"bottom"},"to":{"target":"B","edge":"top"}}`。关系在放置时计算，移动后不会自动跟随。
- 在底图上以原始像素定位。若根据缩略图取点，横坐标为 `(px / scale + offsetX - sourceX) / sourceScaleX`，纵坐标用对应的 Y 字段。导出边长最多 16384 像素，总计最多 3200 万像素。
- 图形库支持本地 `.agentcanvaslib` 以及 `.excalidrawlib` v1、v2 的常用对象。导入前显示可用项、跳过原因和差异。[兼容性说明](.scratch/0001-agent-canvas/excalidraw.md)和[实测样本](tests/AgentCanvas.Tests/Fixtures/Excalidraw/README.md)可用于核对范围。

## 从源码运行与验证

使用 .NET 10 SDK。Windows 上在仓库根目录运行下列命令。若本地 NuGet 缓存已齐全，可给 restore 指定 `-s "$HOME/.nuget/packages" -p:NuGetAudit=false` 离线复用。

```powershell
dotnet restore AgentCanvas.slnx
dotnet run --project src/AgentCanvas --no-restore
```

常规回归使用 Avalonia Headless、Skia 和真实回环 HTTP。测试不会接管实际桌面或调用模型。

```powershell
$env:AGENTCANVAS_EVIDENCE = Join-Path (Get-Location) artifacts/evidence
dotnet test AgentCanvas.slnx -c Release --no-restore --logger "trx;LogFileName=AgentCanvas.trx"
```

[独立验收项目](tests/AgentCanvas.Acceptance)在解决方案之外。仅在有空闲桌面和相应授权时，按[验收清单](.scratch/0001-agent-canvas/acceptance/checklist.md)运行原生进程、输入法、真实剪贴板或真实模型测试。

## 打包

使用 PowerShell 7.2 以上。默认生成依赖本机 .NET 10 和 ASP.NET Core 10 的 Windows x64 目录、ZIP 和 SHA-256 校验文件。版本从 [Directory.Build.props](Directory.Build.props) 读取。打包脚本检查第三方许可清单并逐项核对 ZIP。已存在的版本不会被覆盖，可用 `-Destination` 指定新的输出父目录。

```powershell
./eng/Publish-Windows.ps1 -PackageSource "$HOME/.nuget/packages"
```

上面的命令复用本地缓存。缺少所需包时，去掉 `-PackageSource` 使用已配置的 NuGet 源。需要另行制作包含运行库的测试包时，可加 `-SelfContained`。

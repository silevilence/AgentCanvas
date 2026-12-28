# AgentCanvas

本地画板，使用 F#、Avalonia 和 FuncUI。Windows 上安装 .NET 10 SDK 后从项目根目录运行。

```powershell
dotnet restore
dotnet run --project src/AgentCanvas --no-restore
```

## 桌面自动化

运行 `dotnet test --no-restore --filter "FullyQualifiedName~T01"`。测试通过 Avalonia Headless 驱动真实控件，无需使用当前桌面。将矩形从左侧拖出画布，随后拖入两个矩形并移动左边一个，检查删除和空白点击都不会影响右边矩形。

## 用 MCP 改画

在右上角开启 MCP，复制连接配置到支持 Streamable HTTP 的本机客户端。配对密钥只用于客户端连接。每张图单独决定发哪种 ID。

- **只读 ID** 固定当前版本。收件方可以看图，不能改原图。
- **可编辑 ID** 跟随原图。持有者可以读取后续内容并修改原图。在“复制 ID”菜单逐项撤销。发一份新快照不会撤销旧权限。

Agent 新建画布默认返回只读 ID 和 PNG。需要在后续步骤修改原图时，用 `editable: true` 请求独立的编辑凭据。凭可编辑 ID 读取 `version` 后调用 `apply_changes`，例如

```json
{
  "canvas_id": "<在本机保管的可编辑 ID>",
  "base_version": 1,
  "changes": [
    {"op": "update", "id": "<对象 ID>", "x": 120},
    {"op": "add", "kind": "rect", "x": 20, "y": 160, "width": 180, "height": 56}
  ]
}
```

如版本冲突，请重新读取再决定如何修改。一次提交可以整体撤销。向用户回复时附图和本次返回的 `readId` 即可，例如“已在下方补上输入框。可在 AgentCanvas 通过「只读 ID」打开。”切勿把编辑凭据和配对密钥复述到回复中。

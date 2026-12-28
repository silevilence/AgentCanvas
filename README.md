# AgentCanvas

本地画板，使用 F#、Avalonia 和 FuncUI。Windows 上安装 .NET 10 SDK 后从项目根目录运行。

```powershell
dotnet restore
dotnet run --project src/AgentCanvas --no-restore
```

## 桌面自动化

运行 `dotnet test --no-restore --filter "FullyQualifiedName~T01"`。测试通过 Avalonia Headless 驱动真实控件，无需使用当前桌面。将矩形从左侧拖出画布，随后拖入两个矩形并移动左边一个，检查删除和空白点击都不会影响右边矩形。

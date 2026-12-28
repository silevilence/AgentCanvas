# 内置图形和来源

由本项目在 [Templates.fs](../src/AgentCanvas/Templates.fs) 中用直线、曲线、文本和常规图形组合绘制，供离线使用。每次放置会递归复制，保留可编辑成员。模板使用操作系统已有字体，不打包字体。工具栏图标沿用本仓库原型中的路径。

## UI 线框

| 名称 | 组件键 | 来源 |
| --- | --- | --- |
| 窗口 | window | AgentCanvas 原创 |
| 手机框 | phone | AgentCanvas 原创 |
| 标题栏 | titlebar | AgentCanvas 原创 |
| 侧栏 | sidebar | AgentCanvas 原创 |
| 按钮 | button | AgentCanvas 原创 |
| 输入框 | input | AgentCanvas 原创 |
| 复选框 | check | AgentCanvas 原创 |
| 列表 | list | AgentCanvas 原创 |
| 弹窗 | dialog | AgentCanvas 原创 |
| 图片框 | picture | AgentCanvas 原创 |
| 标签页 | tabs | AgentCanvas 原创 |
| 开关 | toggle | AgentCanvas 原创 |

## 简笔画

| 名称 | 组件键 | 来源 |
| --- | --- | --- |
| 人物 | person | AgentCanvas 原创 |
| 房屋 | home | AgentCanvas 原创 |
| 电脑 | laptop | AgentCanvas 原创 |
| 对话框 | bubble | AgentCanvas 原创 |
| 文件夹 | folder | AgentCanvas 原创 |
| 文件 | file | AgentCanvas 原创 |
| 手机 | mobile | AgentCanvas 原创 |
| 云朵 | sky | AgentCanvas 原创 |
| 数据库 | data | AgentCanvas 原创 |

## 自建库文件

在“管理图库”中选一本库导出为 `.agentcanvaslib`。这是 UTF-8 JSON，`format` 为 `agentcanvas-library`，格式版本为 1。包含组件名称、分类、来源、可编辑图形与所需的 PNG。相同图片共用一份资源。界面和 MCP 不会将库文件传给其他服务。

导入时先预览，再选择条目。同名图库会合并，已存在的组件默认跳过，勾选另存后会加上数字后缀。导出的库不继承分享权限。不要把未脱敏的图片或文字放到要交给别人的库里。

| 单个文件的限制 | 上限 |
| --- | ---: |
| 文件大小 | 64 MiB |
| 组件数 | 256 |
| 对象数（含组合与成员） | 4096 |
| 嵌套深度 | 16 |
| 路径点 | 100000 |
| 网格格数 | 16000 |
| 图片数 | 256 |
| 图片边长 | 16384 像素 |
| 所有图片合计 | 3200 万像素 |

外部资源引用、格式错误和不支持的版本会被拒绝。确认前不写图库，写入时所选组件与资源一起提交。

# Excalidraw 图形库导入可行性

2026-12-28 · [返回需求分析](./spec.md)

**建议支持本地导入。** 用户选择有权使用的 `.excalidrawlib` 文件，预览后将选中条目转为 AgentCanvas 自己的可编辑图形。这个方案可以用 F# 读取 JSON，无需打包网页编辑器，也无需客户端联网。

## 哪些内容可以随软件发布

- **编辑器代码**采用 [MIT 许可](https://github.com/excalidraw/excalidraw/blob/master/LICENSE)。若复制或改写并分发其代码的副本或实质部分，需保留版权声明及许可声明。建议直接按格式实现读取器。
- **官方目录收录的图形库**有独立依据。[目录首页](https://libraries.excalidraw.com/)明确标示所列库均采用 MIT，[图形库仓库许可](https://github.com/excalidraw/excalidraw-libraries/blob/main/LICENSE)允许修改和再分发，保留声明的条件同上。若选用其中素材预装，建议记录作者、来源和版本，在第三方声明中附上对应许可全文。
- **其他来源**不能仅凭文件扩展名判断授权。对目录外文件、另附字体、第三方标志等，预装前分别核对来源与使用条件。授权不清的素材不预装。用户导入自己的库后，默认只保存在本机。

## 可兼容到什么程度

上游分别定义了[画布文件](https://plus.excalidraw.com/docs/sdk/codebase/json-schema)和[图形库文件](https://github.com/excalidraw/excalidraw/blob/master/packages/excalidraw/data/json.ts#L102-L123)。此次只讨论后者。[格式常量](https://github.com/excalidraw/excalidraw/blob/master/packages/common/src/constants.ts)中图形库的 `type` 为 `excalidrawlib`，版本为 2。[读取逻辑](https://github.com/excalidraw/excalidraw/blob/master/packages/excalidraw/data/blob.ts#L212-L222)与[条目类型](https://github.com/excalidraw/excalidraw/blob/master/packages/excalidraw/types.ts#L523-L537)保留了旧版兼容。

| 版本 | 如何取出一个条目的图形 | 可用于后续验收的[官方目录样例](https://github.com/excalidraw/excalidraw-libraries/blob/main/libraries.json) |
| --- | --- | --- |
| v2，优先 | `libraryItems[i].elements` | xxxDeveloper 的 Wireframing placeholders，线框占位组件 |
| v1，建议一并支持 | `library[i]` 本身是图形数组 | Shin Kim 的 Desktop Resolutions，桌面尺寸外框 |

**建议的首轮支持范围**

1. 保留矩形、椭圆、菱形、直线与折线、基础箭头、文字、自由笔迹的相对位置、尺寸、旋转、前后顺序与分组。每次拖入都重新分配对象和组的 ID，修改一个实例不影响另一个。
2. 上游[图元定义](https://github.com/excalidraw/excalidraw/blob/master/packages/element/src/types.ts)还包含手绘粗糙度、随机种子、字体和绑定关系等。允许简化笔触、替换缺失字体、将动态连线转为静态线，在预览中标明差异。遇到无法表现的关键对象，跳过整个条目并说明原因，保留同库其他可用条目。
3. 仅解析本地数据，限制文件大小、对象数和笔迹点数，不访问文件内的链接。未知版本或损坏数据应给出说明，原库与现有画布保持不变。

**验证边界**：本次核对了许可、上游定义和目录元数据，未下载或实测样例。后续应对照原图检查两版样例，再用自制的中文标签、嵌套组、自由笔迹及未知图元验证降级提示。完整 `.excalidraw` 场景读写、逐像素一致和反向导出均不在本建议内。

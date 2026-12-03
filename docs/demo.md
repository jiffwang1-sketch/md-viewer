# MdViewer

一个干净的 Markdown 查看器。

## 特性

- 单文件，双击即用
- 离线渲染，不联网
- 支持标题、表格、代码块、引用和任务列表

## 代码

```csharp
var pipeline = new MarkdownPipelineBuilder()
    .UseAdvancedExtensions()
    .Build();
```

## 表格

| 功能 | 支持 |
|------|------|
| 标题 | 是 |
| 表格 | 是 |
| 代码块 | 是 |
| 引用 | 是 |

> 引用块：安静地待在左边。

- [x] 已完成的事项
- [ ] 待办事项

行内代码 `Console.WriteLine()` 也支持。
# MdViewer

一个干净、轻量的 Markdown 查看器：单文件 exe，双击即用，离线渲染。

![MdViewer 截图](assets/screenshot.png)

## 特性

- 单文件，无安装：一个 exe 双击就跑
- 打开快、离线渲染、不联网
- 支持标题、表格、代码块、引用、任务列表
- 中文排版优化：行高、字重、表格细线

## 使用

1. 从 [Releases](../../releases) 下载 `MdViewer.exe`
2. 双击运行，或把 `.md` 文件拖进窗口
3. 首次运行需要系统有 WebView2 Runtime（Win11 自带；Win10 若没有，安装 [Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 即可）

## 构建

需要：

- Windows 10 / 11
- .NET Framework 4.8（Win10 自带）
- 系统自带的 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319`）

先把依赖包解压到 `pkgs\` 对应目录（NuGet 下载 nupkg 后解压）：

| 包 | 版本 |
|----|------|
| Microsoft.Web.WebView2 | 1.0.4370.26 |
| Markdig | 0.45.0 |
| System.Memory | 4.6.3 |
| System.Buffers | 4.6.1 |
| System.Numerics.Vectors | 4.6.1 |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 |

然后运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

产出 `build\MdViewer.exe`（单文件，依赖已内嵌）。

## 技术栈

- C# .NET Framework 4.8 + WinForms
- Microsoft.Web.WebView2 渲染
- Markdig 解析 Markdown

## 许可证

[MIT](LICENSE)
# MdViewer

> 双击秒开、只读、不联网的 Markdown 查看器。

不是编辑器，也不打算变成编辑器。打开 `.md` 看一眼，看完就关。

![MdViewer 截图](assets/screenshot.png)

<details>
<summary>深色模式 + 全文搜索</summary>

![深色模式与搜索](assets/screenshot-dark.png)

</details>

## 为什么再做一个

- **VS Code / Typora 太重**：开编辑器、开项目、等它启动。这里双击就到。
- **只读**：没有编辑模式，不会误改文件。
- **不联网**：不登录、不上传、不收集。

## 特性

- 单文件绿色版：一个 exe 双击就跑，卸载就是删掉
- 双击秒开，只读查看
- 离线渲染，不联网
- 支持标题、表格、代码块、引用、任务列表
- Ctrl+F 全文搜索，高亮并上下跳转
- 大纲目录：左上角按钮展开，点击跳转、自动高亮当前章节
- 深色模式：右上角切换，记忆选择；默认跟随系统
- 本地图片相对路径正常显示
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

克隆下来直接跑就行：

```powershell
git clone <仓库地址> md-viewer
cd md-viewer
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

产出 `build\MdViewer.exe`（单文件，依赖已内嵌），双击即可用。

### 依赖从哪来

编译要 8 个 dll，脚本按这个顺序找：

1. `pkgs\<包名>\...` —— 本地开发用，手动把 NuGet 的 nupkg 解压到这里（共 69MB，所以不进仓库）
2. `vendor\deps\` —— 仓库里带了一份 dll 副本，新克隆的机器走这条，无需联网

两边都找不到才会报错，并列出缺哪几个。

| 包 | 版本 |
|----|------|
| Microsoft.Web.WebView2 | 1.0.4370.26 |
| Markdig | 0.45.0 |
| System.Memory | 4.6.3 |
| System.Buffers | 4.6.1 |
| System.Numerics.Vectors | 4.6.1 |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 |

### 换一台电脑的完整流程

1. 装 .NET Framework 4.8（Win10 1809 以后自带，没有就装）
2. 确认有 WebView2 Runtime（Win11 自带；Win10 没装的话从[这里](https://developer.microsoft.com/microsoft-edge/webview2/)装 Evergreen Runtime）
3. `git clone` 下来
4. `powershell -ExecutionPolicy Bypass -File .\build.ps1`
5. 双击 `build\MdViewer.exe`

想让它接管 `.md` 双击打开，注册表加两处即可（免管理员，写在 HKCU 下）：

```powershell
$exe = "C:\path\to\build\MdViewer.exe"
New-Item -Path 'HKCU:\Software\Classes\MdViewer.md\shell\open\command' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Classes\MdViewer.md\shell\open\command' -Name '(default)' -Value ('"' + $exe + '" "%1"')
Set-ItemProperty -Path 'HKCU:\Software\Classes\.md' -Name '(default)' -Value 'MdViewer.md'
```

## 技术栈

- C# .NET Framework 4.8 + WinForms
- Microsoft.Web.WebView2 渲染
- Markdig 解析 Markdown

## 许可证

[MIT](LICENSE)
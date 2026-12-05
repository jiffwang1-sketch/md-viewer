# MdViewer

双击 `.md` 文件，窗口里就是排好版的正文。看完按 `Esc` 或者关掉就没了。

不是编辑器！不是编辑器！不是编辑器！

没有侧边栏文件夹树，没有插件市场，没有账号——打开一个文件、看完关掉就这么简单

![MdViewer 截图](assets/screenshot.png)

![深色模式 + 全文搜索](assets/screenshot-dark.png)

## 为什么又造一个

手上的选择其实不少，但：

- **VS Code**：为了看一个文件启动一整个 IDE，加载扩展，再把 Markdown 预览开出来。等它好了我已经不想看了。
- **Typora**：好用，但要装、要钱，而且它默认是编辑器——鼠标点一下就可能改到字。
- **浏览器插件**：得先把文件拖进浏览器，或者干脆上传到某个在线预览站。后者我不太想干。
- **记事本**：够快，但 `.md` 在它眼里就是一堆 `#` 和 `|`。

所以目标就一句话：**双击 → 看到排好版的正文 → 关掉**。中间不出现任何需要我操作的东西。

## 它做了什么

- **单文件绿色版**，一个 exe，2.2 MB。卸载就是删掉，注册表只在你主动绑文件关联时才写两条。
- **离线渲染**，不联网、不登录、不上传。断网也能用。
- **GFM 全套**：标题、表格、代码块、引用、任务列表、删除线、脚注、自动链接。
- **代码高亮**（Prism，12 种常见语言），亮色暗色两套配色。
- **大纲目录**：左上角 `☰` 展开，点标题跳过去，滚动时自动高亮当前章节。
- **Ctrl+F 全文搜索**：高亮、上下跳转、实时计数。搜索框清掉就恢复原样。
- **深色模式**：右上角 `☾` 切换，默认跟系统走，手动切过就记住你的选择。
- **本地图片**：相对路径正常显示，不用把图片传到网上。
- **中文排版**：行高、段间距、标题字重、表格细线都按中文阅读习惯调过。

### 能开多大的文件

不只是「能打开」，是「能正常用」。

7.9 MB、一万五千个标题的文档，从双击到能滚动大约 1 秒。大文件会自动切到精简渲染管线——自动锚点、脚注这类代价高的特性关掉，换来打开速度。滚动靠 `content-visibility` 只渲染看得见的部分，不会卡（可能还是会有点）。

Ctrl+F 在这个体量的文档里也是秒回的。最早的实现每敲一个字都重建整个 DOM，输入 30 个字要卡 40 秒以上；现在是原地把高亮节点换回文本节点，同样的操作 38 毫秒。

## 用起来

1. 从 [Releases](../../releases) 下载 `MdViewer.exe`，放哪都行，绿色版
2. 双击运行，或者把 `.md` 文件拖进窗口
3. 需要 WebView2 Runtime：Win11 自带；Win10 没有的话装一下 [Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

想让它接管 `.md` 的双击打开，在 HKCU 下写两处即可（不需要管理员）：

```powershell
$exe = "C:\path\to\MdViewer.exe"
New-Item -Path 'HKCU:\Software\Classes\MdViewer.md\shell\open\command' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Classes\MdViewer.md\shell\open\command' -Name '(default)' -Value ('"' + $exe + '" "%1"')
Set-ItemProperty -Path 'HKCU:\Software\Classes\.md' -Name '(default)' -Value 'MdViewer.md'
```

## 从源码构建

要的东西系统里都有，不用装 SDK：

- Windows 10 / 11
- .NET Framework 4.8（Win10 1809 之后自带）
- 系统自带的 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319`）

```powershell
git clone https://github.com/jiffwang1-sketch/md-viewer.git md-viewer
cd md-viewer
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

产出 `build\MdViewer.exe`，依赖的 8 个 dll 已经内嵌进去，拷走就能跑。

### 依赖从哪来

编译要 8 个 dll，脚本按顺序找两个地方：

1. `vendor\deps\` —— 仓库里带了一份副本，新克隆的机器走这条，**不需要联网**
2. `pkgs\<包名>\...` —— 自己开发时用，手动把 NuGet 的 nupkg 解压进来（69 MB，所以不进仓库）

两边都没有才会报错，并且会告诉你是缺哪几个。

| 包 | 版本 |
|----|------|
| Microsoft.Web.WebView2 | 1.0.4370.26 |
| Markdig | 0.45.0 |
| System.Memory | 4.6.3 |
| System.Buffers | 4.6.1 |
| System.Numerics.Vectors | 4.6.1 |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 |

## 技术栈

C# / .NET Framework 4.8 / WinForms 做外壳，WebView2 负责渲染，Markdig 解析 Markdown。没有构建系统，`build.ps1` 里就是一条 `csc.exe` 命令行。

三件事值得单独说：

**大文件不能走同一个管线。** Markdig 的 `UseAutoIdentifiers()` 在一万五千个标题上是 O(n²)，要 11 秒。所以超过 100 万字符的文档切到精简管线，同一份文档 831 毫秒。

**`NavigateToString` 有 2 MB 上限。** 超过会直接抛异常。大文件的 HTML 先写进 exe 旁边的临时文件，再用 `file://` 导航，退出时删掉。

**WebView2 的数据目录不总是可写。** 从带 Low 完整性标签的目录启动（比如挂在沙箱里的工作盘），进程写不进 `%LocalAppData%`，controller 创建会失败，报 `0x8000FFFF`。所以启动时做的不是「尝试建目录」，而是真写一个探针文件验证可写，不能写就换到 exe 旁边的目录。

## 版本

版本号按提交顺序走，从 `1.0.0` 到现在的 `1.0.8`，每个版本都打了 tag。

- `1.0.0` 能打开
- `1.0.1` 定调：只读查看器，不打算变成编辑器
- `1.0.2` Ctrl+F
- `1.0.3` 大纲目录 + 深色模式
- `1.0.4` 代码高亮
- `1.0.5` 大文件 + 启动优化
- `1.0.6` 搜索重构 + 一批健壮性修复
- `1.0.7` 修 WebView2 数据目录不可写导致的启动失败
- `1.0.8` 彩色图标生效、代码注释不再用斜体（中文斜体糊）、日志不再被正常导航刷满

## 制作分工

- **deepseek v4.1flash**：95%。负责干活，以及装勤奋和流口水打转。
- **本人**：5%。完全新手，保守估计 Token 消耗量 5 亿+。
  - 其中 5% = 思路 3% + 拍板 1% + 背锅 1%。
  - 日常台词：「可以，没问题，ok，继续，不对，你理解错了，要不改内核吧。你等一下」。

AI 不背锅，锅由作者按实际情况承担，也可能不承担。

## 许可证

[MIT](LICENSE)

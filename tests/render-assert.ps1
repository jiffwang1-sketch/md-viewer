param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot)
)

# 渲染断言测试。不启动 exe，直接调 Markdig 走和 MdRenderer 相同的管线配置，
# 校验输出里该有的有、不该有的没有。
#
# 之所以不测编译产物：MdRenderer 是 internal 且和 WebView2 绑在一起，
# 没有 csc 的环境跑不了；而管线配置是渲染正确性的全部，逐条断言性价比更高。
#
# 用法：powershell -ExecutionPolicy Bypass -File .\tests\render-assert.ps1

$ErrorActionPreference = "Stop"

$markdig = Join-Path $Root "lib\Markdig.dll"
if (!(Test-Path $markdig)) {
    $markdig = Join-Path $Root "vendor\deps\Markdig.dll"
}
if (!(Test-Path $markdig)) {
    throw "找不到 Markdig.dll，先跑一次 build.ps1（它会把依赖拷进 lib\）"
}

# 用字节加载而不是 Add-Type -Path / LoadFrom：会话进程常带 Low 完整性标签，
# 从被标记的盘 LoadFrom 会被拒（0x80131515）。这正是 src/Program.cs:111 绕开的坑。
#
# 依赖要在用到之前先全部加载进 AppDomain：PowerShell 宿主自己已经解析失败过一次，
# 这时再挂 AssemblyResolve 不会有人来问，所以直接预加载最省事。
$script:libDir = Split-Path -Parent $markdig
foreach ($name in @("System.Runtime.CompilerServices.Unsafe", "System.Buffers",
                    "System.Numerics.Vectors", "System.Memory", "Markdig")) {
    $dll = Join-Path $script:libDir ($name + ".dll")
    if (Test-Path $dll) {
        [void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dll))
    }
}
$script:markdigAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($markdig))

# 与 src/MdRenderer.cs 的 StandardPipeline 保持一致。改了那边记得同步这里。
$script:pipe = [Markdig.MarkdownPipelineBuilder]::new()
$script:pipe = [Markdig.MarkdownExtensions]::UsePipeTables($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::UseAutoIdentifiers($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::UseEmphasisExtras($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::UseTaskLists($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::UseAutoLinks($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::UseFootnotes($script:pipe)
$script:pipe = [Markdig.MarkdownExtensions]::DisableHtml($script:pipe)
$script:pipeline = $script:pipe.Build()

$pass = 0
$fail = 0

function Assert-Contains {
    param([string]$Name, [string]$Html, [string]$Needle)
    if ($Html.Contains($Needle)) {
        Write-Host "  PASS  $Name" -ForegroundColor Green
        $script:pass++
    } else {
        Write-Host "  FAIL  $Name" -ForegroundColor Red
        Write-Host "        期望包含: $Needle" -ForegroundColor DarkGray
        Write-Host "        实际输出: $Html" -ForegroundColor DarkGray
        $script:fail++
    }
}

function Assert-NotContains {
    param([string]$Name, [string]$Html, [string]$Needle)
    if (!$Html.Contains($Needle)) {
        Write-Host "  PASS  $Name" -ForegroundColor Green
        $script:pass++
    } else {
        Write-Host "  FAIL  $Name" -ForegroundColor Red
        Write-Host "        不应包含: $Needle" -ForegroundColor DarkGray
        Write-Host "        实际输出: $Html" -ForegroundColor DarkGray
        $script:fail++
    }
}

function Render([string]$md) {
    return [Markdig.Markdown]::ToHtml($md, $script:pipeline)
}

Write-Host "`n== 基础 GFM ==" -ForegroundColor Cyan

# 注意：PowerShell 双引号里反引号是转义符，所以 md 的行内代码要用单引号包。
$h = Render '# 标题

正文**加粗**和`代码`。'
Assert-Contains "标题渲染成 h1" $h "<h1"
Assert-Contains "加粗渲染成 strong" $h "<strong>"
Assert-Contains "行内代码渲染成 code" $h "<code>代码</code>"

$h = Render "| a | b |`n|---|---|`n| 1 | 2 |"
Assert-Contains "管道表格渲染成 table" $h "<table>"
Assert-Contains "表格有 tbody" $h "<tbody>"

$h = Render "- [x] 做完了`n- [ ] 没做完"
Assert-Contains "任务列表有 checkbox" $h 'type="checkbox"'

$h = Render "~~删除线~~"
Assert-Contains "删除线渲染成 del" $h "<del>"

$h = Render "脚注[^1]`n`n[^1]: 注释内容"
Assert-Contains "脚注渲染" $h "footnote"

$h = Render "https://example.com"
Assert-Contains "自动链接渲染成 a" $h "<a href"

Write-Host "`n== 安全：原始 HTML 必须被转义 ==" -ForegroundColor Cyan

# 这是 1.0.9 加 DisableHtml() 的核心目的：md 里的 HTML 绝不能进 DOM。
$h = Render "<script>alert(1)</script>"
Assert-NotContains "script 标签不执行" $h "<script>"
Assert-Contains "script 被转义成文本" $h "&lt;script&gt;"

$h = Render '<img src=x onerror="alert(1)">'
Assert-NotContains "img onerror 不执行" $h "onerror=""alert"
Assert-NotContains "img 标签不成标签" $h "<img src=x"

$h = Render "<iframe src=`"https://evil.example`"></iframe>"
Assert-NotContains "iframe 不执行" $h "<iframe"

$h = Render "<a href=`"javascript:alert(1)`">点我</a>"
Assert-NotContains "javascript: 链接不生成" $h "href=""javascript:"

Write-Host "`n== 安全：标准 md 语法不受影响 ==" -ForegroundColor Cyan

# DisableHtml 只挡原始 HTML，标准语法必须照常工作。
$h = Render "![图](pic.png)"
Assert-Contains "md 图片语法正常" $h '<img src="pic.png"'
Assert-NotContains "md 图片没被误转义" $h "&lt;img"

$h = Render "[链接](https://example.com)"
Assert-Contains "md 链接语法正常" $h '<a href="https://example.com"'

Write-Host "`n== 中文 ==" -ForegroundColor Cyan

$h = Render "# 中文标题`n`n中文正文，带标点。"
Assert-Contains "中文标题正常" $h "中文标题"
Assert-Contains "中文正文正常" $h "中文正文"

$h = Render "| 检查项 | 通过标准 |`n|--------|----------|`n| 配置校验 | 0 个 error |"
Assert-Contains "中文表格正常" $h "配置校验"
Assert-Contains "中文表头正常" $h "通过标准"

Write-Host "`n== 大文件管线口径 ==" -ForegroundColor Cyan

# 1.0.9 统一了 Large 标志：PrepareFile 算一次，Render 用它。
# 这里只校验阈值常量本身没被改坏。
$src = Get-Content (Join-Path $Root "src\MdRenderer.cs") -Raw
Assert-Contains "LargeCharThreshold 仍是 100 万字符" $src "LargeCharThreshold = 1000000"
Assert-Contains "两条管线都加了 DisableHtml" $src ".DisableHtml()"

$viewer = Get-Content (Join-Path $Root "src\ViewerForm.cs") -Raw
Assert-Contains "Navigate 按 UTF-8 字节判断" $viewer "GetByteCount"
Assert-NotContains "Navigate 不再按字符数判断" $viewer "if (html.Length < 1500000)"

Write-Host ""
if ($fail -gt 0) {
    Write-Host "失败 $fail 项，通过 $pass 项" -ForegroundColor Red
    exit 1
}
Write-Host "全部通过：$pass 项" -ForegroundColor Green
exit 0

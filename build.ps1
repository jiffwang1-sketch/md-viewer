$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root "src"
$lib  = Join-Path $root "lib"
$pkgs = Join-Path $root "pkgs"
$out  = Join-Path $root "build"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (!(Test-Path $csc)) { throw "找不到 csc.exe：$csc" }

# 编译前先杀掉正在运行的旧进程，否则 dll 被锁无法覆盖
Get-Process MdViewer -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# 准备依赖。两条路，先试 pkgs\（本地开发用），没有就退到 vendor\deps\ 里的 dll 副本。
# 这样新克隆下来的仓库（pkgs\ 被 gitignore 掉了，69MB 不进仓库）也能直接构建。
New-Item -ItemType Directory -Force -Path $lib, $out | Out-Null

$depMap = @(
    @{ Name = "Microsoft.Web.WebView2.Core.dll";      Pkg = "webview2\lib\net462\Microsoft.Web.WebView2.Core.dll" },
    @{ Name = "Microsoft.Web.WebView2.WinForms.dll"; Pkg = "webview2\lib\net462\Microsoft.Web.WebView2.WinForms.dll" },
    @{ Name = "Markdig.dll";                          Pkg = "markdig\lib\net462\Markdig.dll" },
    @{ Name = "WebView2Loader.dll";                   Pkg = "webview2\runtimes\win-x64\native\WebView2Loader.dll" },
    @{ Name = "System.Memory.dll";                    Pkg = "system.memory\lib\net462\System.Memory.dll" },
    @{ Name = "System.Buffers.dll";                   Pkg = "system.buffers-4.6.1\lib\net462\System.Buffers.dll" },
    @{ Name = "System.Numerics.Vectors.dll";          Pkg = "system.numerics.vectors-4.6.1\lib\net462\System.Numerics.Vectors.dll" },
    @{ Name = "System.Runtime.CompilerServices.Unsafe.dll"; Pkg = "system.runtime.compilerservices.unsafe-6.1.2\lib\net462\System.Runtime.CompilerServices.Unsafe.dll" }
)

$missing = @()
foreach ($dep in $depMap) {
    $fromPkg  = Join-Path $pkgs $dep.Pkg
    $fromVend = Join-Path (Join-Path $root "vendor\deps") $dep.Name
    if (Test-Path $fromPkg) {
        Copy-Item $fromPkg $lib -Force
    } elseif (Test-Path $fromVend) {
        Copy-Item $fromVend $lib -Force
    } else {
        $missing += $dep.Name
    }
}
if ($missing.Count -gt 0) {
    throw ("缺少依赖：" + ($missing -join ", ") + "`n从 NuGet 下载对应 nupkg 解压到 pkgs\，或把它们放进 vendor\deps\")
}

$sources = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }

$runtimeDlls = @(
    "Microsoft.Web.WebView2.Core.dll",
    "Microsoft.Web.WebView2.WinForms.dll",
    "Markdig.dll",
    "WebView2Loader.dll",
    "System.Memory.dll",
    "System.Buffers.dll",
    "System.Numerics.Vectors.dll",
    "System.Runtime.CompilerServices.Unsafe.dll"
)

$icon = Join-Path $root "assets\mdviewer.ico"
if (!(Test-Path $icon)) { throw "找不到图标：$icon" }

$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/utf8output",
    ("/win32icon:" + $icon),
    ("/out:" + (Join-Path $out "MdViewer.exe")),
    ("/resource:" + (Join-Path $src "style.css") + ",MdViewer.style.css"),
    ("/resource:" + (Join-Path $src "prism-bundle.js") + ",MdViewer.prism.js")
)
foreach ($dll in $runtimeDlls) {
    $cscArgs += ("/resource:" + (Join-Path $lib $dll))
}
$cscArgs += @(
    ("/r:" + (Join-Path $lib "Microsoft.Web.WebView2.Core.dll")),
    ("/r:" + (Join-Path $lib "Microsoft.Web.WebView2.WinForms.dll")),
    ("/r:" + (Join-Path $lib "Markdig.dll")),
    ("/r:" + (Join-Path $lib "System.Memory.dll")),
    "/r:System.Windows.Forms.dll",
    "/r:System.Drawing.dll"
) + $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，exit $LASTEXITCODE" }

$exe = Join-Path $out "MdViewer.exe"
Write-Host "OK: $exe  ($([math]::Round((Get-Item $exe).Length / 1MB, 2)) MB)"
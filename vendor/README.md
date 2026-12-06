# vendor

第三方素材，只作参考，构建时不参与编译。

## deps/

构建依赖的 8 个 dll 副本。`build.ps1` 在找不到 `pkgs/`（本地 NuGet 解包目录，
69MB，不进仓库）时会从这里取，所以新克隆的仓库可以直接构建，不用联网。

| 文件 | 来源包 | 版本 |
|---|---|---|
| Microsoft.Web.WebView2.Core.dll | Microsoft.Web.WebView2 | 1.0.4370.26 |
| Microsoft.Web.WebView2.WinForms.dll | Microsoft.Web.WebView2 | 1.0.4370.26 |
| WebView2Loader.dll | Microsoft.Web.WebView2 | 1.0.4370.26 |
| Markdig.dll | Markdig | 0.45.0 |
| System.Memory.dll | System.Memory | 4.6.3 |
| System.Buffers.dll | System.Buffers | 4.6.1 |
| System.Numerics.Vectors.dll | System.Numerics.Vectors | 4.6.1 |
| System.Runtime.CompilerServices.Unsafe.dll | System.Runtime.CompilerServices.Unsafe | 6.1.2 |

## package/

Prism.js 1.29.0 的源码（MIT）。`src/prism-bundle.js` 是从这里挑出需要的语言模块
拼起来的成品，已编进 exe。平时用不到，只有要改高亮语言、重新拼 bundle 时才会翻。

来源：https://github.com/PrismJS/prism/releases/tag/v1.29.0

已按 `src/prism-bundle.js` 的实际内容裁剪过，只保留拼 bundle 用得到的部分
（原来 597 个语言组件，现在 15 个）：

| 类别 | 保留内容 |
|---|---|
| 核心 | `prism-core`、`prism-markup`、`prism-clike` |
| 语言 | `css`、`javascript`、`bash`、`csharp`、`json`、`python`、`sql`、`markdown`、`ini`、`toml`、`yaml`、`powershell` |
| 插件 | `plugins/file-highlight`（bundle 里唯一的插件） |
| 元数据 | `prism.js`、`components.json`、`components.js`、`dependencies.js`、`package.json`、`LICENSE`、`CHANGELOG.md` |

`themes/` 整个删了——高亮配色是 `src/style.css` 里自己写的，没用 Prism 的主题。

要加新语言：从上面那个 release 地址下完整包，把对应 `components/prism-<lang>.js`
和 `.min.js` 拷进 `components/`，再重拼 `src/prism-bundle.js`。
裁掉的文件在 git 历史里都能找回来（`git log --diff-filter=D -- vendor/package`）。

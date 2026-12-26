[English](install.md) · **中文** · [日本語](install.ja.md) · [Español](install.es.md) · [فارسی](install.fa.md) · [हिन्दी](install.hi.md) · [العربية](install.ar.md)

# 手动安装

`godot-cli install-plugin ./MyGodotProject` 用一条幂等命令完成本页的所有步骤（见 [README](README.zh-CN.md#quick-start)）。本页适用于通过 Asset Library 安装或手动管理的项目。

<a id="requirements"></a>
## 要求

- **Godot 4.3 或更高版本的 .NET（mono）版。** 你的游戏代码可以继续使用 GDScript，但插件是 C#：请用 .NET 版编辑器打开项目，并为其提供一个 C# 项目文件（`.csproj`）。对于现有的 GDScript 项目，执行一次 **Project → Tools → C# → Create C# solution** 即可。插件的 csproj 以 `Godot.NET.Sdk/4.3.0` 作为最低版本；CI 测试 Godot 4.3、4.4、4.5、4.6、4.7 和 4.8。
- **.NET 10 SDK（推荐）；仍支持 .NET 8**。项目可以面向 `net10.0` 或 `net8.0`（最低；.NET 9 已停止支持，未经测试）：插件以源码形式分发，并使用你项目的 `TargetFramework` 编译，`godot-cli install-plugin` 从不修改它。CI 测试 `net8.0` 和 `net10.0`。如果安装了 .NET 10 运行时，无论你的 `TargetFramework` 是什么（Godot 编辑器使用已安装的最新运行时），请阅读[重载的已知问题](custom-tools.zh-CN.md)。
- **Windows、macOS 或 Linux。** Godot-MCP 在这三个系统上都能运行。

<a id="1-add-the-addon"></a>
## 1. 添加插件

任选其一：

- **Godot Asset Library。** 在编辑器中打开 **AssetLib** 选项卡，搜索 **Godot-MCP**，然后点击 **Download** 和 **Install**。文件会放到 `res://addons/godot_mcp/`。网页：[godotengine.org/asset-library/asset/5245](https://godotengine.org/asset-library/asset/5245)。
- **GitHub Release。** 从[最新发布版](https://github.com/IvanMurzak/Godot-MCP/releases/latest)下载 `godot-mcp-addon-<version>.zip` 并解压到项目根目录（压缩包中已包含 `addons/godot_mcp/`）。
- **从源码。** 将本仓库中的 `addons/godot_mcp/` 复制到项目的 `addons/` 文件夹。

<a id="2-add-the-nuget-packages-and-the-extension-catalog"></a>
## 2. 添加 NuGet 包和扩展目录

Godot 会把项目中的所有 `.cs` 文件编译成一个程序集，因此项目的 `.csproj` 必须引用插件所用的包。请严格使用你安装的发布版对应的版本：`godot-cli install-plugin` 会替你写入它们，发布版 zip 在 `addons/godot_mcp/nuget-deps.json` 中列出它们，每个发布标签的 `Godot-MCP.csproj` 中也都有它们（[最新发布版](https://github.com/IvanMurzak/Godot-MCP/releases/latest)）：

```xml
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.McpPlugin"     Version="<version>" />
  <PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
  <PackageReference Include="com.IvanMurzak.Rql"           Version="<version>" />
</ItemGroup>

<!-- 仅编辑器：导出的游戏（ExportDebug / ExportRelease）不包含 Roslyn。 -->
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.CodeExec"        Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="com.IvanMurzak.CodeExec.Roslyn" Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp"  Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
</ItemGroup>

<!-- 嵌入扩展目录，否则停靠面板的 Extensions 列表为空。 -->
<ItemGroup>
  <EmbeddedResource Include="addons/godot_mcp/extensions.catalog.json" LogicalName="Godot-MCP.extensions.catalog.json" Condition="Exists('addons/godot_mcp/extensions.catalog.json')" />
</ItemGroup>
```

| 包 | 作用 |
| --- | --- |
| [`com.IvanMurzak.McpPlugin`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin) | MCP 插件客户端 |
| [`com.IvanMurzak.McpPlugin.Rql`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin.Rql) | McpPlugin 的 RQL 层：工具的 schema、参数和结果 |
| [`com.IvanMurzak.Rql`](https://www.nuget.org/packages/com.IvanMurzak.Rql) | RQL，所有工具的值层，在编辑器和游戏中均使用（PolyForm Shield） |
| [`com.IvanMurzak.CodeExec`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec) + [`.Roslyn`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec.Roslyn) | Code-Exec，`csharp-exec` 的底层实现（PolyForm Shield） |
| [`Microsoft.CodeAnalysis.CSharp`](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp) | Roslyn，`csharp-exec` 使用的 C# 编译器 |

- 三个仅编辑器使用的包带有 `Condition`，使其不进入导出构建，因此发布的游戏不包含 Roslyn（[ARCHITECTURE.md](ARCHITECTURE.md#editor-only-nuget-packages-no-roslyn-in-an-exported-game)）。RQL 没有 `Condition`：游戏内工具也会用到它。由旧版 `install-plugin` 配置的项目中，RQL 带有仅编辑器的 `Condition`；请再次运行 `godot-cli install-plugin`（它会将其移除），或手动删除该 `Condition`。
- `<EmbeddedResource>` 是必需的：插件从自身程序集中读取该目录，其 `LogicalName` 必须严格为 `Godot-MCP.extensions.catalog.json`。
- 在 `<PropertyGroup>` 中保留 `<EnableDynamicLoading>true</EnableDynamicLoading>`（Godot 的 C# 模板自带）。没有它，包的程序集不会被复制到游戏程序集旁边，从编辑器启动的游戏将无法创建任何 C# 脚本（"Cannot instantiate C# script because the associated class could not be found"）。

运行 `dotnet restore`，然后构建。无需复制任何 DLL：在编辑器运行时，插件的程序集解析器会通过构建生成的 `*.deps.json` 在 NuGet 全局包文件夹中找到它们。

用旧版插件创建的项目：[从 ReflectorNet 迁移](migration-reflectornet.zh-CN.md)。

<a id="3-enable-the-plugin"></a>
## 3. 启用插件

**Project → Project Settings → Plugins → Godot-MCP → Enable。** Output 面板会输出：

```
[Godot-MCP] plugin loaded
```

没有出现这一行，也没有停靠面板？请检查 `project.godot` 中 `[dotnet]` 下的 `project/assembly_name` 是否就是 `.csproj` 构建出的程序集名称：即其中的 `<AssemblyName>`，没有时则为去掉 `.csproj` 的文件名。两者不一致时，Godot 不会加载项目的任何 C#，也不会显示任何消息；`godot-cli check` 会指出不一致之处以及需要修改的那一行。

<a id="4-connect-an-ai-agent"></a>
## 4. 连接 AI 智能体

安装任意 MCP 客户端（Claude Code、Claude Desktop、Cursor、带 Copilot 的 VS Code、Codex、Gemini 等），然后写入其配置：

```bash
godot-cli setup-mcp claude-code ./MyGodotProject   # godot-cli setup-mcp --list 列出所有智能体 id
```

编辑器停靠面板的 **Configure** 按钮会写入相同的配置。默认使用绑定到项目的云端 URL `<host>/mcp/p/<pin>`，这样即使连接了多个编辑器，在此文件夹中启动的智能体也能访问本项目的编辑器；传入 `--no-pin` 则使用不带绑定的 `<host>/mcp` URL。在 Cloud 模式下，配置中带有本项目的密钥（`Authorization: Bearer agd_pk_…`）；未登录或使用 `--oauth` 时，配置只含 URL，智能体通过自己的 OAuth 登录。连接模式和环境变量：[connection.md](connection.zh-CN.md)。

<a id="web-export"></a>
## Web 导出

任何 Godot 4 .NET 编辑器（4.3 至 4.7）都无法导出到 Web：每个版本都会以 "Exporting to Web is currently not supported in Godot 4 when using C#/.NET" 拒绝，而且 .NET 导出模板中没有 Web 模板。装有插件的 **GDScript** 游戏仍然可以通过**同一版本的标准（非 .NET）编辑器**导出到 Web。该编辑器无法加载插件的 C#，而游戏也从不运行它。日常开发继续使用 .NET 编辑器。

1. 在任一编辑器中**添加 Web 预设**：**Project → Export… → Add… → Web**。.NET 编辑器允许添加它，只是拒绝用它导出。可选：在 **Resources → Filters to exclude files** 中添加 `addons/godot_mcp/*`，这样插件的图标（约 100 KB）就不会进入 `.pck`。
2. 从 [godotengine.org](https://godotengine.org/download/archive/) **获取你所用版本的标准编辑器**（例如 `Godot_v4.5.1-stable_win64.exe.zip`），并安装它的导出模板（在该编辑器中使用 **Editor → Manage Export Templates**，或使用它的 `.tpz`）。这些模板与 .NET 模板分开安装。
3. **导出。** `godot-cli export Web build/web/index.html`（第一个参数是预设名称）。当 `godot-cli` 解析到的编辑器是 .NET 构建时，它会改用同一版本的标准编辑器导出：一个未重命名的官方构建（`Godot_v4.5.1-stable_win64[_console].exe`、`Godot_v4.5.1-stable_linux.x86_64`），位于 .NET 编辑器所在文件夹旁、`PATH` 上或常用安装文件夹中。在 macOS 上，或使用重命名过的二进制文件时，请用 `--editor-path` 传入（macOS 上为 `Godot.app/Contents/MacOS/Godot`）。也可以在标准编辑器中打开项目，使用 **Project → Export…**，选择 Web 预设，然后点击 **Export Project**。该编辑器会警告项目使用了 C#，并针对 `GodotMcpPlugin.cs` 显示 *Unable to load addon script*：两者都在预期之中。插件保持启用，.NET 编辑器也会像以前一样加载它。

含有其他 C# 脚本（游戏代码或其他插件的脚本）的项目在 Godot 4 中无法导出到 Web：对于 Web 预设，无论使用哪个编辑器，`godot-cli export` 都会以该消息停止。

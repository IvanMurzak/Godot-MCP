[English](migration-reflectornet.md) · **中文** · [日本語](migration-reflectornet.ja.md) · [Español](migration-reflectornet.es.md) · [فارسی](migration-reflectornet.fa.md) · [हिन्दी](migration-reflectornet.hi.md) · [العربية](migration-reflectornet.ar.md)

# 从 ReflectorNet 迁移

软件包 `com.IvanMurzak.ReflectorNet` 已停用。插件仍需要的部分现在属于 `com.IvanMurzak.McpPlugin`，**命名空间不变**，因此 `using com.IvanMurzak.ReflectorNet.Utils;` 和 `MainThread.Instance.Run(…)` 无需修改。工具的值由 RQL 读取和显示。

## 更新项目

运行 `npx godot-cli@latest update ./MyGodotProject`（或 `install-plugin`）。它会从 `.csproj` 中移除该包，添加 `com.IvanMurzak.McpPlugin.Rql`，并说明做了什么。0.44.0 及更早的 godot-cli 会更新插件，但会留下旧包：请再运行一次上面的命令。手动操作（[全部软件包](install.zh-CN.md)）：

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

更新扩展：停用之前制作的扩展包会重新引入 ReflectorNet，项目中每个类型就会出现两次（`CS0433`）。把它们的 `Version` 设为 `*` 或当前版本。以下命令会指出是谁引入的：

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

用新的 `com.IvanMurzak.McpPlugin` 重新构建你自己的库。对于无法重新构建的库，请添加旧包的最后一个版本，它只转发类型：

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

## 替代方案

| 之前 | 现在 |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | `IRqlModule` 中的 RQL 适配器，或类型上的 `[JsonConverter]`（[示例](custom-tools.zh-CN.md)）。大多数转换器可以直接删除：RQL 会自行读取公共成员。 |
| `IReflectorModule` 中的 `Reflector.JsonSerializer.AddConverter(…)` | 仍用于 prompt 和 resource。工具请使用类型上的 `[JsonConverter]` 或适配器。 |
| `SerializedMember`, `SerializedMemberList` | 你自己的类。任意 JSON：`JsonElement` 或 `JsonNode`。 |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | 不变，现在来自 `com.IvanMurzak.McpPlugin`。 |

## 消息的含义

| 消息 | 含义与处理 |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | 项目仍在引入旧包：来自 `.csproj`、扩展或库。按上文移除或更新。 |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` 已清理项目，无需操作。 |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | 某个扩展固定在旧版本：把它的 `Version` 设为 `*`。 |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | 你的模块可以运行，但它注册的反射转换器对工具不再起作用。按上文替换。 |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | 模块使用了已不存在的内容，多半是反射转换器。程序集的其余部分正常工作。 |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | 某个库是用旧包构建的。其中不使用旧包的工具可以工作；请重新构建它，或添加 6.0.0 版本。 |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | 同上，发生在调用这样的工具时。 |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | 运行时加载了旧副本，因此该库在其中的设置（例如 `MainThread`）不起作用。使用 6.0.0 版本，或移除该包并重新构建。 |

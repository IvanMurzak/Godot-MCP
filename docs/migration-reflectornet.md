**English** · [中文](migration-reflectornet.zh-CN.md) · [日本語](migration-reflectornet.ja.md) · [Español](migration-reflectornet.es.md) · [فارسی](migration-reflectornet.fa.md) · [हिन्दी](migration-reflectornet.hi.md) · [العربية](migration-reflectornet.ar.md)

# From ReflectorNet

The package `com.IvanMurzak.ReflectorNet` is retired. What the addon needs of it is part of `com.IvanMurzak.McpPlugin` now, **under the same namespaces**, so `using com.IvanMurzak.ReflectorNet.Utils;` and `MainThread.Instance.Run(…)` stay as they are. The values of tools are read and shown by RQL.

## Update the project

Run `npx godot-cli@latest update ./MyGodotProject` (or `install-plugin`). It removes the package from the `.csproj`, adds `com.IvanMurzak.McpPlugin.Rql` and says what it did. A godot-cli 0.44.0 or older brings the new addon but leaves the old package in: run the command above once more. By hand ([all packages](install.md#2-add-the-nuget-packages-and-the-extension-catalog)):

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

Update the extensions: a package made before the retirement brings ReflectorNet back, and the project then has every type twice (`CS0433`). Set their `Version` to `*` or to the current one. This names what still brings it:

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

Rebuild your own libraries against the new `com.IvanMurzak.McpPlugin`. For one you cannot rebuild, add the last version of the old package, which only forwards its types:

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

## What replaces what

| Before | Now |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | An RQL adapter in an `IRqlModule`, or `[JsonConverter]` on the type ([examples](custom-tools.md#your-own-class-in-a-tool)). Most converters can go: RQL reads public members by itself. |
| `Reflector.JsonSerializer.AddConverter(…)` in an `IReflectorModule` | Still applies to prompts and resources. For tools use `[JsonConverter]` on the type, or an adapter. |
| `SerializedMember`, `SerializedMemberList` | Your own class. For any JSON: `JsonElement` or `JsonNode`. |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | Unchanged, now from `com.IvanMurzak.McpPlugin`. |

## What the messages mean

| Message | Meaning and remedy |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | The project still gets the old package: from its `.csproj`, an extension or a library. Remove or update it as above. |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` cleaned the project; nothing to do. |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | An extension is pinned to an old version: set its `Version` to `*`. |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | Your module works, but a reflection converter it registers no longer has an effect on tools. Replace it as above. |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | The module uses something that no longer exists, mostly a reflection converter. The rest of the assembly works. |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | A library was built against the old package. Its tools that do not use it work; rebuild it, or add version 6.0.0. |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | The same, when such a tool is called. |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | An old copy is loaded at run time, so what the library sets there (for example `MainThread`) has no effect. Use version 6.0.0, or remove the package and rebuild. |

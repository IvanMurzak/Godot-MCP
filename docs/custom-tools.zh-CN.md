[English](custom-tools.md) · **中文** · [日本語](custom-tools.ja.md) · [Español](custom-tools.es.md) · [فارسی](custom-tools.fa.md) · [हिन्दी](custom-tools.hi.md) · [العربية](custom-tools.ar.md)

# 自定义工具

在项目的 C# 代码中添加你自己的 MCP 工具。一个工具系列是一个标有 `[AiToolType]` 的 `partial class`；每个工具是一个标有 `[AiTool("tool-name", …)]` 的方法，方法和每个参数上都要加 `[Description]`，让 LLM 知道何时以及如何调用它。

任何 Godot API 调用（`Node`、`Resource`、`EditorInterface` 等）**必须**在主线程上运行。请用 `MainThread.Instance.Run(...)` 包裹；插件以 Godot 的主线程调度器作为 McpPlugin `MainThread` 的底层实现。

```csharp
[AiToolType]
public partial class Tool_MyFeature
{
    [AiTool("my-custom-task", Title = "Do a custom task")]
    [Description("Explain to the LLM what this does and when to call it.")]
    public string CustomTask
    (
        [Description("Explain to the LLM what this parameter is.")]
        string inputData
    )
    {
        // 不涉及 Godot API 的工作可以在这里、在后台线程上运行。

        return MainThread.Instance.Run(() =>
        {
            // 在这里、在主线程上访问 EditorInterface / Node / Resource。
            return "[Success] Operation completed.";
        });
    }
}
```

- 参数和结果都是 RQL 值：智能体会在工具描述中看到每个参数的类型，并把类写成字面量（`{position: [1, 2, 3], target: ref("Node3D#12")}`）；返回的模型以紧凑的 RQL 文本返回。返回结构化模型或 `void`，不要返回手工拼接的字符串。
- 用可空类型加默认值让参数变为可选：`string? optional = null`。
- `[AiToolType(Target = ToolTarget.Runtime)]` 使某个系列仅用于游戏，`ToolTarget.Editor` 则仅用于编辑器；默认值 `Both` 会在所有地方注册。游戏工具：[runtime.md](runtime.zh-CN.md)。
- `godot-skill-create` 系统工具会替你写出这样的文件；下次构建后即可调用。

## 在工具中使用自己的类

工具的参数和结果可以是项目中的任何 class、struct、record、枚举、列表或字典，其中可以包含 Godot 类型。无需注册：RQL 会读取公共字段和属性。以下特性（`using Rql;` 以及 `System.Text.Json` 的特性）用于进一步调整：

| 用于成员或类型 | 效果 |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | 该成员既不显示，也不能传入。 |
| `[RqlReadOnly]` | 该成员会显示，但不能传入。 |
| `[JsonPropertyName("gold")]` | 该成员也可以用这个名称传入。 |
| `[RqlKind(RqlKind.Object)]` | 同时实现 `IEnumerable` 的类按成员显示，而不是显示为列表。 |
| `[JsonConverter(typeof(…))]` | 由你的转换器读写该值（见下文）。 |

```csharp
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using com.IvanMurzak.McpPlugin;
using Godot;
using Rql;

public enum QuestStage { Open, Active, Done }

public class Quest
{
    public string Title = "";
    public QuestStage Stage;
    public Vector3 Goal;
    public Color? Marker;
    public Loot Loot = new();
    [JsonPropertyName("gold")] public int RewardInGold;
    [RqlReadOnly] public int Attempts = 3;
    [RqlIgnore] public string SaveKey = "quest-1";
}

// It is a list of its items, but it has an owner too: RQL shows its members.
[RqlKind(RqlKind.Object)]
public class Loot : IEnumerable<string>
{
    public string Owner = "";
    public List<string> Items = new();
    public IEnumerator<string> GetEnumerator() => Items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => Items.GetEnumerator();
}

[AiToolType]
public partial class Tool_Quests
{
    [AiTool("quest-echo", Title = "Echo a quest")]
    [Description("Returns the quest it got.")]
    public Quest Echo([Description("the quest")] Quest quest, Vector3? moveGoalBy = null)
    {
        if (moveGoalBy is { } offset) quest.Goal += offset;
        return quest;
    }
}
```

代理看到和发送的内容（`> tool` 是工具描述中的类型，`> tool {…}` 是一次调用，其后的行是回答）：

```text
> quest-echo
Quest {Title string, Stage Open|Active|Done, Goal Vector3, Marker Color, Loot Loot, RewardInGold int}
Vector3 — Vector3: write as [x, y, z] or "(x, y, z)" in quotes or {x: 1, y: 2, z: 3}
Color — Color: write as [r, g, b] or [r, g, b, a] with 0..1 components, "#RRGGBB", or "(r, g, b, a)" in quotes
Loot {Owner string, Items [string]}
> quest-echo {"quest": {"Title": "Find the key", "Stage": "Active", "Goal": [1, 2, 3], "gold": 50, "Loot": {"Owner": "chest", "Items": ["key"]}}}
{Title:"Find the key",Stage:Active,Goal:"(1, 2, 3)",Marker:null,Loot:{Owner:chest,Items:[key]},RewardInGold:50,Attempts:3}
> quest-echo {"quest": "{Title: 'Find the key', Marker: '#ff8800'}", "moveGoalBy": [0, 1, 0]}
{Title:"Find the key",Stage:Open,Goal:"(0, 1, 0)",Marker:"(1, 0.533333, 0, 1)",Loot:{Owner:"",Items:[]},RewardInGold:0,Attempts:3}
> quest-echo {"quest": {"Titel": "Find the key"}}
Parameter validation failed for tool 'Echo a quest': 'quest': no member 'Titel' on Quest. Expected Quest {Title string, Stage Open|Active|Done, Goal Vector3, Marker Color, Loot Loot, RewardInGold int}
> quest-echo {"quest": {"Attempts": 5}}
Parameter validation failed for tool 'Echo a quest': 'quest': member 'Attempts' of Quest is read-only. Expected Quest {Title string, Stage Open|Active|Done, Goal Vector3, Marker Color, Loot Loot, RewardInGold int}
> quest-echo {"quest": {"Stage": "Lost"}}
Parameter validation failed for tool 'Echo a quest': 'quest': 'Stage': expected one of Open, Active, Done. Expected Quest {Title string, Stage Open|Active|Done, Goal Vector3, Marker Color, Loot Loot, RewardInGold int}
```

### JSON 转换器

类型（或成员、枚举）上的 `[JsonConverter]` 决定该值在任何位置的文本形式。你抛出的 `JsonException` 会原样显示给代理。基类上的转换器也会写出派生类，但不会读取它们。仅通过 `Reflector.JsonSerializer.AddConverter` 注册的转换器只用于 prompt 和 resource，不用于工具。

```csharp
using System;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using com.IvanMurzak.McpPlugin;

[JsonConverter(typeof(MoneyConverter))]
public readonly record struct Money(int Amount, string Currency);

public sealed class MoneyConverter : JsonConverter<Money>
{
    public override Money Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var parts = (reader.GetString() ?? "").Split(' ');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var amount)) throw new JsonException("write money as \"5 EUR\"");
        return new Money(amount, parts[1]);
    }

    public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Amount + " " + value.Currency);
}

[AiToolType]
public partial class Tool_Money
{
    [AiTool("money-double", Title = "Double money")]
    [Description("Doubles money.")]
    public Money Double(Money money) => money with { Amount = money.Amount * 2 };
}
```

```text
> money-double
Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here)
> money-double {"money": "5 EUR"}
10 EUR
> money-double {"money": "five"}
Parameter validation failed for tool 'Double money': 'money': MoneyConverter (JSON converter of Money) does not read it: write money as "5 EUR". Expected Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here)
```

### RQL 适配器

如果类型无法加特性，或者它的值需要查找，请编写 `RqlTypeAdapter`，并在公共的 `IRqlModule` 中添加。适配器优先于 `[JsonConverter]`。

```csharp
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using com.IvanMurzak.McpPlugin;
using Rql.Execution;

// A cell of a board game, shown and written as "B7".
public readonly struct Cell
{
    public readonly int Column, Row;
    public Cell(int column, int row) { Column = column; Row = row; }
}

public sealed class CellAdapter : RqlTypeAdapter<Cell>
{
    // What the agent reads about the type.
    public override string Description => "a board cell as text, column A-H and row 1-8, e.g. \"B7\"";

    // What the agent sees.
    protected override JsonNode? Encode(Cell cell, EncodeContext context) => JsonValue.Create($"{(char)('A' + cell.Column)}{cell.Row + 1}");

    // What the agent writes.
    public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
    {
        (result, reason) = (null, null);
        if (value is not string text) return AdapterOutcome.NotHandled;
        if (text.Length == 2 && text[0] is >= 'A' and <= 'H' && text[1] is >= '1' and <= '8')
        {
            result = new Cell(text[0] - 'A', text[1] - '1');
            return AdapterOutcome.Ok;
        }
        reason = $"'{text}' is no cell of the board (A1 to H8)";
        return AdapterOutcome.Failed;
    }
}

// Found by itself, in the editor and in the game, because it is public.
public sealed class BoardModule : IRqlModule
{
    public int Order => 100;
    public void Configure(RqlModuleContext context) => context.AddAdapter(new CellAdapter());
}

[AiToolType]
public partial class Tool_Board
{
    [AiTool("board-mirror", Title = "Mirror a cell")]
    [Description("The cell on the other side of the board.")]
    public Cell[] Mirror(Cell[] cells) => Array.ConvertAll(cells, cell => new Cell(7 - cell.Column, 7 - cell.Row));
}
```

```text
> board-mirror
Cell — a board cell as text, column A-H and row 1-8, e.g. "B7"
> board-mirror {"cells": ["B7", "A1"]}
2 results
G2
H8
> board-mirror {"cells": ["J9"]}
Parameter validation failed for tool 'Mirror a cell': 'cells': [0]: 'J9' is no cell of the board (A1 to H8). Expected [Cell]
```

更多内容：[rql.md](rql.md#a-games-own-types)。替换反射转换器：[从 ReflectorNet 迁移](migration-reflectornet.zh-CN.md)。

<a id="c-assembly-reloads"></a>
## C# 程序集重载

构建出的 DLL 发生变化（`script-build`、编辑器的 Build 按钮，或在终端中运行 `dotnet build`）约半秒后，Godot 会重新加载项目的 C# 程序集。插件属于该程序集，因此会被卸载、重建，并在几秒内重新连接。此时仍在运行的工具调用会阻塞卸载，所以插件会在重载前后对调用进行管控：

- 新 DLL 写入磁盘后，新的调用会被拒绝并返回可重试的错误（"Godot is about to reload the project's C# assembly … Retry in a few seconds"）；已在运行的调用会先完成（Godot 最多等待 10 秒）；
- 卸载开始时，插件停止接收调用，并丢弃仍在排队的主线程任务；服务器会将这类调用报告为随连接丢失，同样请重试；
- 重载完成后插件会自动重新连接，`script-build` 返回其结果。

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## 已知问题：.NET 10 上重载后崩溃或卡死

在 .NET 10 上，编辑器可能在 C# 程序集重载后不久崩溃或卡死。这是一个 .NET 运行时 bug，[dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441)，已在运行时的主分支中修复（[#134983](https://github.com/dotnet/runtime/pull/134983)）；.NET 10 的服务更新修复是 [#136481](https://github.com/dotnet/runtime/pull/136481)。

在你的运行时包含该修复之前，请为编辑器进程设置此变量：

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

由 `godot-cli` 启动的编辑器（`open`、`open --headless`、`exec`）会自动获得该变量。如果你自己启动 Godot，请在系统范围内设置它（Windows：`setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`；macOS / Linux：在启动 Godot 的 shell 或启动器中 export 它）并重启编辑器。一旦你的 .NET 10 运行时包含该修复，就移除它。

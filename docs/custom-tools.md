**English** · [中文](custom-tools.zh-CN.md) · [日本語](custom-tools.ja.md) · [Español](custom-tools.es.md) · [فارسی](custom-tools.fa.md) · [हिन्दी](custom-tools.hi.md) · [العربية](custom-tools.ar.md)

# Custom tools

Add your own MCP tools in the project's C# code. A tool family is a `partial class` marked `[AiToolType]`; each tool is a method marked `[AiTool("tool-name", …)]`, with a `[Description]` on the method and on each parameter so the LLM knows when and how to call it.

Any Godot API call (`Node`, `Resource`, `EditorInterface`, …) **must** run on the main thread. Wrap it in `MainThread.Instance.Run(...)`; the plugin backs McpPlugin's `MainThread` with Godot's main-thread dispatcher.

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
        // Work that does not touch the Godot API can run here, on a background thread.

        return MainThread.Instance.Run(() =>
        {
            // Touch EditorInterface / Node / Resource here, on the main thread.
            return "[Success] Operation completed.";
        });
    }
}
```

- Parameters and results are RQL values: the agent sees each parameter's type in the tool description and writes a class as a literal (`{position: [1, 2, 3], target: ref("Node3D#12")}`); a returned model comes back as compact RQL text. Return a structured model or `void`, not hand-formatted strings.
- Make a parameter optional with a nullable type and a default: `string? optional = null`.
- `[AiToolType(Target = ToolTarget.Runtime)]` makes a family game-only, `ToolTarget.Editor` editor-only; the default, `Both`, registers it everywhere. Game tools: [runtime.md](runtime.md).
- The `godot-skill-create` system tool writes such a file for you; it becomes callable after the next build.

## Your own class in a tool

A tool's parameters and results can be any class, struct, record, enum, list or dictionary of your project, with Godot types in them. Nothing has to be registered: RQL reads the public fields and properties. Attributes (`using Rql;`, and those of `System.Text.Json`) refine that:

| On a member or a type | Effect |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | The member is neither shown nor taken. |
| `[RqlReadOnly]` | The member is shown, but cannot be given. |
| `[JsonPropertyName("gold")]` | The member can also be given under this name. |
| `[RqlKind(RqlKind.Object)]` | A class that is also an `IEnumerable` is shown by its members instead of as a list. |
| `[JsonConverter(typeof(…))]` | Your converter reads and writes the value (below). |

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

What the agent sees and sends (`> tool` is the type in the tool's description, `> tool {…}` a call; the lines after it are the answer):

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

### A JSON converter

A `[JsonConverter]` on your type (or on a member or an enum) decides its text form, wherever the value occurs. A `JsonException` you throw is what the agent reads. A converter on a base class also writes derived classes, but does not read them. A converter only registered with `Reflector.JsonSerializer.AddConverter` applies to prompts and resources, not to tools.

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

### An RQL adapter

For a type you cannot annotate, or one whose values need a lookup, write an `RqlTypeAdapter` and add it in a public `IRqlModule`. An adapter wins over a `[JsonConverter]`.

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

More: [rql.md](rql.md#a-games-own-types). Replacing a reflection converter: [From ReflectorNet](migration-reflectornet.md).

## C# assembly reloads

Godot reloads the project's C# assembly about half a second after the built DLL changes (`script-build`, the editor's Build button, or `dotnet build` in a terminal). The plugin is part of that assembly, so it is unloaded, rebuilt and reconnects within a few seconds. A tool call still running then would block the unload, so the plugin gates calls around a reload:

- once the new DLL is on disk, new calls are refused with a retryable error ("Godot is about to reload the project's C# assembly … Retry in a few seconds"); calls already running finish first (Godot waits up to 10 s);
- when the unload starts, the plugin stops taking calls and drops main-thread work still queued for a call; the server reports such a call as lost with the connection, so retry it too;
- after the reload the plugin reconnects by itself, and `script-build` delivers its result.

## Known issue: crash or hang after a reload on .NET 10

On .NET 10 the editor can crash or hang shortly after a C# assembly reload. This is a .NET runtime bug, [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441), fixed on the runtime's main branch ([#134983](https://github.com/dotnet/runtime/pull/134983)); the .NET 10 servicing fix is [#136481](https://github.com/dotnet/runtime/pull/136481).

Until your runtime has the fix, set this variable for the editor process:

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

Editors started by `godot-cli` (`open`, `open --headless`, `exec`) get it automatically. If you start Godot yourself, set it system-wide (Windows: `setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`; macOS / Linux: export it in the shell or launcher that starts Godot) and restart the editor. Remove it once your .NET 10 runtime includes the fix.

[English](custom-tools.md) · [中文](custom-tools.zh-CN.md) · [日本語](custom-tools.ja.md) · [Español](custom-tools.es.md) · [فارسی](custom-tools.fa.md) · **हिन्दी** · [العربية](custom-tools.ar.md)

# Custom tools

प्रोजेक्ट के C# code में अपने MCP tools जोड़ें। Tool family एक `partial class` है जिस पर `[AiToolType]` लगा होता है; हर tool एक method है जिस पर `[AiTool("tool-name", …)]` लगा होता है, और method पर तथा हर parameter पर एक `[Description]` होता है ताकि LLM जाने कि इसे कब और कैसे call करना है।

कोई भी Godot API call (`Node`, `Resource`, `EditorInterface`, …) main thread पर ही चलनी **चाहिए**। उसे `MainThread.Instance.Run(...)` में wrap करें; plugin McpPlugin के `MainThread` को Godot के main-thread dispatcher से चलाता है।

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
        // जो काम Godot API को नहीं छूता, वह यहाँ background thread पर चल सकता है।

        return MainThread.Instance.Run(() =>
        {
            // EditorInterface / Node / Resource को यहाँ, main thread पर छुएँ।
            return "[Success] Operation completed.";
        });
    }
}
```

- Parameters और results RQL values हैं: agent tool description में हर parameter का type देखता है और class को literal के रूप में लिखता है (`{position: [1, 2, 3], target: ref("Node3D#12")}`); लौटाया गया model compact RQL text के रूप में वापस आता है। हाथ से format की गई strings नहीं, बल्कि एक structured model या `void` लौटाएँ।
- Parameter को nullable type और default से वैकल्पिक बनाएँ: `string? optional = null`।
- `[AiToolType(Target = ToolTarget.Runtime)]` किसी family को सिर्फ़ game के लिए बनाता है, `ToolTarget.Editor` सिर्फ़ editor के लिए; default, `Both`, उसे हर जगह register करता है। Game tools: [runtime.md](runtime.hi.md)।
- `godot-skill-create` system tool आपके लिए ऐसी file लिखता है; अगले build के बाद यह callable हो जाती है।

<a id="c-assembly-reloads"></a>
## टूल में आपकी अपनी class

किसी tool के parameters और results आपके project की कोई भी class, struct, record, enum, list या dictionary हो सकते हैं, जिनमें Godot types भी हों। कुछ register नहीं करना पड़ता: RQL public fields और properties पढ़ता है। ये attributes (`using Rql;` और `System.Text.Json` के) इसे बदलते हैं:

| member या type पर | असर |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | member न दिखता है, न लिया जाता है। |
| `[RqlReadOnly]` | member दिखता है, पर दिया नहीं जा सकता। |
| `[JsonPropertyName("gold")]` | member इस नाम से भी दिया जा सकता है। |
| `[RqlKind(RqlKind.Object)]` | जो class `IEnumerable` भी है, वह list के बजाय अपने members से दिखती है। |
| `[JsonConverter(typeof(…))]` | आपका converter value को पढ़ता और लिखता है (नीचे देखें)। |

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

agent क्या देखता और भेजता है (`> tool` tool के description में type है, `> tool {…}` एक call है; उसके बाद की पंक्तियाँ जवाब हैं):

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

### JSON converter

आपके type (या किसी member या enum) पर `[JsonConverter]` तय करता है कि value जहाँ भी आए, उसका text रूप क्या होगा। आपका `JsonException` agent को दिखता है। base class का converter derived classes को भी लिखता है, पर उन्हें पढ़ता नहीं। केवल `Reflector.JsonSerializer.AddConverter` से register किया गया converter prompts और resources पर लागू होता है, tools पर नहीं।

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

### RQL adapter

जिस type पर attribute नहीं लगा सकते, या जिसकी values को खोजना पड़ता है, उसके लिए `RqlTypeAdapter` लिखें और उसे किसी public `IRqlModule` में जोड़ें। adapter को `[JsonConverter]` पर प्राथमिकता मिलती है।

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

और: [rql.md](rql.md#a-games-own-types)। reflection converter को बदलना: [ReflectorNet से migration](migration-reflectornet.hi.md)।

## C# assembly reloads

Built DLL बदलने के लगभग आधे सेकंड बाद Godot प्रोजेक्ट की C# assembly reload करता है (`script-build`, editor का Build button, या terminal में `dotnet build`)। Plugin उसी assembly का हिस्सा है, इसलिए वह unload होता है, फिर से बनता है और कुछ सेकंड में फिर से connect हो जाता है। उस समय चल रही tool call unload को रोक देती, इसलिए plugin reload के आसपास calls को gate करता है:

- नई DLL disk पर आते ही नई calls retryable error के साथ नामंज़ूर होती हैं ("Godot is about to reload the project's C# assembly … Retry in a few seconds"); पहले से चल रही calls पहले पूरी होती हैं (Godot 10 s तक इंतज़ार करता है);
- unload शुरू होने पर plugin calls लेना बंद कर देता है और किसी call के लिए अब भी queue में पड़ा main-thread काम छोड़ देता है; server ऐसी call को connection के साथ खोई हुई रिपोर्ट करता है, इसलिए उसे भी retry करें;
- reload के बाद plugin अपने आप फिर से connect होता है, और `script-build` अपना result देता है।

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## Known issue: .NET 10 पर reload के बाद crash या hang

.NET 10 पर C# assembly reload के कुछ देर बाद editor crash या hang हो सकता है। यह .NET runtime का bug है, [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441), जो runtime की main branch पर fix हो चुका है ([#134983](https://github.com/dotnet/runtime/pull/134983)); .NET 10 का servicing fix [#136481](https://github.com/dotnet/runtime/pull/136481) है।

जब तक आपके runtime में fix नहीं आता, editor process के लिए यह variable सेट करें:

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

`godot-cli` द्वारा शुरू किए editors (`open`, `open --headless`, `exec`) को यह अपने आप मिलता है। अगर आप Godot खुद शुरू करते हैं, तो इसे system-wide सेट करें (Windows: `setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`; macOS / Linux: Godot शुरू करने वाले shell या launcher में export करें) और editor restart करें। आपके .NET 10 runtime में fix आ जाने पर इसे हटा दें।

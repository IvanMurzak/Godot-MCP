[English](custom-tools.md) · [中文](custom-tools.zh-CN.md) · [日本語](custom-tools.ja.md) · [Español](custom-tools.es.md) · [فارسی](custom-tools.fa.md) · [हिन्दी](custom-tools.hi.md) · **العربية**

<div dir="rtl">

# الأدوات المخصّصة

أضِف أدوات MCP خاصة بك في كود C# للمشروع. عائلة الأدوات هي `partial class` معلَّمة بـ `[AiToolType]`؛ وكل أداة دالة معلَّمة بـ `[AiTool("tool-name", …)]`، مع `[Description]` على الدالة وعلى كل معامل حتى يعرف النموذج اللغوي متى يستدعيها وكيف.

أي استدعاء لواجهة Godot البرمجية (`Node` و`Resource` و`EditorInterface` وغيرها) **يجب** أن يجري على الخيط الرئيسي. غلّفه في `MainThread.Instance.Run(...)`؛ إذ يربط المكوّن الإضافي `MainThread` الخاص بـ McpPlugin بموزّع الخيط الرئيسي في Godot.

</div>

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

<div dir="rtl">

- المعاملات والنتائج قيم RQL: يرى الوكيل نوع كل معامل في وصف الأداة ويكتب الصنف كقيمة حرفية (`{position: [1, 2, 3], target: ref("Node3D#12")}`)؛ ويعود النموذج المُعاد نصَّ RQL مضغوطًا. أعِد نموذجًا منظّمًا أو `void`، لا سلاسل نصية منسّقة يدويًا.
- اجعل المعامل اختياريًا بنوع يقبل null وقيمة افتراضية: `string? optional = null`.
- يجعل `[AiToolType(Target = ToolTarget.Runtime)]` العائلةَ خاصة باللعبة، و`ToolTarget.Editor` خاصة بالمحرر؛ أما الافتراضي `Both` فيسجّلها في كل مكان. أدوات اللعبة: [runtime.ar.md](runtime.ar.md).
- تكتب أداة النظام `godot-skill-create` مثل هذا الملف نيابةً عنك؛ ويصبح قابلًا للاستدعاء بعد البناء التالي.

<a id="c-assembly-reloads"></a>
## صنفك الخاص في أداة

يمكن أن تكون معاملات الأداة ونتائجها أي class أو struct أو record أو enum أو قائمة أو قاموس في مشروعك، وأن تحوي أنواع Godot. لا حاجة إلى تسجيل أي شيء: يقرأ RQL الحقول والخصائص العامة. وتضبط هذه السمات ذلك (`using Rql;` وسمات `System.Text.Json`):

| على عضو أو نوع | الأثر |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | لا يُعرض العضو ولا يُقبل. |
| `[RqlReadOnly]` | يُعرض العضو، لكن لا يمكن إعطاؤه. |
| `[JsonPropertyName("gold")]` | يمكن إعطاء العضو بهذا الاسم أيضًا. |
| `[RqlKind(RqlKind.Object)]` | الصنف الذي هو أيضًا `IEnumerable` يُعرض بأعضائه لا كقائمة. |
| `[JsonConverter(typeof(…))]` | يقرأ محوّلك القيمة ويكتبها (أدناه). |

</div>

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

<div dir="rtl">

ما يراه الوكيل وما يرسله (`> tool` هو النوع في وصف الأداة، و`> tool {…}` استدعاء؛ والأسطر التالية هي الجواب):

</div>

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

<div dir="rtl">

### محوّل JSON

تحدّد `[JsonConverter]` على نوعك (أو على عضو أو enum) شكله النصي أينما وردت القيمة. ويقرأ الوكيل نص `JsonException` الذي ترميه. محوّل الصنف الأساس يكتب الأصناف المشتقة أيضًا لكنه لا يقرؤها. والمحوّل المسجَّل عبر `Reflector.JsonSerializer.AddConverter` فقط ينطبق على prompts وresources لا على الأدوات.

</div>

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

<div dir="rtl">

</div>

```text
> money-double
Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here)
> money-double {"money": "5 EUR"}
10 EUR
> money-double {"money": "five"}
Parameter validation failed for tool 'Double money': 'money': MoneyConverter (JSON converter of Money) does not read it: write money as "5 EUR". Expected Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here)
```

<div dir="rtl">

### مُكيّف RQL

لنوع لا يمكنك وضع سمات عليه، أو تحتاج قيمه إلى بحث، اكتب `RqlTypeAdapter` وأضفه في `IRqlModule` عام. للمُكيّف أولوية على `[JsonConverter]`.

</div>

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

<div dir="rtl">

</div>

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

<div dir="rtl">

المزيد: [rql.md](rql.md#a-games-own-types). لاستبدال محوّل انعكاس: [الانتقال من ReflectorNet](migration-reflectornet.ar.md).

## إعادة تحميل تجميعة C#

يعيد Godot تحميل تجميعة C# للمشروع بعد نحو نصف ثانية من تغيّر ملف DLL المبني (`script-build`، أو زر Build في المحرر، أو `dotnet build` في الطرفية). المكوّن الإضافي جزء من تلك التجميعة، لذا يُفرَّغ ويُعاد بناؤه ويعيد الاتصال خلال ثوانٍ قليلة. أي استدعاء أداة لا يزال قيد التشغيل حينها سيمنع التفريغ، لذا يضبط المكوّن الإضافي الاستدعاءات حول إعادة التحميل:

- بمجرد وجود ملف DLL الجديد على القرص، تُرفض الاستدعاءات الجديدة بخطأ قابل لإعادة المحاولة ("Godot is about to reload the project's C# assembly … Retry in a few seconds")؛ وتنتهي الاستدعاءات الجارية أولًا (ينتظر Godot حتى 10 ثوانٍ)؛
- عند بدء التفريغ يتوقف المكوّن الإضافي عن قبول الاستدعاءات ويُسقط أعمال الخيط الرئيسي التي لا تزال في الطابور لاستدعاء ما؛ ويُبلغ الخادم عن مثل هذا الاستدعاء بأنه فُقد مع الاتصال، فأعد محاولته أيضًا؛
- بعد إعادة التحميل يعيد المكوّن الإضافي الاتصال من تلقاء نفسه، ويسلّم `script-build` نتيجته.

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## مشكلة معروفة: انهيار أو تجمّد بعد إعادة التحميل على .NET 10

على .NET 10 قد ينهار المحرر أو يتجمّد بُعيد إعادة تحميل تجميعة C#. هذا خطأ في بيئة تشغيل .NET، [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441)، أُصلح في الفرع الرئيسي لبيئة التشغيل ([#134983](https://github.com/dotnet/runtime/pull/134983))؛ وإصلاح الصيانة لـ .NET 10 هو [#136481](https://github.com/dotnet/runtime/pull/136481).

إلى أن تتضمن بيئة التشغيل لديك الإصلاح، اضبط هذا المتغير لعملية المحرر:

</div>

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

<div dir="rtl">

المحررات التي يشغّلها `godot-cli` (`open` و`open --headless` و`exec`) تحصل عليه تلقائيًا. إذا شغّلت Godot بنفسك، فاضبطه على مستوى النظام (Windows: ‏`setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`؛ macOS / Linux: صدّره في الصدفة أو المشغّل الذي يبدأ Godot) وأعد تشغيل المحرر. أزِله بمجرد أن تتضمن بيئة تشغيل .NET 10 لديك الإصلاح.

</div>

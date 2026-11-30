[English](custom-tools.md) · [中文](custom-tools.zh-CN.md) · [日本語](custom-tools.ja.md) · [Español](custom-tools.es.md) · **فارسی** · [हिन्दी](custom-tools.hi.md) · [العربية](custom-tools.ar.md)

<div dir="rtl">

# ابزارهای سفارشی

ابزارهای MCP خودتان را در کد C# پروژه اضافه کنید. یک خانواده‌ی ابزار، یک `partial class` با اتریبیوت `[AiToolType]` است؛ هر ابزار متدی با اتریبیوت `[AiTool("tool-name", …)]` است، با یک `[Description]` روی متد و روی هر پارامتر تا LLM بداند کی و چگونه آن را فراخوانی کند.

هر فراخوانی API در Godot (`Node`، `Resource`، `EditorInterface`، …) **باید** روی نخ اصلی اجرا شود. آن را در `MainThread.Instance.Run(...)` بپیچید؛ پلاگین `MainThread`ِ McpPlugin را با dispatcher نخ اصلی Godot پشتیبانی می‌کند.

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

- پارامترها و نتیجه‌ها مقدارهای RQL هستند: ایجنت تایپ هر پارامتر را در توضیح ابزار می‌بیند و یک کلاس را به‌صورت literal می‌نویسد (`{position: [1, 2, 3], target: ref("Node3D#12")}`)؛ مدل برگردانده‌شده به‌صورت متن فشرده‌ی RQL برمی‌گردد. یک مدل ساختاریافته یا `void` برگردانید، نه رشته‌هایی که دستی قالب‌بندی شده‌اند.
- برای اختیاری کردن یک پارامتر از تایپ nullable و یک مقدار پیش‌فرض استفاده کنید: `string? optional = null`.
- ‏`[AiToolType(Target = ToolTarget.Runtime)]` یک خانواده را فقط مخصوص بازی می‌کند و `ToolTarget.Editor` فقط مخصوص ویرایشگر؛ پیش‌فرض، `Both`، آن را همه‌جا ثبت می‌کند. ابزارهای بازی: [runtime.fa.md](runtime.fa.md).
- ابزار سیستمی `godot-skill-create` چنین فایلی را برایتان می‌نویسد؛ پس از بیلد بعدی قابل فراخوانی می‌شود.

<a id="c-assembly-reloads"></a>
## کلاس خودتان در یک ابزار

پارامترها و نتایج یک ابزار می‌توانند هر class، struct، record، enum، لیست یا دیکشنری پروژه‌ی شما باشند و نوع‌های Godot را هم در بر بگیرند. چیزی لازم نیست ثبت شود: RQL فیلدها و ویژگی‌های public را می‌خواند. این attributeها (`using Rql;` و attributeهای `System.Text.Json`) آن را تنظیم می‌کنند:

| روی یک عضو یا نوع | اثر |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | عضو نه نمایش داده می‌شود و نه پذیرفته می‌شود. |
| `[RqlReadOnly]` | عضو نمایش داده می‌شود، اما نمی‌توان آن را داد. |
| `[JsonPropertyName("gold")]` | عضو را با این نام هم می‌توان داد. |
| `[RqlKind(RqlKind.Object)]` | کلاسی که `IEnumerable` هم هست با اعضایش نمایش داده می‌شود، نه به صورت لیست. |
| `[JsonConverter(typeof(…))]` | مبدل شما مقدار را می‌خواند و می‌نویسد (پایین‌تر). |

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

آنچه عامل می‌بیند و می‌فرستد (`> tool` نوع در توضیح ابزار است، `> tool {…}` یک فراخوانی؛ خط‌های بعدی پاسخ‌اند):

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

### مبدل JSON

یک `[JsonConverter]` روی نوع شما (یا روی یک عضو یا enum) شکل متنی مقدار را در هر جایی که بیاید تعیین می‌کند. عامل متن `JsonException` شما را می‌خواند. مبدل کلاس پایه کلاس‌های مشتق را هم می‌نویسد، اما آن‌ها را نمی‌خواند. مبدلی که فقط با `Reflector.JsonSerializer.AddConverter` ثبت شده برای promptها و resourceهاست، نه برای ابزارها.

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

### آداپتور RQL

برای نوعی که نمی‌توانید به آن attribute بدهید، یا مقدارهایش باید جست‌وجو شوند، یک `RqlTypeAdapter` بنویسید و در یک `IRqlModule` که public است اضافه کنید. آداپتور بر `[JsonConverter]` مقدم است.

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

بیشتر: [rql.md](rql.md#a-games-own-types). جایگزینی یک مبدل بازتابی: [مهاجرت از ReflectorNet](migration-reflectornet.fa.md).

## بارگذاری مجدد اسمبلی C#

‏Godot حدود نیم ثانیه پس از تغییر DLL بیلدشده (`script-build`، دکمه‌ی Build ویرایشگر، یا `dotnet build` در ترمینال) اسمبلی C# پروژه را دوباره بارگذاری می‌کند. پلاگین بخشی از همان اسمبلی است، پس ظرف چند ثانیه unload، دوباره ساخته و دوباره وصل می‌شود. فراخوانی ابزاری که در آن لحظه هنوز در حال اجراست جلوی unload را می‌گیرد، پس پلاگین فراخوانی‌ها را در اطراف بارگذاری مجدد کنترل می‌کند:

- وقتی DLL جدید روی دیسک قرار گرفت، فراخوانی‌های جدید با یک خطای قابل تکرار رد می‌شوند ("Godot is about to reload the project's C# assembly … Retry in a few seconds")؛ فراخوانی‌هایی که در حال اجرا هستند ابتدا تمام می‌شوند (Godot تا ۱۰ ثانیه صبر می‌کند)؛
- وقتی unload شروع شد، پلاگین دیگر فراخوانی نمی‌پذیرد و کارهای نخ اصلی که هنوز برای یک فراخوانی در صف هستند را دور می‌ریزد؛ سرور چنین فراخوانی‌ای را همراه با اتصال، ازدست‌رفته گزارش می‌کند، پس آن را هم دوباره امتحان کنید؛
- پس از بارگذاری مجدد، پلاگین خودش دوباره وصل می‌شود و `script-build` نتیجه‌اش را تحویل می‌دهد.

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## مشکل شناخته‌شده: کرش یا هنگ پس از بارگذاری مجدد روی .NET 10

روی .NET 10 ویرایشگر ممکن است کمی پس از بارگذاری مجدد اسمبلی C# کرش کند یا هنگ کند. این یک باگ runtimeِ .NET است، [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441)، که در شاخه‌ی main آن runtime رفع شده است ([#134983](https://github.com/dotnet/runtime/pull/134983))؛ اصلاحیه‌ی servicing برای .NET 10 ‏[#136481](https://github.com/dotnet/runtime/pull/136481) است.

تا وقتی runtime شما این اصلاحیه را ندارد، این متغیر را برای پروسه‌ی ویرایشگر تنظیم کنید:

</div>

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

<div dir="rtl">

ویرایشگرهایی که `godot-cli` اجرا می‌کند (`open`، `open --headless`، `exec`) آن را خودکار دریافت می‌کنند. اگر Godot را خودتان اجرا می‌کنید، آن را در سطح سیستم تنظیم کنید (Windows: ‏`setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`؛ macOS / Linux: آن را در shell یا لانچری که Godot را اجرا می‌کند export کنید) و ویرایشگر را دوباره اجرا کنید. وقتی runtimeِ .NET 10 شما این اصلاحیه را داشت، آن را حذف کنید.

</div>

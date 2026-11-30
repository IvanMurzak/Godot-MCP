[English](custom-tools.md) · [中文](custom-tools.zh-CN.md) · [日本語](custom-tools.ja.md) · **Español** · [فارسی](custom-tools.fa.md) · [हिन्दी](custom-tools.hi.md) · [العربية](custom-tools.ar.md)

# Herramientas propias

Añade tus propias herramientas MCP en el código C# del proyecto. Una familia de herramientas es una `partial class` marcada con `[AiToolType]`; cada herramienta es un método marcado con `[AiTool("tool-name", …)]`, con un `[Description]` en el método y en cada parámetro para que el LLM sepa cuándo y cómo llamarla.

Cualquier llamada a la API de Godot (`Node`, `Resource`, `EditorInterface`, …) **debe** ejecutarse en el hilo principal. Envuélvela en `MainThread.Instance.Run(...)`; el plugin respalda el `MainThread` de McpPlugin con el despachador del hilo principal de Godot.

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
        // El trabajo que no toca la API de Godot puede ejecutarse aquí, en un hilo en segundo plano.

        return MainThread.Instance.Run(() =>
        {
            // Usa EditorInterface / Node / Resource aquí, en el hilo principal.
            return "[Success] Operation completed.";
        });
    }
}
```

- Los parámetros y resultados son valores RQL: el agente ve el tipo de cada parámetro en la descripción de la herramienta y escribe una clase como literal (`{position: [1, 2, 3], target: ref("Node3D#12")}`); un modelo devuelto vuelve como texto RQL compacto. Devuelve un modelo estructurado o `void`, no cadenas formateadas a mano.
- Haz opcional un parámetro con un tipo anulable y un valor por defecto: `string? optional = null`.
- `[AiToolType(Target = ToolTarget.Runtime)]` hace que una familia sea solo del juego, `ToolTarget.Editor` solo del editor; el valor predeterminado, `Both`, la registra en todas partes. Herramientas del juego: [runtime.md](runtime.es.md).
- La herramienta de sistema `godot-skill-create` escribe ese archivo por ti; se puede llamar tras la siguiente compilación.

## Tu propia clase en una herramienta

Los parámetros y resultados de una herramienta pueden ser cualquier class, struct, record, enum, lista o diccionario de tu proyecto, con tipos de Godot dentro. No hay que registrar nada: RQL lee los campos y propiedades públicos. Estos atributos (`using Rql;` y los de `System.Text.Json`) lo ajustan:

| En un miembro o un tipo | Efecto |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | El miembro no se muestra ni se acepta. |
| `[RqlReadOnly]` | El miembro se muestra, pero no se puede dar. |
| `[JsonPropertyName("gold")]` | El miembro también se puede dar con este nombre. |
| `[RqlKind(RqlKind.Object)]` | Una clase que además es `IEnumerable` se muestra por sus miembros y no como lista. |
| `[JsonConverter(typeof(…))]` | Tu convertidor lee y escribe el valor (más abajo). |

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

Lo que el agente ve y envía (`> tool` es el tipo en la descripción de la herramienta, `> tool {…}` una llamada; las líneas siguientes son la respuesta):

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

### Un convertidor JSON

Un `[JsonConverter]` en tu tipo (o en un miembro o un enum) decide su forma de texto dondequiera que aparezca el valor. El agente lee el `JsonException` que lances. Un convertidor en una clase base también escribe las derivadas, pero no las lee. Un convertidor registrado solo con `Reflector.JsonSerializer.AddConverter` se aplica a prompts y resources, no a herramientas.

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

### Un adaptador RQL

Para un tipo que no puedes anotar, o cuyos valores hay que buscar, escribe un `RqlTypeAdapter` y añádelo en un `IRqlModule` público. Un adaptador tiene prioridad sobre un `[JsonConverter]`.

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

Más: [rql.md](rql.md#a-games-own-types). Para sustituir un convertidor de reflexión: [Desde ReflectorNet](migration-reflectornet.es.md).

<a id="c-assembly-reloads"></a>
## Recargas del ensamblado C#

Godot recarga el ensamblado C# del proyecto alrededor de medio segundo después de que cambie la DLL compilada (`script-build`, el botón Build del editor o `dotnet build` en una terminal). El plugin forma parte de ese ensamblado, así que se descarga, se recompila y se reconecta en pocos segundos. Una llamada a herramienta que siga en curso en ese momento bloquearía la descarga, por lo que el plugin controla las llamadas en torno a una recarga:

- en cuanto la nueva DLL está en disco, las llamadas nuevas se rechazan con un error que admite reintento ("Godot is about to reload the project's C# assembly … Retry in a few seconds"); las que ya están en curso terminan primero (Godot espera hasta 10 s);
- cuando empieza la descarga, el plugin deja de aceptar llamadas y descarta el trabajo del hilo principal que siga en cola para una llamada; el servidor informa de esa llamada como perdida junto con la conexión, así que reinténtala también;
- tras la recarga el plugin se reconecta por sí mismo y `script-build` entrega su resultado.

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## Problema conocido: cierre inesperado o bloqueo tras una recarga en .NET 10

En .NET 10 el editor puede cerrarse inesperadamente o bloquearse poco después de una recarga del ensamblado C#. Es un error del runtime de .NET, [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441), corregido en la rama principal del runtime ([#134983](https://github.com/dotnet/runtime/pull/134983)); la corrección de mantenimiento de .NET 10 es [#136481](https://github.com/dotnet/runtime/pull/136481).

Hasta que tu runtime incluya la corrección, define esta variable para el proceso del editor:

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

Los editores iniciados por `godot-cli` (`open`, `open --headless`, `exec`) la reciben automáticamente. Si inicias Godot tú mismo, defínela para todo el sistema (Windows: `setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`; macOS / Linux: expórtala en el shell o lanzador que inicia Godot) y reinicia el editor. Elimínala cuando tu runtime de .NET 10 incluya la corrección.

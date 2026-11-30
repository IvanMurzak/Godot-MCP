[English](custom-tools.md) · [中文](custom-tools.zh-CN.md) · **日本語** · [Español](custom-tools.es.md) · [فارسی](custom-tools.fa.md) · [हिन्दी](custom-tools.hi.md) · [العربية](custom-tools.ar.md)

# 独自ツール

プロジェクトの C# コードに独自の MCP ツールを追加できます。ツールファミリーは `[AiToolType]` を付けた `partial class` で、各ツールは `[AiTool("tool-name", …)]` を付けたメソッドです。LLM がいつどのように呼び出すべきかわかるよう、メソッドと各パラメーターに `[Description]` を付けます。

Godot API の呼び出し(`Node`、`Resource`、`EditorInterface` など)は、**必ず**メインスレッドで実行してください。`MainThread.Instance.Run(...)` で囲みます。プラグインは McpPlugin の `MainThread` を Godot のメインスレッドディスパッチャーで実装しています。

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
        // Godot API に触れない処理は、ここのバックグラウンドスレッドで実行できる。

        return MainThread.Instance.Run(() =>
        {
            // EditorInterface / Node / Resource にはここ、メインスレッドで触れる。
            return "[Success] Operation completed.";
        });
    }
}
```

- パラメーターと結果は RQL 値です: エージェントはツールの説明で各パラメーターの型を確認し、クラスをリテラルとして書きます(`{position: [1, 2, 3], target: ref("Node3D#12")}`)。返されたモデルはコンパクトな RQL テキストで返ります。手作業で整形した文字列ではなく、構造化されたモデルまたは `void` を返してください。
- パラメーターを省略可能にするには、null 許容型と既定値を使います: `string? optional = null`。
- `[AiToolType(Target = ToolTarget.Runtime)]` はファミリーをゲーム専用に、`ToolTarget.Editor` はエディター専用にします。既定の `Both` はどこにでも登録します。ゲーム用ツール: [runtime.md](runtime.ja.md)。
- `godot-skill-create` システムツールがこのようなファイルを書いてくれます。次のビルド後に呼び出せるようになります。

<a id="c-assembly-reloads"></a>
## ツールで独自のクラスを使う

ツールの引数と結果には、プロジェクトの任意の class、struct、record、enum、リスト、辞書を使えます。Godot の型を含んでいてもかまいません。登録は不要で、RQL が public なフィールドとプロパティを読みます。次の属性（`using Rql;` と `System.Text.Json` の属性）で調整できます。

| メンバーまたは型に付ける属性 | 効果 |
| --- | --- |
| `[RqlIgnore]`, `[JsonIgnore]` | メンバーは表示されず、渡すこともできません。 |
| `[RqlReadOnly]` | メンバーは表示されますが、渡すことはできません。 |
| `[JsonPropertyName("gold")]` | この名前でもメンバーを渡せます。 |
| `[RqlKind(RqlKind.Object)]` | `IEnumerable` でもあるクラスを、リストではなくメンバーで表示します。 |
| `[JsonConverter(typeof(…))]` | 自作のコンバーターが値を読み書きします（下記）。 |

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

エージェントが見る内容と送る内容（`> tool` はツールの説明にある型、`> tool {…}` は呼び出し、続く行が応答）：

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

### JSON コンバーター

型（またはメンバー、enum）に付けた `[JsonConverter]` が、値がどこに現れてもそのテキスト形式を決めます。投げた `JsonException` の文はエージェントに表示されます。基底クラスのコンバーターは派生クラスも書き出しますが、読み取りはしません。`Reflector.JsonSerializer.AddConverter` で登録しただけのコンバーターは prompt と resource に適用され、ツールには適用されません。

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

### RQL アダプター

属性を付けられない型や、値の検索が必要な型には、`RqlTypeAdapter` を書き、public な `IRqlModule` で追加します。アダプターは `[JsonConverter]` より優先されます。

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

詳細：[rql.md](rql.md#a-games-own-types)。リフレクションコンバーターの置き換え：[ReflectorNet からの移行](migration-reflectornet.ja.md)。

## C# アセンブリのリロード

Godot は、ビルドされた DLL が変わってから約 0.5 秒後に、プロジェクトの C# アセンブリをリロードします(`script-build`、エディターの Build ボタン、またはターミナルでの `dotnet build`)。プラグインはそのアセンブリの一部なので、アンロードされ、再構築され、数秒以内に再接続します。その時点でまだ実行中のツール呼び出しはアンロードをブロックしてしまうため、プラグインはリロードの前後で呼び出しを制御します:

- 新しい DLL がディスクに置かれると、新しい呼び出しは再試行可能なエラーで拒否されます("Godot is about to reload the project's C# assembly … Retry in a few seconds")。すでに実行中の呼び出しは先に完了します(Godot は最大 10 秒待ちます)。
- アンロードが始まると、プラグインは呼び出しの受け付けを止め、呼び出しのためにまだキューにあるメインスレッドの処理を破棄します。サーバーはそのような呼び出しを接続とともに失われたものとして報告するので、それも再試行してください。
- リロード後、プラグインは自動的に再接続し、`script-build` が結果を返します。

<a id="known-issue-crash-or-hang-after-a-reload-on-net-10"></a>
## 既知の問題: .NET 10 でリロード後にクラッシュまたはハングする

.NET 10 では、C# アセンブリのリロード直後にエディターがクラッシュまたはハングすることがあります。これは .NET ランタイムのバグ [dotnet/runtime#135441](https://github.com/dotnet/runtime/issues/135441) で、ランタイムの main ブランチで修正済みです([#134983](https://github.com/dotnet/runtime/pull/134983))。.NET 10 のサービシング修正は [#136481](https://github.com/dotnet/runtime/pull/136481) です。

ランタイムに修正が入るまでは、エディタープロセスにこの変数を設定してください:

```
DOTNET_ThreadPool_ThreadsToKeepAlive=-1
```

`godot-cli` が起動するエディター(`open`、`open --headless`、`exec`)には自動的に設定されます。Godot を自分で起動する場合は、システム全体に設定し(Windows: `setx DOTNET_ThreadPool_ThreadsToKeepAlive -1`、macOS / Linux: Godot を起動するシェルやランチャーで export)、エディターを再起動してください。.NET 10 ランタイムに修正が含まれたら削除してください。

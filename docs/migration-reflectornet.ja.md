[English](migration-reflectornet.md) · [中文](migration-reflectornet.zh-CN.md) · **日本語** · [Español](migration-reflectornet.es.md) · [فارسی](migration-reflectornet.fa.md) · [हिन्दी](migration-reflectornet.hi.md) · [العربية](migration-reflectornet.ar.md)

# ReflectorNet からの移行

パッケージ `com.IvanMurzak.ReflectorNet` は廃止されました。アドオンに必要な部分は `com.IvanMurzak.McpPlugin` に含まれ、**名前空間は同じ**です。そのため `using com.IvanMurzak.ReflectorNet.Utils;` と `MainThread.Instance.Run(…)` はそのまま使えます。ツールの値は RQL が読み取り、表示します。

## プロジェクトを更新する

`npx godot-cli@latest update ./MyGodotProject`（または `install-plugin`）を実行します。`.csproj` からパッケージを削除し、`com.IvanMurzak.McpPlugin.Rql` を追加して、行った内容を表示します。godot-cli 0.44.0 以前は新しいアドオンを入れても旧パッケージを残すので、上のコマンドをもう一度実行してください。手動の場合（[全パッケージ](install.ja.md)）：

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

拡張機能を更新します。廃止前に作られた拡張パッケージは ReflectorNet を再び持ち込み、すべての型が二重になります（`CS0433`）。`Version` を `*` または現在のバージョンにしてください。持ち込んでいるものは次のコマンドで分かります：

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

自分のライブラリは新しい `com.IvanMurzak.McpPlugin` で再ビルドします。再ビルドできない場合は、型を転送するだけの旧パッケージの最終バージョンを追加します：

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

## 置き換え先

| 以前 | 現在 |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | `IRqlModule` の RQL アダプター、または型に付ける `[JsonConverter]`（[例](custom-tools.ja.md)）。ほとんどのコンバーターは不要です。RQL は public メンバーを自分で読みます。 |
| `IReflectorModule` 内の `Reflector.JsonSerializer.AddConverter(…)` | prompt と resource には引き続き適用されます。ツールには型の `[JsonConverter]` またはアダプターを使います。 |
| `SerializedMember`, `SerializedMemberList` | 独自のクラス。任意の JSON には `JsonElement` または `JsonNode`。 |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | 変更なし。`com.IvanMurzak.McpPlugin` から提供されます。 |

## メッセージの意味

| メッセージ | 意味と対処 |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | プロジェクトがまだ旧パッケージを取り込んでいます（`.csproj`、拡張機能、またはライブラリから）。上記のとおり削除または更新してください。 |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` がプロジェクトを整理しました。対処は不要です。 |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | 拡張機能が古いバージョンに固定されています。`Version` を `*` にしてください。 |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | モジュールは動作しますが、登録されたリフレクションコンバーターはツールに効果がありません。上記のとおり置き換えてください。 |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | モジュールが存在しなくなったもの（多くはリフレクションコンバーター）を使っています。アセンブリの残りは動作します。 |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | ライブラリが旧パッケージでビルドされています。旧パッケージを使わないツールは動作します。再ビルドするか、バージョン 6.0.0 を追加してください。 |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | 同じ原因で、そのようなツールを呼び出したときに出ます。 |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | 実行時に古いコピーが読み込まれているため、ライブラリがそこに設定したもの（`MainThread` など）は効果がありません。バージョン 6.0.0 を使うか、パッケージを削除して再ビルドしてください。 |

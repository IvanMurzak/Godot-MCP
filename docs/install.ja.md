[English](install.md) · [中文](install.zh-CN.md) · **日本語** · [Español](install.es.md) · [فارسی](install.fa.md) · [हिन्दी](install.hi.md) · [العربية](install.ar.md)

# 手動インストール

`godot-cli install-plugin ./MyGodotProject` は、このページのすべての手順を冪等なひとつのコマンドで実行します([README](README.ja.md#quick-start) を参照)。このページは、Asset Library からのインストールや、手作業で管理するプロジェクトのためのものです。

<a id="requirements"></a>
## 要件

- **Godot 4.3 以降の .NET(mono)版。** ゲームのコードは GDScript のままでかまいませんが、アドオンは C# です: プロジェクトを .NET 版のエディターで開き、C# プロジェクトファイル(`.csproj`)を用意してください。既存の GDScript プロジェクトでは **Project → Tools → C# → Create C# solution** を 1 回実行します。アドオンの csproj は下限として `Godot.NET.Sdk/4.3.0` を固定しており、CI は Godot 4.3、4.4、4.5、4.6、4.7、4.8 をテストしています。
- **.NET 10 SDK(推奨)。.NET 8 も引き続きサポートされます**。プロジェクトのターゲットは `net10.0` または `net8.0`(最小)です(.NET 9 はサポートが終了しており、テストしていません)。アドオンはソースで配布され、プロジェクトの `TargetFramework` でコンパイルされます。`godot-cli install-plugin` はそれを変更しません。CI は `net8.0` と `net10.0` をテストします。.NET 10 ランタイムがインストールされている場合は、`TargetFramework` に関係なく(Godot エディターはインストール済みの最新ランタイムで動作します)[リロードの既知の問題](custom-tools.ja.md)をお読みください。
- **Windows、macOS、Linux。** Godot-MCP は 3 つすべてで動作します。

<a id="1-add-the-addon"></a>
## 1. アドオンを追加する

いずれかを選んでください:

- **Godot Asset Library。** エディターで **AssetLib** タブを開き、**Godot-MCP** を検索して、**Download**、**Install** の順に押します。ファイルは `res://addons/godot_mcp/` に配置されます。Web ページ: [godotengine.org/asset-library/asset/5245](https://godotengine.org/asset-library/asset/5245)。
- **GitHub Release。** [最新リリース](https://github.com/IvanMurzak/Godot-MCP/releases/latest)から `godot-mcp-addon-<version>.zip` をダウンロードし、プロジェクトのルートに展開します(アーカイブにはすでに `addons/godot_mcp/` が含まれています)。
- **ソースから。** このリポジトリの `addons/godot_mcp/` を、プロジェクトの `addons/` フォルダーにコピーします。

<a id="2-add-the-nuget-packages-and-the-extension-catalog"></a>
## 2. NuGet パッケージと拡張カタログを追加する

Godot はプロジェクト内のすべての `.cs` ファイルをひとつのアセンブリにコンパイルするため、プロジェクトの `.csproj` はアドオンが使うパッケージを参照する必要があります。インストールするリリースのバージョンを正確に使ってください: `godot-cli install-plugin` が書き込んでくれます。リリースの zip では `addons/godot_mcp/nuget-deps.json` に一覧があり、各リリースタグの `Godot-MCP.csproj` にも記載されています([最新リリース](https://github.com/IvanMurzak/Godot-MCP/releases/latest)):

```xml
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.McpPlugin"     Version="<version>" />
  <PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
  <PackageReference Include="com.IvanMurzak.Rql"           Version="<version>" />
</ItemGroup>

<!-- エディターのみ: エクスポートしたゲーム(ExportDebug / ExportRelease)には Roslyn は含まれない。 -->
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.CodeExec"        Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="com.IvanMurzak.CodeExec.Roslyn" Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp"  Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
</ItemGroup>

<!-- 拡張カタログを埋め込む。埋め込まないとドックの Extensions 一覧が空になる。 -->
<ItemGroup>
  <EmbeddedResource Include="addons/godot_mcp/extensions.catalog.json" LogicalName="Godot-MCP.extensions.catalog.json" Condition="Exists('addons/godot_mcp/extensions.catalog.json')" />
</ItemGroup>
```

| パッケージ | 役割 |
| --- | --- |
| [`com.IvanMurzak.McpPlugin`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin) | MCP プラグインクライアント |
| [`com.IvanMurzak.McpPlugin.Rql`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin.Rql) | McpPlugin の RQL レイヤー: ツールのスキーマ、引数、結果 |
| [`com.IvanMurzak.Rql`](https://www.nuget.org/packages/com.IvanMurzak.Rql) | RQL、すべてのツールの値の層。エディターでもゲームでも使われる(PolyForm Shield) |
| [`com.IvanMurzak.CodeExec`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec) + [`.Roslyn`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec.Roslyn) | Code-Exec、`csharp-exec` の基盤(PolyForm Shield) |
| [`Microsoft.CodeAnalysis.CSharp`](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp) | Roslyn、`csharp-exec` が実行する C# コンパイラ |

- エディター専用の 3 つのパッケージには、エクスポートビルドから除外する `Condition` が付いているため、配布するゲームには Roslyn は含まれません([ARCHITECTURE.md](ARCHITECTURE.md#editor-only-nuget-packages-no-roslyn-in-an-exported-game))。RQL には `Condition` がありません: ゲーム内ツールも使うためです。古い `install-plugin` でセットアップしたプロジェクトでは RQL にエディター専用の `Condition` が付いています。`godot-cli install-plugin` を再実行する(これが削除します)か、その `Condition` を手作業で削除してください。
- `<EmbeddedResource>` は必須です: アドオンはカタログを自身のアセンブリから読み込み、その `LogicalName` は正確に `Godot-MCP.extensions.catalog.json` でなければなりません。
- `<PropertyGroup>` には `<EnableDynamicLoading>true</EnableDynamicLoading>` を残してください(Godot の C# テンプレートにはこれがあります)。これがないとパッケージのアセンブリがゲームのアセンブリの隣にコピーされず、エディターから起動したゲームはすべての C# スクリプトの作成に失敗します("Cannot instantiate C# script because the associated class could not be found")。

`dotnet restore` を実行してからビルドします。DLL をコピーする必要はありません: エディター実行時に、アドオンのアセンブリリゾルバーがビルドの `*.deps.json` を通じて NuGet のグローバルパッケージフォルダーから見つけます。

以前のアドオンで作成したプロジェクト：[ReflectorNet からの移行](migration-reflectornet.ja.md)。

<a id="3-enable-the-plugin"></a>
## 3. プラグインを有効化する

**Project → Project Settings → Plugins → Godot-MCP → Enable。** Output パネルに次のように表示されます:

```
[Godot-MCP] plugin loaded
```

この行もドックも表示されない場合は、`project.godot` の `[dotnet]` にある `project/assembly_name` が、`.csproj` がビルドするアセンブリの名前(`<AssemblyName>`、なければ `.csproj` を除いたファイル名)と同じか確認してください。異なると、Godot はプロジェクトの C# を一切読み込まず、メッセージも表示しません。`godot-cli check` が不一致と変更すべき行を示します。

<a id="4-connect-an-ai-agent"></a>
## 4. AI エージェントを接続する

任意の MCP クライアント(Claude Code、Claude Desktop、Cursor、Copilot 付きの VS Code、Codex、Gemini など)をインストールし、その設定を書き込みます:

```bash
godot-cli setup-mcp claude-code ./MyGodotProject   # godot-cli setup-mcp --list で全エージェント ID を表示
```

エディタードックの **Configure** ボタンも同じ設定を書き込みます。既定ではプロジェクトに固定されたクラウド URL `<host>/mcp/p/<pin>` を使うため、このフォルダーで起動したエージェントは、複数のエディターが接続していてもこのプロジェクトのエディターに届きます。素の `<host>/mcp` URL にするには `--no-pin` を渡してください。Cloud モードでは設定にこのプロジェクトのキー(`Authorization: Bearer agd_pk_…`)が含まれます。サインインしていない場合や `--oauth` を指定した場合は URL のみとなり、エージェントは自身の OAuth でサインインします。接続モードと環境変数: [connection.md](connection.ja.md)。

<a id="web-export"></a>
## Web エクスポート

Godot 4 の .NET エディター(4.3 から 4.7)は、どれも Web にエクスポートできません: いずれも "Exporting to Web is currently not supported in Godot 4 when using C#/.NET" と表示して拒否し、.NET のエクスポートテンプレートには Web テンプレートがありません。それでも、アドオンをインストールした **GDScript** のゲームは、**同じバージョンの標準(非 .NET)エディター**からなら Web にエクスポートできます。そのエディターはアドオンの C# を読み込めませんが、ゲームがそれを実行することはありません。開発は引き続き .NET エディターで行ってください。

1. どちらかのエディターで **Web プリセットを追加します**: **Project → Export… → Add… → Web**。.NET エディターでも追加はでき、拒否されるのはそのプリセットでのエクスポートだけです。任意: **Resources → Filters to exclude files** に `addons/godot_mcp/*` を追加すると、アドオンのアイコン(約 100 KB)が `.pck` に含まれなくなります。
2. [godotengine.org](https://godotengine.org/download/archive/) から、使っているバージョンの**標準エディターを入手し**(例: `Godot_v4.5.1-stable_win64.exe.zip`)、そのエクスポートテンプレートをインストールします(そのエディターの **Editor → Manage Export Templates**、またはその `.tpz`)。これは .NET テンプレートとは別のインストールです。
3. **エクスポートします。** `godot-cli export Web build/web/index.html`(最初の引数はプリセット名です)。`godot-cli` が解決したエディターが .NET ビルドの場合は、代わりに同じバージョンの標準エディターでエクスポートします: .NET エディターのフォルダーの隣、`PATH` 上、または一般的なインストールフォルダーにある、名前を変更していない公式ビルド(`Godot_v4.5.1-stable_win64[_console].exe`、`Godot_v4.5.1-stable_linux.x86_64`)です。macOS の場合や、名前を変更したバイナリの場合は `--editor-path` で指定してください(macOS では `Godot.app/Contents/MacOS/Godot`)。または標準エディターでプロジェクトを開き、**Project → Export…** で Web プリセットを選んで **Export Project** を実行します。そのエディターはプロジェクトが C# を使っていると警告し、`GodotMcpPlugin.cs` について *Unable to load addon script* と表示しますが、どちらも想定どおりです。プラグインは有効のままで、.NET エディターはこれまでどおりそれを読み込みます。

ほかの C# スクリプト(ゲームコードや別のアドオンのもの)を含むプロジェクトは、Godot 4 では Web にエクスポートできません: Web プリセットの場合、`godot-cli export` はどのエディターを使っていてもそのメッセージで停止します。

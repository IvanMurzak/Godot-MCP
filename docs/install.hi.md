[English](install.md) · [中文](install.zh-CN.md) · [日本語](install.ja.md) · [Español](install.es.md) · [فارسی](install.fa.md) · **हिन्दी** · [العربية](install.ar.md)

# मैन्युअल installation

`godot-cli install-plugin ./MyGodotProject` इस पेज का हर step एक idempotent command में कर देता है ([README](README.hi.md#quick-start) देखें)। Asset Library से install या हाथ से संभाले जाने वाले प्रोजेक्ट के लिए यह पेज इस्तेमाल करें।

<a id="requirements"></a>
## ज़रूरतें

- **Godot 4.3 या नया, .NET (mono) edition।** आपका game code GDScript में ही रह सकता है, लेकिन addon C# में है: प्रोजेक्ट को editor के .NET build में खोलें, और उसे एक C# project file (`.csproj`) दें। मौजूदा GDScript प्रोजेक्ट के लिए एक बार **Project → Tools → C# → Create C# solution** इस्तेमाल करें। Addon की csproj न्यूनतम सीमा के रूप में `Godot.NET.Sdk/4.3.0` pin करती है; CI Godot 4.3, 4.4, 4.5, 4.6, 4.7 और 4.8 पर test करता है।
- **.NET 10 SDK (recommended); .NET 8 भी supported है**। Project `net10.0` या `net8.0` (न्यूनतम) को target कर सकता है (.NET 9 का support खत्म हो चुका है और यह test नहीं होता): addon source के रूप में आता है और आपके project के `TargetFramework` से compile होता है, जिसे `godot-cli install-plugin` कभी नहीं बदलता। CI `net8.0` और `net10.0` को test करता है। अगर .NET 10 runtime install है, तो आपका `TargetFramework` कुछ भी हो (Godot editor सबसे नए installed runtime पर चलता है), [reload की known issue](custom-tools.hi.md) पढ़ें।
- **Windows, macOS या Linux।** Godot-MCP तीनों पर काम करता है।

<a id="1-add-the-addon"></a>
## 1. Addon जोड़ें

कोई एक चुनें:

- **Godot Asset Library।** Editor में **AssetLib** tab खोलें, **Godot-MCP** खोजें, फिर **Download** और **Install** करें। Files `res://addons/godot_mcp/` में आती हैं। Web पेज: [godotengine.org/asset-library/asset/5245](https://godotengine.org/asset-library/asset/5245)।
- **GitHub Release।** [Latest release](https://github.com/IvanMurzak/Godot-MCP/releases/latest) से `godot-mcp-addon-<version>.zip` download करें और उसे प्रोजेक्ट root में extract करें (archive में पहले से `addons/godot_mcp/` है)।
- **Source से।** इस repository से `addons/godot_mcp/` को प्रोजेक्ट के `addons/` फ़ोल्डर में copy करें।

<a id="2-add-the-nuget-packages-and-the-extension-catalog"></a>
## 2. NuGet packages और extension catalog जोड़ें

Godot प्रोजेक्ट की हर `.cs` file को एक assembly में compile करता है, इसलिए प्रोजेक्ट की `.csproj` को उन packages का reference देना होगा जो addon इस्तेमाल करता है। ठीक उसी release के versions इस्तेमाल करें जिसे आप install कर रहे हैं: `godot-cli install-plugin` इन्हें आपके लिए लिखता है, release zip इन्हें `addons/godot_mcp/nuget-deps.json` में सूचीबद्ध करता है, और हर release tag की `Godot-MCP.csproj` में ये होते हैं ([latest release](https://github.com/IvanMurzak/Godot-MCP/releases/latest)):

```xml
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.McpPlugin"     Version="<version>" />
  <PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
  <PackageReference Include="com.IvanMurzak.Rql"           Version="<version>" />
</ItemGroup>

<!-- सिर्फ़ editor: export किए गए games (ExportDebug / ExportRelease) में Roslyn नहीं जाता। -->
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.CodeExec"        Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="com.IvanMurzak.CodeExec.Roslyn" Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp"  Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
</ItemGroup>

<!-- Extension catalog embed करें, वरना dock की Extensions सूची खाली रहेगी। -->
<ItemGroup>
  <EmbeddedResource Include="addons/godot_mcp/extensions.catalog.json" LogicalName="Godot-MCP.extensions.catalog.json" Condition="Exists('addons/godot_mcp/extensions.catalog.json')" />
</ItemGroup>
```

| Package | भूमिका |
| --- | --- |
| [`com.IvanMurzak.McpPlugin`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin) | MCP plugin client |
| [`com.IvanMurzak.McpPlugin.Rql`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin.Rql) | McpPlugin की RQL परत: tools के schema, arguments और results |
| [`com.IvanMurzak.Rql`](https://www.nuget.org/packages/com.IvanMurzak.Rql) | RQL, हर tool की value layer, editor में भी और game में भी (PolyForm Shield) |
| [`com.IvanMurzak.CodeExec`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec) + [`.Roslyn`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec.Roslyn) | Code-Exec, `csharp-exec` के पीछे (PolyForm Shield) |
| [`Microsoft.CodeAnalysis.CSharp`](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp) | Roslyn, वह C# compiler जिसे `csharp-exec` चलाता है |

- तीनों editor-only packages में एक `Condition` है जो उन्हें export builds से बाहर रखती है, इसलिए shipped game में Roslyn नहीं होता ([ARCHITECTURE.md](ARCHITECTURE.md#editor-only-nuget-packages-no-roslyn-in-an-exported-game))। RQL में कोई `Condition` नहीं है: in-game tools भी उसे इस्तेमाल करते हैं। किसी पुराने `install-plugin` से set up किए गए प्रोजेक्ट में RQL पर editor-only `Condition` लगी होती है; `godot-cli install-plugin` फिर से चलाएँ (वह उसे हटा देता है) या `Condition` को हाथ से हटा दें।
- `<EmbeddedResource>` ज़रूरी है: addon catalog को अपनी assembly से पढ़ता है, और उसका `LogicalName` ठीक `Godot-MCP.extensions.catalog.json` होना चाहिए।
- `<PropertyGroup>` में `<EnableDynamicLoading>true</EnableDynamicLoading>` रहने दें (Godot के C# template में यह होता है)। इसके बिना package assemblies game assembly के पास copy नहीं होतीं, और editor से शुरू किया game कोई भी C# script नहीं बना पाता ("Cannot instantiate C# script because the associated class could not be found")।

`dotnet restore` चलाएँ, फिर build करें। कोई DLL copy करने की ज़रूरत नहीं: editor runtime पर addon का assembly resolver उन्हें build की `*.deps.json` के ज़रिए NuGet global-packages फ़ोल्डर में ढूँढ लेता है।

पुराने addon से बना project: [ReflectorNet से migration](migration-reflectornet.hi.md)।

<a id="3-enable-the-plugin"></a>
## 3. Plugin enable करें

**Project → Project Settings → Plugins → Godot-MCP → Enable।** Output panel में यह print होता है:

```
[Godot-MCP] plugin loaded
```

न यह line दिखती है, न dock? जाँचें कि `project.godot` में `[dotnet]` के नीचे `project/assembly_name` उसी assembly का नाम है जो आपका `.csproj` build करता है: उसका `<AssemblyName>`, या वह न हो तो `.csproj` के बिना फ़ाइल का नाम। दोनों अलग हों तो Godot प्रोजेक्ट का कोई भी C# load नहीं करता और कोई message नहीं दिखाता; `godot-cli check` यह अंतर और बदलने वाली line बताता है।

<a id="4-connect-an-ai-agent"></a>
## 4. AI एजेंट connect करें

कोई भी MCP client install करें (Claude Code, Claude Desktop, Cursor, Copilot के साथ VS Code, Codex, Gemini, …), फिर उसका config लिखें:

```bash
godot-cli setup-mcp claude-code ./MyGodotProject   # godot-cli setup-mcp --list हर agent id दिखाता है
```

Editor dock का **Configure** button वही config लिखता है। Default रूप से यह project-pinned cloud URL `<host>/mcp/p/<pin>` इस्तेमाल करता है, ताकि इस फ़ोल्डर में शुरू किया एजेंट कई editors जुड़े होने पर भी इसी प्रोजेक्ट के editor तक पहुँचे; bare `<host>/mcp` URL के लिए `--no-pin` दें। Cloud mode में config में इस प्रोजेक्ट की key होती है (`Authorization: Bearer agd_pk_…`); sign-in के बिना, या `--oauth` के साथ, यह सिर्फ़-URL होता है और एजेंट अपने OAuth से sign in करता है। Connection modes और environment variables: [connection.md](connection.hi.md)।

<a id="web-export"></a>
## Web export

कोई भी Godot 4 .NET editor (4.3 से 4.7) Web पर export नहीं करता: हर एक "Exporting to Web is currently not supported in Godot 4 when using C#/.NET" कहकर मना कर देता है, और .NET export templates में कोई Web template नहीं है। फिर भी, addon install वाला **GDScript** game **उसी version के standard (non-.NET) editor** से Web पर export हो जाता है। वह editor addon का C# load नहीं कर सकता, और game उसे कभी चलाता भी नहीं। Development .NET editor में ही जारी रखें।

1. किसी भी editor में **Web preset जोड़ें**: **Project → Export… → Add… → Web**। .NET editor इसे जोड़ने देता है; वह सिर्फ़ इससे export करने से मना करता है। Optional: **Resources → Filters to exclude files** में `addons/godot_mcp/*` जोड़ें, जिससे addon के icons (लगभग 100 KB) `.pck` से बाहर रहते हैं।
2. अपने version का **standard editor लें** [godotengine.org](https://godotengine.org/download/archive/) से (जैसे `Godot_v4.5.1-stable_win64.exe.zip`), और उसके export templates install करें (उस editor में **Editor → Manage Export Templates**, या उसकी `.tpz`)। ये .NET templates से अलग install होते हैं।
3. **Export करें।** `godot-cli export Web build/web/index.html` (पहला argument preset का नाम है)। जब `godot-cli` द्वारा resolve किया गया editor .NET build हो, तो वह उसकी जगह उसी version के standard editor से export करता है: एक official, बिना rename किया build (`Godot_v4.5.1-stable_win64[_console].exe`, `Godot_v4.5.1-stable_linux.x86_64`) जो .NET editor के फ़ोल्डर के बगल में, `PATH` पर या सामान्य install फ़ोल्डरों में हो। macOS पर, या rename की हुई binary के साथ, उसे `--editor-path` से दें (macOS पर: `Godot.app/Contents/MacOS/Godot`)। या प्रोजेक्ट को standard editor में खोलें और **Project → Export…** इस्तेमाल करें, Web preset चुनें, फिर **Export Project**। वह editor चेतावनी देता है कि प्रोजेक्ट C# इस्तेमाल करता है और `GodotMcpPlugin.cs` के लिए *Unable to load addon script* दिखाता है: दोनों अपेक्षित हैं। Plugin enabled रहता है, और .NET editor उसे पहले की तरह load करता है।

दूसरी C# scripts (game code, या किसी दूसरे addon की) वाला प्रोजेक्ट Godot 4 में Web पर export नहीं हो सकता: Web preset के लिए `godot-cli export` उसी message के साथ रुक जाता है, चाहे वह कोई भी editor इस्तेमाल करे।

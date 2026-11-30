[English](migration-reflectornet.md) · [中文](migration-reflectornet.zh-CN.md) · [日本語](migration-reflectornet.ja.md) · [Español](migration-reflectornet.es.md) · [فارسی](migration-reflectornet.fa.md) · **हिन्दी** · [العربية](migration-reflectornet.ar.md)

# ReflectorNet से migration

package `com.IvanMurzak.ReflectorNet` अब बंद है। addon को उसका जो हिस्सा चाहिए, वह अब `com.IvanMurzak.McpPlugin` में है, **उन्हीं namespaces के साथ**। इसलिए `using com.IvanMurzak.ReflectorNet.Utils;` और `MainThread.Instance.Run(…)` वैसे ही रहते हैं। tools की values को RQL पढ़ता और दिखाता है।

## project को update करें

`npx godot-cli@latest update ./MyGodotProject` (या `install-plugin`) चलाएँ। यह package को `.csproj` से हटाता है, `com.IvanMurzak.McpPlugin.Rql` जोड़ता है और बताता है कि क्या किया। godot-cli 0.44.0 या उससे पुराना नया addon लाता है पर पुराना package छोड़ देता है: ऊपर का command एक बार फिर चलाएँ। हाथ से ([सारे packages](install.hi.md)):

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

extensions को update करें: बंद होने से पहले बना package ReflectorNet को वापस लाता है, और तब project में हर type दो बार होता है (`CS0433`)। उनका `Version` `*` या मौजूदा version करें। यह command बताता है कि उसे कौन ला रहा है:

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

अपनी libraries को नए `com.IvanMurzak.McpPlugin` के साथ फिर से build करें। जिसे फिर से build नहीं कर सकते, उसके लिए पुराने package का आखिरी version जोड़ें, जो केवल types को forward करता है:

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

## किसकी जगह क्या

| पहले | अब |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | `IRqlModule` में RQL adapter, या type पर `[JsonConverter]` ([उदाहरण](custom-tools.hi.md))। ज़्यादातर converters की ज़रूरत नहीं: RQL public members को खुद पढ़ता है। |
| `IReflectorModule` में `Reflector.JsonSerializer.AddConverter(…)` | prompts और resources पर अब भी लागू होता है। tools के लिए type पर `[JsonConverter]` या adapter इस्तेमाल करें। |
| `SerializedMember`, `SerializedMemberList` | आपकी अपनी class। किसी भी JSON के लिए: `JsonElement` या `JsonNode`। |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | कोई बदलाव नहीं, अब `com.IvanMurzak.McpPlugin` से। |

## messages का मतलब

| Message | मतलब और उपाय |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | project को पुराना package अब भी मिल रहा है: उसके `.csproj`, किसी extension या library से। ऊपर बताए अनुसार हटाएँ या update करें। |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` ने project साफ़ कर दिया; कुछ करने की ज़रूरत नहीं। |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | कोई extension पुराने version पर pinned है: उसका `Version` `*` करें। |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | आपका module चलता है, पर उसका register किया reflection converter अब tools पर असर नहीं करता। ऊपर बताए अनुसार बदलें। |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | module कुछ ऐसा इस्तेमाल करता है जो अब नहीं है, अक्सर reflection converter। assembly का बाकी हिस्सा चलता है। |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | कोई library पुराने package के साथ build हुई थी। उसके जो tools package इस्तेमाल नहीं करते, वे चलते हैं; उसे फिर से build करें या version 6.0.0 जोड़ें। |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | वही, जब ऐसा tool call किया जाता है। |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | run time पर पुरानी copy load है, इसलिए library उसमें जो set करती है (जैसे `MainThread`), उसका असर नहीं होता। version 6.0.0 इस्तेमाल करें, या package हटाकर फिर से build करें। |

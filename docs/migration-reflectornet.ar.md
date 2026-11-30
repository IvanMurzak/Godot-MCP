[English](migration-reflectornet.md) · [中文](migration-reflectornet.zh-CN.md) · [日本語](migration-reflectornet.ja.md) · [Español](migration-reflectornet.es.md) · [فارسی](migration-reflectornet.fa.md) · [हिन्दी](migration-reflectornet.hi.md) · **العربية**

<div dir="rtl">

# الانتقال من ReflectorNet

أُحيلت حزمة `com.IvanMurzak.ReflectorNet` إلى التقاعد. وما تحتاجه الإضافة منها صار جزءًا من `com.IvanMurzak.McpPlugin` **بنفس مساحات الأسماء**، فيبقى `using com.IvanMurzak.ReflectorNet.Utils;` و`MainThread.Instance.Run(…)` كما هما. ويقرأ RQL قيم الأدوات ويعرضها.

## تحديث المشروع

شغّل `npx godot-cli@latest update ./MyGodotProject` (أو `install-plugin`). يزيل الحزمة من `.csproj`، ويضيف `com.IvanMurzak.McpPlugin.Rql`، ويذكر ما فعله. أما godot-cli 0.44.0 أو أقدم فيجلب الإضافة الجديدة لكنه يترك الحزمة القديمة: شغّل الأمر أعلاه مرة أخرى. يدويًا ([كل الحزم](install.ar.md)):

</div>

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

<div dir="rtl">

حدّث الامتدادات: الحزمة المصنوعة قبل التقاعد تعيد ReflectorNet، فيصبح كل نوع مكررًا في المشروع (`CS0433`). اجعل `Version` لها `*` أو الإصدار الحالي. ويبيّن هذا الأمر ما الذي يجلبها:

</div>

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

<div dir="rtl">

أعد بناء مكتباتك مع `com.IvanMurzak.McpPlugin` الجديدة. وللمكتبة التي لا يمكنك إعادة بنائها أضف آخر إصدار من الحزمة القديمة، وهو يعيد توجيه الأنواع فقط:

</div>

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

<div dir="rtl">

## ما الذي يحل محل ماذا

| سابقًا | الآن |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | مُكيّف RQL في `IRqlModule`، أو `[JsonConverter]` على النوع ([أمثلة](custom-tools.ar.md)). معظم المحوّلات لا لزوم لها: يقرأ RQL الأعضاء العامة بنفسه. |
| `Reflector.JsonSerializer.AddConverter(…)` في `IReflectorModule` | ما زال ينطبق على prompts وresources. وللأدوات استخدم `[JsonConverter]` على النوع أو مُكيّفًا. |
| `SerializedMember`, `SerializedMemberList` | صنفك الخاص. ولأي JSON: `JsonElement` أو `JsonNode`. |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | دون تغيير، والآن من `com.IvanMurzak.McpPlugin`. |

## معنى الرسائل

| الرسالة | المعنى والحل |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | ما زال المشروع يحصل على الحزمة القديمة: من `.csproj` أو من امتداد أو مكتبة. أزلها أو حدّثها كما سبق. |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | نظّف `godot-cli` المشروع؛ لا حاجة إلى شيء. |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | امتداد مثبّت على إصدار قديم: اجعل `Version` له `*`. |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | تعمل وحدتك، لكن محوّل الانعكاس الذي تسجّله لم يعد يؤثر في الأدوات. استبدله كما سبق. |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | تستخدم الوحدة شيئًا لم يعد موجودًا، وهو غالبًا محوّل انعكاس. وبقية التجميعة تعمل. |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | بُنيت مكتبة على الحزمة القديمة. تعمل أدواتها التي لا تستخدمها؛ أعد بناءها أو أضف الإصدار 6.0.0. |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | الأمر نفسه عند استدعاء أداة كهذه. |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | حُمّلت نسخة قديمة وقت التشغيل، فلا أثر لما تضبطه المكتبة فيها (مثل `MainThread`). استخدم الإصدار 6.0.0، أو أزل الحزمة وأعد البناء. |

</div>

[English](migration-reflectornet.md) · [中文](migration-reflectornet.zh-CN.md) · [日本語](migration-reflectornet.ja.md) · [Español](migration-reflectornet.es.md) · **فارسی** · [हिन्दी](migration-reflectornet.hi.md) · [العربية](migration-reflectornet.ar.md)

<div dir="rtl">

# مهاجرت از ReflectorNet

بسته‌ی `com.IvanMurzak.ReflectorNet` بازنشسته شده است. آنچه افزونه از آن لازم دارد اکنون بخشی از `com.IvanMurzak.McpPlugin` است، **با همان namespaceها**؛ پس `using com.IvanMurzak.ReflectorNet.Utils;` و `MainThread.Instance.Run(…)` همان‌طور می‌مانند. مقدارهای ابزارها را RQL می‌خواند و نمایش می‌دهد.

## به‌روزرسانی پروژه

دستور `npx godot-cli@latest update ./MyGodotProject` (یا `install-plugin`) را اجرا کنید. بسته را از `.csproj` حذف می‌کند، `com.IvanMurzak.McpPlugin.Rql` را می‌افزاید و می‌گوید چه کرده است. godot-cli نسخه‌ی 0.44.0 یا قدیمی‌تر افزونه‌ی جدید را می‌آورد اما بسته‌ی قدیمی را باقی می‌گذارد: دستور بالا را یک بار دیگر اجرا کنید. به صورت دستی ([همه‌ی بسته‌ها](install.fa.md)):

</div>

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

<div dir="rtl">

افزونه‌های جانبی را به‌روز کنید: بسته‌ای که پیش از بازنشستگی ساخته شده ReflectorNet را برمی‌گرداند و هر نوع دو بار در پروژه می‌آید (`CS0433`). `Version` آن‌ها را `*` یا نسخه‌ی فعلی بگذارید. این دستور می‌گوید چه چیزی آن را می‌آورد:

</div>

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

<div dir="rtl">

کتابخانه‌های خودتان را با `com.IvanMurzak.McpPlugin` جدید دوباره بسازید. برای کتابخانه‌ای که نمی‌توانید دوباره بسازید، آخرین نسخه‌ی بسته‌ی قدیمی را اضافه کنید که فقط نوع‌ها را ارجاع می‌دهد:

</div>

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

<div dir="rtl">

## چه چیزی جایگزین چه شده است

| پیش‌تر | اکنون |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | یک آداپتور RQL در `IRqlModule`، یا `[JsonConverter]` روی نوع ([نمونه‌ها](custom-tools.fa.md)). بیشتر مبدل‌ها لازم نیستند: RQL خودش اعضای public را می‌خواند. |
| `Reflector.JsonSerializer.AddConverter(…)` در یک `IReflectorModule` | همچنان برای promptها و resourceها اعمال می‌شود. برای ابزارها `[JsonConverter]` روی نوع یا آداپتور به کار ببرید. |
| `SerializedMember`, `SerializedMemberList` | کلاس خودتان. برای هر JSON: `JsonElement` یا `JsonNode`. |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | بدون تغییر، اکنون از `com.IvanMurzak.McpPlugin`. |

## معنای پیام‌ها

| پیام | معنا و راه‌حل |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | پروژه هنوز بسته‌ی قدیمی را می‌گیرد: از `.csproj`، یک افزونه‌ی جانبی یا یک کتابخانه. مانند بالا آن را حذف یا به‌روز کنید. |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` پروژه را پاک کرد؛ کاری لازم نیست. |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | یک افزونه‌ی جانبی روی نسخه‌ی قدیمی ثابت شده است: `Version` آن را `*` بگذارید. |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | ماژول شما کار می‌کند، اما مبدل بازتابی که ثبت می‌کند دیگر روی ابزارها اثری ندارد. مانند بالا آن را جایگزین کنید. |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | ماژول از چیزی استفاده می‌کند که دیگر وجود ندارد، معمولاً یک مبدل بازتابی. بقیه‌ی اسمبلی کار می‌کند. |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | کتابخانه‌ای با بسته‌ی قدیمی ساخته شده است. ابزارهایی از آن که بسته را به کار نمی‌برند کار می‌کنند؛ آن را دوباره بسازید یا نسخه‌ی 6.0.0 را اضافه کنید. |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | همان، هنگام فراخوانی چنین ابزاری. |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | نسخه‌ای قدیمی در زمان اجرا بارگذاری شده است، پس آنچه کتابخانه در آن تنظیم می‌کند (مثلاً `MainThread`) اثری ندارد. نسخه‌ی 6.0.0 را به کار ببرید، یا بسته را حذف و دوباره بسازید. |

</div>

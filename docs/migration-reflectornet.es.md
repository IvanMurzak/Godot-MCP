[English](migration-reflectornet.md) · [中文](migration-reflectornet.zh-CN.md) · [日本語](migration-reflectornet.ja.md) · **Español** · [فارسی](migration-reflectornet.fa.md) · [हिन्दी](migration-reflectornet.hi.md) · [العربية](migration-reflectornet.ar.md)

# Desde ReflectorNet

El paquete `com.IvanMurzak.ReflectorNet` está retirado. Lo que el addon necesita de él forma parte ahora de `com.IvanMurzak.McpPlugin`, **con los mismos espacios de nombres**, así que `using com.IvanMurzak.ReflectorNet.Utils;` y `MainThread.Instance.Run(…)` se quedan como están. Los valores de las herramientas los lee y muestra RQL.

## Actualizar el proyecto

Ejecuta `npx godot-cli@latest update ./MyGodotProject` (o `install-plugin`). Quita el paquete del `.csproj`, añade `com.IvanMurzak.McpPlugin.Rql` y dice qué ha hecho. Un godot-cli 0.44.0 o anterior trae el addon nuevo pero deja el paquete antiguo: ejecuta otra vez la orden de arriba. A mano ([todos los paquetes](install.es.md)):

```xml
<!-- remove -->
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
<!-- add, at the version of com.IvanMurzak.McpPlugin -->
<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
```

Actualiza las extensiones: un paquete anterior a la retirada vuelve a traer ReflectorNet, y entonces el proyecto tiene cada tipo dos veces (`CS0433`). Pon su `Version` en `*` o en la actual. Esto dice quién lo trae:

```bash
dotnet nuget why Game.csproj com.IvanMurzak.ReflectorNet
```

Recompila tus bibliotecas con el nuevo `com.IvanMurzak.McpPlugin`. Para una que no puedas recompilar, añade la última versión del paquete antiguo, que solo reenvía sus tipos:

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

## Qué sustituye a qué

| Antes | Ahora |
| --- | --- |
| `GenericReflectionConverter<T>`, `Reflector.Converters.Add(…)` | Un adaptador RQL en un `IRqlModule`, o `[JsonConverter]` en el tipo ([ejemplos](custom-tools.es.md)). La mayoría de los convertidores sobran: RQL lee por sí mismo los miembros públicos. |
| `Reflector.JsonSerializer.AddConverter(…)` en un `IReflectorModule` | Sigue aplicándose a prompts y resources. Para herramientas usa `[JsonConverter]` en el tipo o un adaptador. |
| `SerializedMember`, `SerializedMemberList` | Tu propia clase. Para cualquier JSON: `JsonElement` o `JsonNode`. |
| `MainThread`, `Reflector`, `MethodRef`, `MethodData` | Sin cambios, ahora de `com.IvanMurzak.McpPlugin`. |

## Qué significan los mensajes

| Mensaje | Significado y solución |
| --- | --- |
| `error CS0433: The type 'Reflector' exists in both 'McpPlugin.Common, …' and 'ReflectorNet, …'` | El proyecto sigue recibiendo el paquete antiguo: de su `.csproj`, de una extensión o de una biblioteca. Quítalo o actualízalo como se indica arriba. |
| `Removed com.IvanMurzak.ReflectorNet 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now` | `godot-cli` limpió el proyecto; no hay que hacer nada. |
| `Pinned extensions can still bring com.IvanMurzak.ReflectorNet (compile errors CS0433: …)` | Una extensión está fijada a una versión antigua: pon su `Version` en `*`. |
| `Reflector modules found: MyModule. They still run, but value converters (Reflector.Converters) are no longer used for tools.` | Tu módulo funciona, pero un convertidor de reflexión que registra ya no tiene efecto en las herramientas. Sustitúyelo como se indica arriba. |
| `Reflector module 'MyModule' of assembly 'MyLib' failed and was skipped` | El módulo usa algo que ya no existe, normalmente un convertidor de reflexión. El resto del ensamblado funciona. |
| `Assembly 'MyLib' cannot be loaded completely. Missing: ReflectorNet.` | Una biblioteca se compiló con el paquete antiguo. Sus herramientas que no lo usan funcionan; recompílala o añade la versión 6.0.0. |
| `Could not load file or assembly 'ReflectorNet, Version=5.7.0.0, …'` | Lo mismo, al llamar a una de esas herramientas. |
| `An old ReflectorNet is loaded (ReflectorNet, Version=5.7.0.0, …) and used by: MyLib.` | Hay una copia antigua cargada en ejecución, así que lo que la biblioteca configura en ella (por ejemplo `MainThread`) no tiene efecto. Usa la versión 6.0.0, o quita el paquete y recompila. |

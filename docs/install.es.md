[English](install.md) · [中文](install.zh-CN.md) · [日本語](install.ja.md) · **Español** · [فارسی](install.fa.md) · [हिन्दी](install.hi.md) · [العربية](install.ar.md)

# Instalación manual

`godot-cli install-plugin ./MyGodotProject` realiza todos los pasos de esta página en un solo comando idempotente (consulta el [README](README.es.md#quick-start)). Usa esta página para una instalación desde la Asset Library o para un proyecto gestionado a mano.

<a id="requirements"></a>
## Requisitos

- **Godot 4.3 o posterior, edición .NET (mono).** El código de tu juego puede seguir en GDScript, pero el addon es C#: abre el proyecto con la versión .NET del editor y dale un archivo de proyecto C# (`.csproj`). En un proyecto GDScript existente usa una vez **Project → Tools → C# → Create C# solution**. El csproj del addon fija `Godot.NET.Sdk/4.3.0` como mínimo; la CI prueba Godot 4.3, 4.4, 4.5, 4.6, 4.7 y 4.8.
- **SDK de .NET 10 (recomendado); .NET 8 sigue siendo compatible.** El proyecto puede apuntar a `net10.0` o a `net8.0` (el mínimo; .NET 9 ya no tiene soporte y no se prueba): el addon se distribuye como código fuente y se compila con el `TargetFramework` de tu proyecto, que `godot-cli install-plugin` nunca cambia. La CI prueba `net8.0` y `net10.0`. Si el runtime de .NET 10 está instalado, sea cual sea tu `TargetFramework` (el editor de Godot usa el runtime más reciente instalado), lee el [problema conocido de recarga](custom-tools.es.md).
- **Windows, macOS o Linux.** Godot-MCP funciona en los tres.

<a id="1-add-the-addon"></a>
## 1. Añadir el addon

Elige una opción:

- **Godot Asset Library.** En el editor abre la pestaña **AssetLib**, busca **Godot-MCP** y pulsa **Download** e **Install**. Los archivos quedan en `res://addons/godot_mcp/`. Página web: [godotengine.org/asset-library/asset/5245](https://godotengine.org/asset-library/asset/5245).
- **GitHub Release.** Descarga `godot-mcp-addon-<version>.zip` de la [última release](https://github.com/IvanMurzak/Godot-MCP/releases/latest) y extráelo en la raíz del proyecto (el archivo ya contiene `addons/godot_mcp/`).
- **Desde el código fuente.** Copia `addons/godot_mcp/` de este repositorio en la carpeta `addons/` del proyecto.

<a id="2-add-the-nuget-packages-and-the-extension-catalog"></a>
## 2. Añadir los paquetes NuGet y el catálogo de extensiones

Godot compila todos los archivos `.cs` del proyecto en un único ensamblado, así que el `.csproj` del proyecto debe referenciar los paquetes que usa el addon. Usa exactamente las versiones de la release que instalas: `godot-cli install-plugin` las escribe por ti, un zip de release las lista en `addons/godot_mcp/nuget-deps.json` y cada tag de release las tiene en su `Godot-MCP.csproj` ([última release](https://github.com/IvanMurzak/Godot-MCP/releases/latest)):

```xml
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.McpPlugin"     Version="<version>" />
  <PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="<version>" />
  <PackageReference Include="com.IvanMurzak.Rql"           Version="<version>" />
</ItemGroup>

<!-- Solo editor: los juegos exportados (ExportDebug / ExportRelease) no incluyen Roslyn. -->
<ItemGroup>
  <PackageReference Include="com.IvanMurzak.CodeExec"        Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="com.IvanMurzak.CodeExec.Roslyn" Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp"  Version="<version>" Condition="'$(Configuration)' != 'ExportDebug' and '$(Configuration)' != 'ExportRelease'" />
</ItemGroup>

<!-- Incrusta el catálogo de extensiones; si no, la lista Extensions del dock queda vacía. -->
<ItemGroup>
  <EmbeddedResource Include="addons/godot_mcp/extensions.catalog.json" LogicalName="Godot-MCP.extensions.catalog.json" Condition="Exists('addons/godot_mcp/extensions.catalog.json')" />
</ItemGroup>
```

| Paquete | Función |
| --- | --- |
| [`com.IvanMurzak.McpPlugin`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin) | Cliente del plugin MCP |
| [`com.IvanMurzak.McpPlugin.Rql`](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin.Rql) | Capa RQL de McpPlugin: esquemas, argumentos y resultados de las herramientas |
| [`com.IvanMurzak.Rql`](https://www.nuget.org/packages/com.IvanMurzak.Rql) | RQL, la capa de valores de todas las herramientas, en el editor y en un juego (PolyForm Shield) |
| [`com.IvanMurzak.CodeExec`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec) + [`.Roslyn`](https://www.nuget.org/packages/com.IvanMurzak.CodeExec.Roslyn) | Code-Exec, detrás de `csharp-exec` (PolyForm Shield) |
| [`Microsoft.CodeAnalysis.CSharp`](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp) | Roslyn, el compilador de C# que ejecuta `csharp-exec` |

- Los tres paquetes solo de editor llevan una `Condition` que los excluye de las compilaciones de exportación, de modo que un juego publicado no contiene Roslyn ([ARCHITECTURE.md](ARCHITECTURE.md#editor-only-nuget-packages-no-roslyn-in-an-exported-game)). RQL no lleva `Condition`: las herramientas del juego también lo usan. Un proyecto configurado por un `install-plugin` antiguo tiene RQL con la `Condition` solo de editor; vuelve a ejecutar `godot-cli install-plugin` (la elimina) o borra la `Condition` a mano.
- El `<EmbeddedResource>` es obligatorio: el addon lee el catálogo desde su ensamblado, y su `LogicalName` debe ser exactamente `Godot-MCP.extensions.catalog.json`.
- Mantén `<EnableDynamicLoading>true</EnableDynamicLoading>` en el `<PropertyGroup>` (la plantilla C# de Godot lo incluye). Sin él, los ensamblados de los paquetes no se copian junto al ensamblado del juego, y un juego iniciado desde el editor no logra crear ningún script C# ("Cannot instantiate C# script because the associated class could not be found").

Ejecuta `dotnet restore` y luego compila. No hace falta copiar DLL: en tiempo de ejecución del editor, el resolvedor de ensamblados del addon las encuentra en la carpeta global de paquetes NuGet a través del `*.deps.json` de la compilación.

Un proyecto creado con un addon anterior: [Desde ReflectorNet](migration-reflectornet.es.md).

<a id="3-enable-the-plugin"></a>
## 3. Activar el plugin

**Project → Project Settings → Plugins → Godot-MCP → Enable.** El panel Output muestra:

```
[Godot-MCP] plugin loaded
```

¿No aparecen ni esa línea ni el dock? Comprueba que `project/assembly_name`, en la sección `[dotnet]` de `project.godot`, sea el nombre del ensamblado que compila tu `.csproj`: su `<AssemblyName>` o, si no lo tiene, el nombre del archivo sin `.csproj`. Si no coinciden, Godot no carga nada del C# del proyecto y no muestra ningún mensaje; `godot-cli check` indica la diferencia y la línea que hay que cambiar.

<a id="4-connect-an-ai-agent"></a>
## 4. Conectar un agente de IA

Instala cualquier cliente MCP (Claude Code, Claude Desktop, Cursor, VS Code con Copilot, Codex, Gemini, …) y escribe su configuración:

```bash
godot-cli setup-mcp claude-code ./MyGodotProject   # godot-cli setup-mcp --list muestra todos los ids de agente
```

El botón **Configure** del dock del editor escribe la misma configuración. Por defecto usa la URL de nube fijada al proyecto `<host>/mcp/p/<pin>`, de modo que un agente iniciado en esta carpeta llega al editor de este proyecto aunque haya varios editores conectados; pasa `--no-pin` para la URL simple `<host>/mcp`. En modo Cloud la configuración lleva la clave de este proyecto (`Authorization: Bearer agd_pk_…`); sin inicio de sesión, o con `--oauth`, solo lleva la URL y el agente inicia sesión con su propio OAuth. Modos de conexión y variables de entorno: [connection.md](connection.es.md).

<a id="web-export"></a>
## Exportación a Web

Ningún editor .NET de Godot 4 (de 4.3 a 4.7) exporta a Web: todos se niegan con "Exporting to Web is currently not supported in Godot 4 when using C#/.NET", y las plantillas de exportación .NET no incluyen plantilla Web. Aun así, un juego **GDScript** con el addon instalado se exporta a Web desde el **editor estándar (no .NET) de la misma versión**. Ese editor no puede cargar el C# del addon, y el juego nunca lo ejecuta. Sigue desarrollando en el editor .NET.

1. **Añade un preset Web** en cualquiera de los dos editores: **Project → Export… → Add… → Web**. El editor .NET te deja añadirlo; solo se niega a exportar con él. Opcional: en **Resources → Filters to exclude files** añade `addons/godot_mcp/*`, que deja los iconos del addon (unos 100 KB) fuera del `.pck`.
2. **Consigue el editor estándar** de tu versión en [godotengine.org](https://godotengine.org/download/archive/) (p. ej. `Godot_v4.5.1-stable_win64.exe.zip`) e instala sus plantillas de exportación (**Editor → Manage Export Templates** en ese editor, o su `.tpz`). Se instalan aparte de las plantillas .NET.
3. **Exporta.** `godot-cli export Web build/web/index.html` (el primer argumento es el nombre del preset). Cuando el editor que resuelve `godot-cli` es una compilación .NET, exporta en su lugar con el editor estándar de la misma versión: una compilación oficial sin renombrar (`Godot_v4.5.1-stable_win64[_console].exe`, `Godot_v4.5.1-stable_linux.x86_64`) junto a la carpeta del editor .NET, en el `PATH` o en las carpetas de instalación habituales. En macOS, o con un binario renombrado, pásalo con `--editor-path` (en macOS: `Godot.app/Contents/MacOS/Godot`). O abre el proyecto en el editor estándar, usa **Project → Export…**, selecciona el preset Web y pulsa **Export Project**. Ese editor avisa de que el proyecto usa C# y muestra *Unable to load addon script* para `GodotMcpPlugin.cs`: ambas cosas son esperadas. El plugin sigue activado y el editor .NET lo carga como antes.

Un proyecto con otros scripts C# (código del juego o de otro addon) no se puede exportar a Web en Godot 4: `godot-cli export` se detiene con ese mensaje para un preset Web, use el editor que use.

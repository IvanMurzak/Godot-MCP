/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS || GODOT_MCP_UNIT_TESTS
#nullable enable
using System.Linq;
using System.Text.RegularExpressions;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>
    /// Agent-facing texts of the RQL tools (rql-query / rql-mutate / rql-schema) and the <c>godot-rql</c> skill — the Godot
    /// adaptation of Unity-MCP's RqlGuide. The guide travels in the tool descriptions (the agent loads them before first
    /// use); the one-line blurbs are what the always-visible tool catalog shows.
    /// <para>
    /// Pure strings (no Godot API, not behind <c>#if TOOLS</c>) so the xUnit suite parses every example, and
    /// <c>Godot-Tests/fixtures/rql-guide-examples.json</c> mirrors <see cref="QueryExamples"/> / <see cref="MutateExamples"/> so
    /// the live CI smoke (<c>scripts/smoke_rql.py</c>) runs each one against a real editor. The examples are written
    /// against that smoke's fixture scene and run in the listed order, so keep them executable top to bottom.
    /// </para>
    /// </summary>
    internal static class RqlGuide
    {
        /// <summary>The public RQL reference every RQL tool description links to.</summary>
        public const string DocsUrl = "https://ai-game.dev/docs/rql";

        /// <summary>Opens the rql-query / rql-mutate / rql-schema descriptions: names RQL and links its reference.</summary>
        const string DocsLead = "RQL (Reflection Query Language, reference: " + DocsUrl + "). ";

        public const string QueryBlurb =
            "Query the live Godot editor (scene nodes, resources, files, scenes, classes, console, project settings, input map) with RQL in ONE call: filter, " +
            "project, sort, count, walk the scene tree. Far fewer calls/tokens than reading nodes one by one.";

        public const string MutateBlurb =
            "Change the live Godot editor with RQL set/call: bulk edits in one all-or-nothing, undoable call; add, duplicate, " +
            "reparent and remove nodes; connect signals, groups; project settings, input map, autoloads, layer names; TileSets, Themes, " +
            "shader parameters, MeshLibraries; " +
            "create, move and delete resources; open and save scenes. dry_run previews.";

        public const string SchemaBlurb =
            "List RQL sources, installed extensions and the node classes in the edited scene; pass an extension name for its " +
            "guide or a type name for its members and Godot properties.";

        public const string Language =
            "RQL: source | stage | stage ...\n" +
            "Sources: nodes (every node of the edited scene, depth-first, root included), root (the edited scene root), " +
            "selection, scenes (open scenes; dirty = unsaved changes, null = unknown), files (every res:// file the editor knows; on request size (bytes), importedSize, deps, missingDeps, usedBy (scenes / resources that load it) and " +
            "importSettings[\"option\"]), folders (path fileCount folderCount empty), classes (Godot classes, ClassDB), " +
            "console (captured editor log entries), gameLog (what the game run from the editor printed: Sequence LogType Message " +
            "StackTrace), editor (editor state, undoHistory / redoHistory, and operations), project (project settings: " +
            "settings[\"section/key\"], name, mainScene; input map, autoload and global group calls), settings (every project " +
            "setting: name section value type changed), inputActions (name events deadzone builtIn), autoloads (name path " +
            "singleton order), groups (name nodes count global), layers (kind index name: the project's layer names), tools (every MCP tool of this " +
            "editor, hidden ones included: name title visible description; a hidden tool is not offered to this client: " +
            "to use one, ask the user to show it in the AI Game Developer dock). " +
            "Files: godot.files(\"**/*.tscn\") the files rows whose path below res:// matches a glob (* inside a folder, ** across folders, " +
            "? one character; a leading res:// is ignored). " +
            "Resources: godot.resources(\"StandardMaterial3D\") or godot.resources(\"Texture2D\", \"res://art\"), " +
            "godot.resource(\"res://materials/red.tres\"). ref(\"Node3D#1234\") resolves a $ref; godot.find(\"Player\") or " +
            "godot.find(\"Level/Player\") a node by unique name or path below the scene root; godot.group(\"enemies\") the nodes of a group; " +
            "godot.callable(\"Player\", \"_on_hit\") a Callable.\n" +
            "Stages:\n" +
            "  where <predicate>   filter (a boolean condition: where Mesh != null, where has(Mesh), where children.count() > 0)\n" +
            "  select a b.c alias=(expr)   project columns (wrap computed expressions in parentheses)\n" +
            "  sort <expr> [desc], ...   stable sort\n" +
            "  first N | skip N | count\n" +
            "  get <path>   replace each item by a member (lists are flattened)\n" +
            "  recurse children [max-depth=N] [include-self=false]   walk the scene tree (input items included by default)\n" +
            "  distinct [expr] | sum expr | min expr | max expr | avg expr\n" +
            "  group-by expr   rows key|count; group-by a, b (or kind=class) gives one column per key, then count; " +
            "group-by class | select key, count, avgY = items.avg(Position.Y)\n" +
            "Expressions: == != < <= > >= and or not + - * / %; contains, starts-with, ends-with (case-insensitive); " +
            "matches \"regex\"; x in [a, b]; x is null; x is not null; $ is Node3D (includes subclasses); has(member). " +
            "Conditional: cond ? a : b, e.g. select name kind=($ is MeshInstance3D ? \"mesh\" : \"other\"). " +
            "Text: replace(s, from, to) (case-insensitive), replace-regex(s, pattern, repl) ($1 = group 1), substring(s, start[, length]), " +
            "split(s, sep), trim(s), pad(v, width[, fill]) — also as methods: name.replace(\"Old\", \"New\"), name.substring(0, 4). " +
            "Literals: numbers, \"strings\", true/false/null, lists [a, b], objects {x: 1, y: 2}; groups == [\"enemies\"] compares a list.\n" +
            "Paths: a.b.c, list[0], map[\"key\"]; .member on a list maps over its elements. List methods: .any(pred) .all(pred) " +
            ".count([pred]) .sum(e) .min(e) .max(e) .first([pred]); inside them bare names refer to the element, falling back to the outer item.\n" +
            "Meta: $ (current item), $ref (stable id such as Node3D#1234), $type, $path, $index, $depth. Enums compare to strings; " +
            "== on strings is case-sensitive.\n" +
            "Godot: every node has name, path (below the scene root, \".\" = root), class (the Godot class, e.g. \"OmniLight3D\"), " +
            "parent, owner, children (list), childCount, index, script (res:// path), groups (list) and id; signals, connections " +
            "(persistent: signal target method flags), incoming and overrides (how a scene instance differs from its scene file: node " +
            "property value template) are read on request (select connections, get overrides). " +
            "Members are the C# properties " +
            "(Position, Rotation, Scale, Visible, Text …), matched case-insensitively, so position works too; Rotation is in radians, " +
            "RotationDegrees in degrees. Every Godot property, " +
            "including GDScript script variables (in the editor: @export ones, every one of a @tool script) and GDExtension properties, is in props[\"snake_name\"] (e.g. props[\"light_energy\"], " +
            "props[\"speed\"] on a scripted node); a Godot array lists the values it holds (get props[\"items\"] | where props[\"price\"] > 10). " +
            "Vectors / colors print as (x, y, z); write \"(1, 2, 3)\", [1, 2, 3] or " +
            "{x: 1, y: 2, z: 3}; colors also \"#ff8800\". Vector2/3/4, their integer variants (whole results only) and Color compute " +
            "component-wise (set Scale = Scale * 1.5, Position + [0, 1, 0]); Quaternion, Basis and transforms do not. Lists of numbers compute too " +
            "([Position.X, 0, Position.Z] * 2), and length(v), normalize(v), distance(a, b), dot(a, b), lerp(a, b, t) take vectors or lists " +
            "(distance(Position, godot.find(\"Player\").Position) < 5). Units: meters in 3D, pixels in 2D. A resource path \"res://…\" works wherever a resource is expected, " +
            "a node path or name wherever a node is expected. Freed nodes read as null. Input events are text: \"Key:Space\", " +
            "\"Key:Ctrl+S\", \"PhysicalKey:W\", \"Mouse:Left\", \"JoypadButton:A\", \"JoypadMotion:LeftX-\". A TileSet has sources " +
            "(id kind atlas texture tileCount), physicsLayers, terrainSets, customDataLayers; an atlas source has tiles (coords size data). " +
            "A Theme has maps keyed \"ControlType/item\": colors, constants, fonts, fontSizes, icons, styleboxes. " +
            "A ShaderMaterial has uniforms (name type default value overridden) and params[\"uniform\"] (typed by the shader; null reverts " +
            "to the default); a MeshLibrary has items (id name mesh meshTransform shapes navigationMesh preview). Layer masks by name: " +
            "layerNames[\"collision_mask\"] on any object with layer properties is a list of layer names (a number for an unnamed layer). " +
            "Callables are \"Player::_on_hit\" (target::method); RIDs are read-only \"RID(…)\"; a Projection is 16 numbers. " +
            "Navigate with paths or get; select only " +
            "projects output columns.\n" +
            "Results come back as compact rows (header line, then col|col). Long results are truncated — refine with where/first or use count. " +
            "Unknown members produce warnings with suggestions (in rql-mutate a misspelt member that leaves no target is an error); " +
            "rql-schema(type) lists a type's members and Godot properties.\n\n" +
            // The rules every RQL host shares (conditions, ?:, list equality, group items, receipts, call, bulk create, vectors,
            // missing map entries, literal kinds) with Godot's creation call in the examples.
            SharedRules;

        /// <summary>The grid example, range included (150 nodes: within the default target limit of 200), building a 15-wide grid.</summary>
        public const string RuleGridExample = "range(0, 150) | call editor.CreateNode(\"Node3D\", {name: \"Tile\" + $, position: [($ % 15) * 2, 0, floor($ / 15) * 2]})";

        /// <summary>The per-entry example: a list literal piped into one creation call per entry.</summary>
        public const string RulePerEntryExample = "[[\"Lamp\", [0, 2, 0]], [\"Sun\", [6, 4, 0]]] | call editor.CreateNode(\"OmniLight3D\", {name: $[0], position: $[1]})";

        /// <summary>The arguments-by-name example: the call after <c>range(0, 10) | call </c>, keys named after CreateNode's parameters.</summary>
        public const string RuleNamedExample = "editor.CreateNode({className: \"Node3D\", options: {name: \"Tile\" + $, position: [$ * 2, 0, 0]}})";

        /// <summary>
        /// <c>RqlLanguageGuide.RulesWith</c> with the Rule*Example constants, as a constant, since the tools' [Description] attributes
        /// embed the guide. RqlGuideTests fails when it differs from the runtime's text: after an RQL update copy
        /// <c>RqlLanguageGuide.Rules</c> again, keeping the Rule*Example constants in place of its examples and dropping its
        /// "(editor.CreateObject stands for …)" note.
        /// </summary>
        public const string SharedRules =
            "Language rules:\n" +
            "- Conditions are booleans. where, and / or / not, ?: and the predicates of .any() .all() .count() .first() take a comparison or has(), never a bare value: where material != null (or has(material)), where count > 0, where name != \"\", where len(tags) > 0. A number, string, object or list there fails with type-mismatch; null counts as false.\n" +
            "- cond ? a : b (the same as if(cond, a, b)) picks a value and evaluates only the taken branch: set y = (y < 0 ? 0 : y). Inside select, wrap computed values in parentheses: select kind = (intensity > 2 ? \"bright\" : \"dim\").\n" +
            "- Lists compare by value, in order: tags == [\"a\", \"b\"], x in [[1, 2], [3, 4]]; distinct and group-by merge equal lists.\n" +
            "- group-by gives rows with key (or one column per key), count and the group's items: group-by kind | select key, count, avg = items.avg(weight); also items.sum(e), items.min(e), items.max(e), items.count(pred), items.first().name. Group by the item's type with $type (group-by $type); a bare type is a member that most items do not have.\n" +
            "- \"…+N\" marks what a result left out, it is no value. As a set value or argument {\"$ref\": \"Type#id\"} is ref(\"Type#id\").\n" +
            "- Receipts list only real changes: a set row whose value stayed the same is left out and counted as unchanged, so no rows with N unchanged means the values already matched.\n" +
            "- call Method(args) runs the method of each item (the items must be objects). call source.Method(args) runs the method of that one source object once per stream item, with $, $index, $path and $depth in the arguments being the item's; every call counts against the target limit, and every argument is checked before the first call (a dry run checks without calling).\n" +
            "- Bulk create: range(start, end[, step]) streams numbers (end excluded), and a list literal streams its elements, so one call creates many objects: " + RuleGridExample + " builds a 15-wide grid, " + RulePerEntryExample + " one object per entry. The receipt has one row per call with the $ref of the created object.\n" +
            "- Vectors and colors the host marks as component-wise compute component by component: set Scale = Scale * 1.5, Position + [0, 1, 0], Position - Offset, -Velocity, v / 2. Adding a number to a vector is a type-mismatch (add [x, y, z] instead); quaternions and other types without that mark stay type-mismatch. Lists of numbers are vectors too: [x, 0, z] * k, [1, 2] + [3, 4]. Vector functions work on both: length(v) (or v.length(), magnitude), normalize(v), distance(a, b), dot(a, b), lerp(a, b, t); len(x) stays the size of a string or list.\n" +
            "- Trigonometry is in radians: sin, cos, tan, asin, acos, atan, atan2(y, x), pi(), deg(x), rad(x); trigonometric results are rounded (sin(pi()) is 0). In a set value or call argument $count is the number of items entering the stage ($index runs 0 to $count - 1), so set position = [5 * cos(2 * pi() * $index / $count), 0, 5 * sin(2 * pi() * $index / $count)] lays the items out on a circle of radius 5.\n" +
            "- A missing map entry reads as null: props[\"k\"] == null and props[\"k\"] is null are true without the entry, and has(props[\"k\"]) tests whether it exists. A misspelt member is not null: it stays unknown and is reported.\n" +
            "- Arguments by name: call Method({name: value, ...}) with one object literal that no overload takes as a whole binds each key to the parameter of that name; parameters left out keep their defaults, and an unknown name fails listing the parameters: range(0, 10) | call " + RuleNamedExample + ". Engine objects (scene objects, nodes, actors) are never built from an object literal: pass an existing one, e.g. ref(\"Type#id\"). Value-like assets and owned subobjects that the host marks are built from a typed literal: set mesh = {$type: \"TypeName\", size: 2}.\n" +
            "- Several statements in one call: separate them with ; and they run in order, each with its own result block headed [i/n] (at most 10 per call). A read runs every statement. In a change every statement must end with set or call and is its own all-or-nothing change that sees the earlier ones; nothing runs unless every statement parses and ends with set or call, and the first one that fails (a misspelt member included) stops the rest (the earlier changes stay).\n";

        /// <summary>
        /// rql-query examples, one per line ("  &lt;query&gt;"); run in order by the live CI smoke against its fixture scene.
        /// Const (not built at run time) because the tool's [Description] attribute embeds them.
        /// </summary>
        public const string QueryExampleText =
            "  nodes | where name contains \"Enemy\" | select $ref name class path\n" +
            "  nodes | where $ is Node3D and Position.Y > 0 | select name Position\n" +
            "  nodes | where class == \"OmniLight3D\" | select name props[\"light_energy\"] props[\"light_color\"]\n" +
            "  root | recurse children | where childCount == 0 | select path class\n" +
            "  godot.resources(\"StandardMaterial3D\") | select path props[\"albedo_color\"]\n" +
            "  files | where ext == \"tscn\" | select path\n" +
            "  godot.files(\"**/*.tscn\") | select path\n" +
            "  scenes | select name path active dirty\n" +
            "  classes | where parent == \"Light3D\" | select name\n" +
            "  console | where logType == \"Error\" | sort sequence desc | first 5 | select message\n" +
            "  editor | select isPlaying editedScene selection\n" +
            "  godot.group(\"enemies\") | select name path\n" +
            "  nodes | where name == \"Player\" | get incoming | select source signal method\n" +
            "  settings | where section == \"display\" and changed | select name value\n" +
            "  inputActions | where builtIn == false | select name events\n" +
            "  autoloads | select name path singleton\n" +
            "  godot.resources(\"TileSet\") | get sources | select id kind texture tileCount\n" +
            "  godot.resource(\"res://materials/water.tres\") | get uniforms | select name type default value overridden\n" +
            "  nodes | where class == \"StaticBody3D\" | select name layerNames[\"collision_layer\"] layerNames[\"collision_mask\"]\n" +
            "  layers | where kind == \"3d_physics\" and name != \"\" | select index name\n" +
            "  godot.resources(\"MeshLibrary\") | get items | select id name mesh\n" +
            "  nodes | group-by class, scripted=(script is not null)\n" +
            "  nodes | where $ is Node3D | group-by class | select key, count, avgY = items.avg(Position.Y)\n" +
            "  nodes | where $ is Node3D | sort distance(Position, [0, 0, 0]) | first 3 | select name dist = (distance(Position, [0, 0, 0]))\n" +
            "  nodes | where $ is Node3D | select name kind=($ is MeshInstance3D ? \"mesh\" : $ is Light3D ? \"light\" : \"other\")\n" +
            "  files | where type contains \"Material\" and usedBy.count() == 0 | select path\n" +
            "  files | where missingDeps.count() > 0 | select path missingDeps\n" +
            "  files | where not (path starts-with \"res://addons/\") | sort size desc | first 5 | select path size importedSize\n" +
            "  nodes | where SceneFilePath != \"\" and overrides.count() > 0 | select name overrides\n" +
            "  editor | select undoHistory redoHistory";

        /// <summary>
        /// rql-mutate examples, one per line ("  &lt;query&gt;   &lt;what it does&gt;", at least three spaces before the note);
        /// run in order by the live CI smoke.
        /// </summary>
        public const string MutateExampleText =
            "  nodes | where name == \"Player\" | set Position = \"(0, 1, 0)\"   move a node\n" +
            "  nodes | where class == \"OmniLight3D\" | set props[\"light_energy\"] = props[\"light_energy\"] * 2, props[\"light_color\"] = \"#ffcc88\"   Godot properties by their snake_case name\n" +
            "  nodes | where name starts-with \"Enemy\" | set Visible = false   hide every enemy\n" +
            "  nodes | where name starts-with \"Enemy\" | sort name | set Position.X = $index * 2   spread the matches along X\n" +
            "  godot.resource(\"res://materials/red.tres\") | set props[\"albedo_color\"] = \"(1, 0, 0, 1)\"   edit a resource file (saved to disk)\n" +
            "  root | call AddChild(\"Node3D\", \"Props\")   new child node of a class; the receipt's result column holds its $ref\n" +
            "  range(0, 100) | call editor.CreateNode(\"MeshInstance3D\", {name: \"Cube\" + $, parent: \"Props\", position: [($ % 10) * 2, 0, floor($ / 10) * 2], mesh: {class: \"BoxMesh\"}})   bulk create: a 10 x 10 grid of cubes in one call and one undo step (one receipt row per node with its $ref; a long receipt lists the first 50 and counts the rest)\n" +
            "  [[\"CoinA\", 0], [\"CoinB\", 3]] | call editor.InstantiateScene(\"res://scenes/enemy.tscn\", {name: $[0], parent: \"Props\", position: [$[1], 1, 0]})   one scene instance per list entry\n" +
            "  nodes | where name starts-with \"Cube\" | set Scale = Scale * 1.5   vectors and colors compute component-wise\n" +
            "  nodes | where name starts-with \"Cube\" | set Position = [Position.X, 0, Position.Z] * 2   numeric lists compute like vectors ([x, 0, z] * k); vector functions: length, normalize, distance, dot, lerp\n" +
            "  nodes | where name starts-with \"Cube\" | sort name | set Position = [10 * cos(2 * pi() * $index / $count), 0, 10 * sin(2 * pi() * $index / $count)]   evenly on a circle of radius 10 ($count = the matches; sin cos atan2 pi deg rad)\n" +
            "  nodes | where name == \"Props\" | call InstantiateScene(\"res://scenes/enemy.tscn\")   instance a scene as a child\n" +
            "  nodes | where name == \"Crate\" | call Duplicate()   copy next to it (returns the copy)\n" +
            "  nodes | where name == \"Floor\" | set Mesh = {$type: \"PlaneMesh\", Size: \"(20, 20)\"}   a new embedded resource (mesh, shape, material, environment …) of a concrete class, with its members; a script class_name works too\n" +
            "  nodes | where name == \"Crate\" | call Reparent(godot.find(\"Props\"))   reparent (keeps the global transform)\n" +
            "  nodes | where name == \"Crate\" | call MoveChild(0)   reorder among its siblings (-1 = last)\n" +
            "  nodes | where name == \"Old\" | call Free()   remove a node (undoable, like Delete in the Scene dock)\n" +
            "  editor | set selection = [godot.find(\"Player\")]   change the editor selection\n" +
            "  editor | call SaveScene()   write the edited scene to its .tscn\n" +
            "  editor | call CreateResource(\"res://materials/blue.tres\", \"StandardMaterial3D\")   new resource file (a Godot class or a script class_name)\n" +
            "  editor | call MoveResource(\"res://materials/blue.tres\", \"res://materials/old/blue.tres\")   move / rename a file (its .import / .uid sidecars move with it)\n" +
            "  editor | call DeleteResource(\"res://materials/old/blue.tres\")   delete a file and its sidecars\n" +
            "  editor | call NewScene(\"res://scenes/new.tscn\", \"Node2D\", \"Main\")   create, save and open a scene (path, root class, root name)\n" +
            "  editor | call OpenScene(\"res://scenes/level.tscn\")   open a scene file (a closed scene: OpenScene; the edits; SaveScene, in one call)\n" +
            "  editor | call Reimport([\"res://materials/red.tres\"])   re-import files (no argument: full filesystem scan)\n" +
            "  editor | call ClearConsole()   clear the captured editor log\n" +
            "  nodes | where name starts-with \"Enemy\" | call AddToGroup(\"enemies\")   add nodes to a group (saved with the scene; set groups = [...] replaces them)\n" +
            "  nodes | where name == \"Enemy1\" | call Connect(\"tree_exited\", godot.find(\"Player\"), \"_on_enemy_died\")   connect a signal to a method of the target's script (saved with the scene)\n" +
            "  nodes | where name == \"Enemy1\" | get connections | where method == \"_on_enemy_died\" | call Disconnect()   remove a connection\n" +
            "  project | set settings[\"display/window/size/viewport_width\"] = 1280   any project setting by its path (saved to project.godot)\n" +
            "  project | call AddInputAction(\"jump\", [\"Key:Space\", \"JoypadButton:A\"])   new input action with its events\n" +
            "  inputActions | where name == \"jump\" | call AddEvent(\"Key:W\")   add an event to an input action (RemoveEvent, set events = [...], set deadzone)\n" +
            "  project | call AddAutoload(\"Game\", \"res://scenes/game.gd\")   register an autoload singleton\n" +
            "  godot.resource(\"res://tiles/terrain.tres\") | call AddAtlasSource(\"res://tiles/terrain.png\")   add a texture to a TileSet (returns the source id)\n" +
            "  godot.resource(\"res://tiles/terrain.tres\") | get sources | get atlas | call CreateTilesFromTexture()   create tiles in the non-transparent grid cells\n" +
            "  godot.resource(\"res://ui/theme.tres\") | set colors[\"Button/font_color\"] = \"#ffcc00\", constants[\"HBoxContainer/separation\"] = 8   edit Theme items\n" +
            "  layers | where kind == \"3d_physics\" and index == 2 | set name = \"enemies\"   name a layer (saved to project.godot)\n" +
            "  nodes | where name == \"Wall\" | set layerNames[\"collision_mask\"] = [1, \"enemies\"]   a layer mask by layer names (numbers for unnamed layers)\n" +
            "  godot.resource(\"res://materials/water.tres\") | set params[\"speed\"] = 2, params[\"tint\"] = \"#3388ff\"   shader uniforms of a ShaderMaterial (null or call ClearParam(name) reverts one)\n" +
            "  godot.resource(\"res://meshes/tiles.tres\") | call CreateItem(\"Floor\", \"res://meshes/floor.tres\")   add a MeshLibrary item (set its shapes, navigationMesh … on the returned row)\n" +
            "  nodes | where class == \"OmniLight3D\" | set name = name.replace(\"Lamp\", \"Light\")   bulk rename (replace, replace-regex, substring, pad …)\n" +
            "  files | where path == \"res://tiles/terrain.png\" | set importSettings[\"mipmaps/generate\"] = true   change an import option (re-imports the file; a .wav file loops with the import option edit/loop_mode = 2; on an AudioStreamWAV resource set LoopMode = \"Forward\", its loop_mode 2 is PingPong)";

        /// <summary>The queries of <see cref="QueryExampleText"/>, in order.</summary>
        public static string[] QueryExamples => Examples(QueryExampleText);

        /// <summary>The queries of <see cref="MutateExampleText"/> (without their notes), in order.</summary>
        public static string[] MutateExamples => Examples(MutateExampleText);

        private static string[] Examples(string text) =>
            text.Split('\n').Select(l => Regex.Split(l.Trim(), @"\s{3,}")[0]).Where(l => l.Length > 0).ToArray();

        public const string MutateStages =
            "  set path = expr, ...   assign members (paths may go through structs: set Position.Y = Position.Y + 1); values see each " +
            "target: $ and $index (its position in the stream entering set / call)\n" +
            "  call Method(args)   invoke a method the tools expose; call CallMethod(\"snake_name\", [args]) runs any Godot method\n";

        public const string MutateExamplesBlock =
            "Examples:\n" + MutateExampleText + "\n" +
            "Editor state: editor | set isPlaying = true / false runs / stops the main scene; editor | call PlayScene(\"res://…\") runs one scene; " +
            "what the game prints and its errors: rql-query gameLog (to run the game and get its errors in one call: the game-run tool). editor | call Undo() / Redo() steps the editor's undo history like Ctrl+Z " +
            "(returns the action; rql-query editor | select undoHistory lists the scene's and the global history); editor | call ReloadScene() reloads the edited scene from its file; " +
            "NewScene(path, \"res://base.tscn\") makes an inherited scene.\n" +
            "UI: a Control kept at the bottom centre at any window size: call CallMethod(\"set_anchors_and_offsets_preset\", [\"CenterBottom\"]) (it resizes to the minimum size; [\"CenterBottom\", \"KeepSize\"] keeps a sized control's size). " +
            "A typed array of script resources (class_name): godot.resource(path) | set props[\"items\"] = [{$type: \"Item\", name: \"Sword\", cost: 3}, …].\n" +
            "Baking: a VoxelGI node bakes global illumination with call CallMethod(\"bake\") (set its Size around the level first); " +
            "LightmapGI has no scriptable bake in Godot (only the editor toolbar's Bake Lightmaps), so say so instead of reporting a bake.\n";

        public const string QueryDescription =
            DocsLead + "Run a read-only RQL query against the live Godot editor and return compact rows. It reads the scene as the game " +
            "gets it (instanced sub-scenes expanded, their overrides applied, script variables with their values), so it answers " +
            "more reliably than reading .tscn / .tres text. One precise query beats many " +
            "exploratory calls; independent reads go in one call separated by ; (a result block each). Changes need rql-mutate.\n\n" + Language + "\n\nExamples:\n" + QueryExampleText;

        public const string MutateDescription =
            DocsLead + "Change the live Godot editor with an RQL query whose last stage is set or call. All-or-nothing: every target and " +
            "value is checked before anything is written; a failure changes nothing. Several changes in one call: separate statements with ; — each ends with set or " +
            "call and is its own all-or-nothing change and undo step; nothing runs unless every statement parses, and the first " +
            "failure stops the rest (earlier changes stay). Undoable in the editor (Ctrl+Z). Scene " +
            "edits mark the scene unsaved; edited resource files (res://….tres) are saved " +
            "to disk automatically; the receipt's last line names the files written and the scenes left unsaved. dry_run=true returns the receipt ($ref, member, old, new) without changing anything. The receipt " +
            "leaves out assignments that found the value already set; they are counted (\"N unchanged assignment(s) not listed\"). Do " +
            "exactly the change requested; a read-only member fails with readonly-member instead of being approximated. Destructive " +
            "cleanup over what a query finds (Free, DeleteResource, DeleteFolder on matches, not on paths the user named) takes two turns: list " +
            "what matches with rql-query, show the list to the user and end your turn; delete only after the user confirms in a later " +
            "message. When you map a misspelt or approximate name " +
            "to an existing node, resource or member, tell the user which one you used.\n" +
            MutateStages + MutateExamplesBlock +
            "Bulk create: range(start, end) or a list literal streams items, and call editor.CreateNode(class, {…}) / " +
            "editor.InstantiateScene(path, {…}) runs once per item ($ and $index are the item's); the options are name, parent (a node, " +
            "its path or ref(\"Node3D#…\"); the scene root by default) and Godot properties of the new node (position, rotation_degrees, " +
            "scale, mesh, visible …; local, not global_*). Every item is checked before the first node is made; all of them are one " +
            "undo step. By name, the options stay one object: call editor.CreateNode({className: \"Node3D\", options: {name: \"Pivot\"}}).\n" +
            "Object literals build values and resources (meshes, shapes, materials …, script and GDExtension Resource classes too), never " +
            "nodes (AddChild / CreateNode create those; pass an existing node by godot.find(\"Name\"), path or ref): set Position = " +
            "{x: 1, y: 2, z: 3}; set Mesh = {$type: \"BoxMesh\", Size: [1, 2, 1]} builds a new resource of a concrete class. Map entries " +
            "streamed by get write through their map: … | get colors | where Key starts-with \"Button/\" | set Value = \"#ffffff\". " +
            "Up to 200 targets per statement; for an intended bulk change of more objects pass max_targets = the match count (at most " +
            "1000): still all-or-nothing and one undo step. Nodes inside a scene " +
            "instance take property changes (saved as overrides; the instance gets Editable Children) but are removed, renamed " +
            "or moved in their own scene.\n\n" +
            QuerySyntaxShort;

        /// <summary>
        /// rql-mutate's reminder of the query part; the full language guide is in rql-query's description (sent once per
        /// request instead of twice).
        /// </summary>
        public const string QuerySyntaxShort =
            "Query part: the RQL of rql-query (full guide and the sources in its description); godot.resources(\"Texture2D\"), " +
            "godot.resource(path), godot.find(\"Name\"), ref(\"Node3D#1234\"). Stages: where, select, sort, first N, get <path>, " +
            "recurse children. Operators: == != < > and or not, contains, starts-with, $ is Node3D, cond ? a : b; conditions are " +
            "booleans (where Mesh != null, has(Mesh)). Paths a.b.c, list[0], " +
            "props[\"key\"]. Vectors/colors as \"(1, 2, 3)\" or \"#ff8800\"; enums as strings.";

        /// <summary>rql-mutate's max_targets argument (the numbers are <see cref="RqlTargetLimit"/>'s, checked by a test).</summary>
        public const string MaxTargetsDescription =
            "Most objects the set / call stage of each statement may change (default 200, at most 1000). Raise it to the match count for an intended " +
            "bulk change of more objects: the statement stays all-or-nothing and one undo step.";

        public const string SchemaDescription =
            DocsLead + "Without a type: RQL sources, functions, the installed extensions (Particles, Tilemap …), and the node classes present in " +
            "the edited scene (with counts), plus the Node members. With an extension name: its guide with examples. With a type name (e.g. \"Node3D\", \"OmniLight3D\", \"StandardMaterial3D\", \"Vector3\", \"editor\"): that " +
            "type's members (name type; ro = read-only), methods, and its Godot properties (props[\"name\"]). Use it before " +
            "querying an unfamiliar class.";
    }
}
#endif

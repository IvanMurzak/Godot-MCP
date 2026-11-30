/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#nullable enable
using System;
using com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Modules
{
    /// <summary>
    /// Godot's value types in RQL terms — the structs (Vector3, Color, Transform3D …), Variant, Godot arrays, StringName,
    /// NodePath, Rid — plus the parameter types of the addon's tools (NodeRef, ResourceRef, csharp-exec parameters, RqlValue / RqlValues) and
    /// the type blacklist.
    /// No editor API: the editor engine (<see cref="RqlGodot"/>, which finds it like any module) and the in-game runtime
    /// engine (<see cref="GodotRqlRuntime"/>) share it, so a tool argument reads the same in the editor and in a game.
    /// </summary>
    public sealed class GodotValuesModule : IRqlModule
    {
        public int Order => 0;

        public void Configure(RqlModuleContext ctx)
        {
            // Never expose native handles (garbage or a crash when read) nor plumbing members by type.
            ctx.ExcludeTypes(t => t == typeof(IntPtr) || t == typeof(UIntPtr) || t.IsPointer || t.IsFunctionPointer || t == typeof(System.Threading.CancellationToken)
                                  || t == typeof(global::Godot.Signal)
                                  || t.Namespace is "Godot.NativeInterop" or "Godot.Bridge");

            RefuseSignalAwaiterLiterals(ctx.Engine.Mutations);

            ctx.AddAdapter(new Object_Adapter())
               .AddAdapter(new Godot_GuardedMembers_Adapter())
               .AddAdapter(new Clr_Member_Adapter())
               .AddAdapter(new Clr_Assembly_Adapter())
               .AddAdapter(new Clr_Module_Adapter())
               .AddAdapter(new Clr_Delegate_Adapter());

            // Values
            ctx.AddAdapter(new Godot_Variant_Adapter())
               .AddAdapter(new Godot_Array_Adapter(ctx.Engine.Defaults))
               .AddAdapter(new Godot_Elements_Adapter(ctx.Engine.Defaults))
               .AddAdapter(new Godot_Dictionary_Adapter(ctx.Engine.Defaults))
               .AddAdapter(new Godot_ObjectList_Adapter<global::Godot.Resource>())
               .AddAdapter(new Godot_ObjectList_Adapter<global::Godot.Node>())
               .AddAdapter(new Godot_StringName_Adapter())
               .AddAdapter(new Godot_NodePath_Adapter())
               .AddAdapter(new Godot_Rid_Adapter())
               .AddAdapter(new Godot_Signal_Adapter());

            // Structs
            ctx.AddAdapter(new Godot_Vector2_Adapter())
               .AddAdapter(new Godot_Vector2I_Adapter())
               .AddAdapter(new Godot_Vector3_Adapter())
               .AddAdapter(new Godot_Vector3I_Adapter())
               .AddAdapter(new Godot_Vector4_Adapter())
               .AddAdapter(new Godot_Vector4I_Adapter())
               .AddAdapter(new Godot_Color_Adapter())
               .AddAdapter(new Godot_Quaternion_Adapter())
               .AddAdapter(new Godot_Basis_Adapter())
               .AddAdapter(new Godot_Transform2D_Adapter())
               .AddAdapter(new Godot_Transform3D_Adapter())
               .AddAdapter(new Godot_Rect2_Adapter())
               .AddAdapter(new Godot_Rect2I_Adapter())
               .AddAdapter(new Godot_Aabb_Adapter())
               .AddAdapter(new Godot_Plane_Adapter())
               .AddAdapter(new Godot_Projection_Adapter());

            // Tool parameter types
            ctx.AddAdapter(new Godot_NodeRef_Adapter())
               .AddAdapter(new Godot_ResourceRef_Adapter())
               .AddAdapter(new Godot_ScriptParameters_Adapter())
               .AddAdapter(new RqlValue_Adapter())
               .AddAdapter(new RqlValues_Adapter());
        }

        /// <summary>The advice ending the refusal of a SignalAwaiter literal.</summary>
        private const string SignalAwaiterAdvice = "its constructor connects to the signal, so only C# code creates one";

        /// <summary>
        /// RQL builds a class without a parameterless constructor through another one (ADR-0015), also while a mutation is only
        /// being planned (dry runs). SignalAwaiter is the one such class of GodotSharp whose constructor acts on the engine; a
        /// subclass runs it too. A kind or advice the host set keeps its say.
        /// </summary>
        private static void RefuseSignalAwaiterLiterals(MutationPolicy mutations)
        {
            var kind = mutations.LiteralKindOf;
            var hint = mutations.LiteralRefusalHint;
            mutations.LiteralKindOf = type => kind?.Invoke(type) ?? (IsSignalAwaiter(type) || type == typeof(global::Godot.Signal) ? LiteralKind.Engine : (LiteralKind?)null);
            mutations.LiteralRefusalHint = type => hint?.Invoke(type) ?? (IsSignalAwaiter(type) ? SignalAwaiterAdvice : type == typeof(global::Godot.Signal) ? SignalAdvice : null);
        }

        private const string SignalAdvice = "a signal is named by the node that has it (call Connect(signal, target, method))";

        private static bool IsSignalAwaiter(Type type) => typeof(global::Godot.SignalAwaiter).IsAssignableFrom(type);
    }
}

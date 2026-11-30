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
using System.Reflection;
using System.Text.Json.Nodes;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// A type, method, assembly or delegate in a result is its name: written out, its members are the runtime's whole metadata
    /// (a Type reaches its assembly, and that every type in it).
    /// </summary>
    public abstract class Clr_Name_Adapter<T> : RqlTypeAdapter<T> where T : class
    {
        protected abstract string Name(T value);

        protected sealed override JsonNode? Encode(T value, EncodeContext context) => JsonValue.Create(Name(value));

        // As a member of a class RQL writes an object without its adapter's text: the name is then all there is of it.
        protected sealed override void Members(MemberTable<T> m)
        {
            m.HideWhere(member => member.Member != null);
            m.Add<string>("name", Name);
            m.Identity("name");
        }
    }

    public sealed class Clr_Member_Adapter : Clr_Name_Adapter<MemberInfo>
    {
        protected override string Name(MemberInfo value) => Of(value);

        internal static string Of(MemberInfo member) => member is Type type ? type.FullName ?? type.Name
            : member.DeclaringType is { } declaring ? Of(declaring) + "." + member.Name : member.Name;
    }

    public sealed class Clr_Assembly_Adapter : Clr_Name_Adapter<Assembly>
    {
        protected override string Name(Assembly value) => value.GetName().Name ?? "";
    }

    public sealed class Clr_Module_Adapter : Clr_Name_Adapter<Module>
    {
        protected override string Name(Module value) => value.Name;
    }

    public sealed class Clr_Delegate_Adapter : Clr_Name_Adapter<Delegate>
    {
        protected override string Name(Delegate value) => Clr_Member_Adapter.Of(value.Method);
    }
}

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
using System.Linq;
using System.Reflection;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// Every type: members marked [Obsolete] (some of Godot's are stubs, aliases or documented as very slow to read) and
    /// [NonSerialized] fields are read only when named: never into a result, never offered in a type text. Not hidden: an adapter
    /// of the type, configured later, may name them.
    /// </summary>
    public sealed class Object_Adapter : RqlTypeAdapter<object>
    {
        protected override void Members(MemberTable<object> m) =>
            m.Untyped.ExplicitOnly(m.Untyped.Members.Where(member => member.Member is { } clr && IsLeftOut(clr)).Select(member => member.Name).ToArray());

        private static bool IsLeftOut(MemberInfo member) =>
            member.IsDefined(typeof(ObsoleteAttribute), inherit: true) || member is FieldInfo field && (field.Attributes & FieldAttributes.NotSerialized) != 0;
    }
}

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
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// Every type: members marked [Obsolete] (some of Godot's are stubs, aliases or documented as very slow to read) and
    /// [NonSerialized] fields are no RQL members: never read into a result, never offered in a type text.
    /// <c>props["…"]</c> still reaches a deprecated Godot property in the editor.
    /// </summary>
    public sealed class Object_Adapter : RqlTypeAdapter<object>
    {
        protected override void Members(MemberTable<object> m) => m.HideWhere(member => member.Member is { } clr
            && (clr.IsDefined(typeof(ObsoleteAttribute), inherit: true) || clr is FieldInfo field && (field.Attributes & FieldAttributes.NotSerialized) != 0));
    }
}

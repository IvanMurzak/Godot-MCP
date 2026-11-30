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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using com.IvanMurzak.Godot.MCP.Reflection;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// Members marked [Obsolete] (some of Godot's are stubs, aliases or documented as very slow to read) are
    /// read only when named: never into a result, never offered in a type text. Not hidden: an adapter of the type, configured
    /// later, may name them.
    /// One adapter per type that declares such members (<see cref="All"/>), never one for <c>object</c>: to McpPlugin.Rql a type with
    /// an adapter is one whose values the adapter reads and shows, so none of them would be converted off the main thread, and
    /// no text would reach a [JsonConverter] as it is.
    /// </summary>
    public sealed class ObsoleteMembers_Adapter : RqlTypeAdapter
    {
        public ObsoleteMembers_Adapter(Type target) : base(target) { }

        public override void ConfigureMembers(MemberTable members) =>
            members.ExplicitOnly(members.Members.Where(member => member.Member?.IsDefined(typeof(ObsoleteAttribute), inherit: true) == true).Select(member => member.Name).ToArray());

        /// <summary>For Godot's classes (GodotSharp's other types have no such members) and the game's types that have some.</summary>
        public static IEnumerable<RqlTypeAdapter> All(IEnumerable<Assembly> assemblies) => assemblies
            .Where(assembly => assembly == Own || !GodotAssemblyUtils.IsSkippedForDiscovery(assembly, Own))
            .SelectMany(assembly => TypeModel.LoadableTypes(assembly))
            .Where(Declares)
            .Prepend(typeof(global::Godot.GodotObject))
            .Select(type => new ObsoleteMembers_Adapter(type));

        private static Assembly Own => typeof(ObsoleteMembers_Adapter).Assembly; // the project's

        private static bool Declares(Type type)
        {
            if (type.IsEnum || type.IsInterface || typeof(global::Godot.GodotObject).IsAssignableFrom(type) || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)) return false;
            try
            {
                return type.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Any(member => member is PropertyInfo or FieldInfo && member.IsDefined(typeof(ObsoleteAttribute), inherit: false));
            }
            catch (Exception) { return false; } // a member of a type that is missing
        }
    }
}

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
using com.IvanMurzak.Godot.MCP.Data;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// ResourceRef tool arguments in RQL terms: a resource from <c>ref("Material#12")</c>, an instance id
    /// (<see cref="RefArgument"/>: a live resource, or refused), or a <c>res://</c> / <c>uid://</c> / <c>user://</c> path,
    /// which the tool loads. It has no description of its own: a tool's schema lists the members, as of any class.
    /// </summary>
    public sealed class Godot_ResourceRef_Adapter : RqlTypeAdapter
    {
        private static readonly string[] Schemes = { "res://", "uid://", "user://" };

        public Godot_ResourceRef_Adapter() : base(typeof(ResourceRef)) { }

        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = value as ResourceRef;
            reason = null;
            if (result != null) return AdapterOutcome.Ok;
            object? id = value, path = value;
            if (value == null || target != typeof(ResourceRef) || value is ObjectValue literal && !RefArgument.TryMembers(literal, ResourceRef.ResourceRefProperty.ResourcePath, out id, out path))
                return AdapterOutcome.NotHandled;
            if (value is ObjectValue && path != null) id = null; // the path has priority (ResourceRef)
            var outcome = RefArgument.TryId<global::Godot.Resource>(id, out var instanceId, out reason);
            if (outcome == AdapterOutcome.Ok) result = new ResourceRef(instanceId);
            if (outcome != AdapterOutcome.NotHandled) return outcome;
            // {resourcePath: …} says that it is a path (a relative one is the loader's to resolve); bare text must show it.
            if (path is string text && (value is ObjectValue || Schemes.Any(s => text.StartsWith(s, StringComparison.Ordinal))))
            {
                result = new ResourceRef(text);
                return AdapterOutcome.Ok;
            }
            reason = (path is string { Length: > 0 } other ? $"'{other}' is not a resource: " : "") + "give a res://, uid:// or user:// path, or ref(\"Resource#<id>\")";
            return AdapterOutcome.Failed;
        }
    }
}

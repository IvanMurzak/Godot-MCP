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
using com.IvanMurzak.Godot.MCP.Data;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// NodeRef tool arguments (script-attach-to-node, screenshot-camera, screenshot-isolated) in RQL terms: a node from
    /// <c>ref("Node3D#12")</c> / <c>godot.find("Name")</c>, an instance id (<see cref="RefArgument"/>: a live node, or refused), or text — a path below
    /// the edited scene root (or a node name), which the tool resolves. Pure-managed for text, so that is unit-tested.
    /// </summary>
    public sealed class Godot_NodeRef_Adapter : RqlTypeAdapter
    {
        public Godot_NodeRef_Adapter() : base(typeof(NodeRef)) { }

        public override string? Description =>
            "a node: ref(\"Node3D#12\") from a query, godot.find(\"Name\"), an instance id, or its path below the scene root as text (\"Level/Player\")";

        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = value as NodeRef;
            reason = null;
            if (result != null) return AdapterOutcome.Ok;
            // "Enemy#2" and "42" are node names too, unless an object has that id.
            object? id = value is string name && !RefArgument.IsLiveId(name) ? null : value, path = value;
            if (value == null || target != typeof(NodeRef) || value is ObjectValue literal && !RefArgument.TryMembers(literal, NodeRef.NodeRefProperty.Path, out id, out path))
                return AdapterOutcome.NotHandled;
            var outcome = RefArgument.TryId<global::Godot.Node>(id, out var instanceId, out reason);
            if (outcome == AdapterOutcome.Ok) result = new NodeRef(instanceId);
            if (outcome != AdapterOutcome.NotHandled) return outcome;
            if (value is ObjectValue && id != null) path = null; // an id that is none is an error, the path does not replace it
            if (path is string { Length: > 0 } text && !text.Contains("://", StringComparison.Ordinal))
            {
                result = new NodeRef(text);
                return AdapterOutcome.Ok;
            }
            reason = path is string { Length: > 0 } file ? $"'{file}' is a file path, not a node" : "give a node, its instance id or its path as text";
            return AdapterOutcome.Failed;
        }
    }
}

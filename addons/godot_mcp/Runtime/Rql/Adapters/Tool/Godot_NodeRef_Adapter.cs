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
            object? path = value;
            var literal = RefArgument.TryMembers(value, NodeRef.NodeRefProperty.Path, out var id, out var literalPath);
            if (literal)
            {
                value = id;
                path = literalPath;
            }
            var outcome = RefArgument.TryId<global::Godot.Node>(value, out var instanceId, out reason);
            if (outcome == AdapterOutcome.Ok) result = new NodeRef(instanceId);
            if (outcome != AdapterOutcome.NotHandled) return outcome;
            if (path is string { Length: > 0 } text && (!literal || value == null))
            {
                if (text.Contains("://", StringComparison.Ordinal))
                {
                    reason = $"'{text}' is a file path, not a node";
                    return AdapterOutcome.Failed;
                }
                result = new NodeRef(text);
                return AdapterOutcome.Ok;
            }
            if (!literal) return AdapterOutcome.NotHandled;
            reason = "give instanceId (the id of a node) or path (its path as text)";
            return AdapterOutcome.Failed;
        }
    }
}

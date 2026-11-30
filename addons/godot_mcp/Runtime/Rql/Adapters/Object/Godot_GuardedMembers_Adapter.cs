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
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// Members whose C# getter makes Godot print an error in an ordinary state of the object (a node out of the tree, a player that
    /// plays nothing): an object shown whole reads them all, so they answer without asking Godot then. Found by
    /// <c>scripts/crash_sweep.py</c>, which fails on a new one.
    /// </summary>
    public sealed class Godot_GuardedMembers_Adapter : RqlTypeAdapter<GodotObject>
    {
        private sealed class Guard
        {
            public Guard(Type type, string[] members, Func<GodotObject, string, bool> ready, Func<string, object?> otherwise, bool explicitOnly = false)
            {
                Type = type; Members = members; Ready = ready; Otherwise = otherwise; ExplicitOnly = explicitOnly;
            }

            public readonly bool ExplicitOnly;

            public readonly Type Type;
            public readonly string[] Members;
            /// <summary>Whether the getter may be asked.</summary>
            public readonly Func<GodotObject, string, bool> Ready;
            /// <summary>The value otherwise; throws the reason when there is none.</summary>
            public readonly Func<string, object?> Otherwise;
        }

        private static readonly Guard[] Guards =
        {
            new(typeof(Node3D), new[] { "GlobalTransform", "GlobalBasis", "GlobalPosition", "GlobalRotation", "GlobalRotationDegrees" },
                (o, _) => ((Node3D)o).IsInsideTree(), member => throw new InvalidOperationException($"{member} needs the node to be in the scene tree")),
            // A paused player keeps its position, but nothing tells it from a stopped one (Godot prints an error for that): only when named.
            new(typeof(AnimationPlayer), new[] { "CurrentAnimationLength", "CurrentAnimationPosition" },
                (o, _) => !string.IsNullOrEmpty(((AnimationPlayer)o).AssignedAnimation), member => throw new InvalidOperationException($"{member}: no animation was played"), explicitOnly: true),
            new(typeof(GpuParticles3D), new[] { "DrawPass2", "DrawPass3", "DrawPass4" },
                (o, member) => ((GpuParticles3D)o).DrawPasses > member[^1] - '1', _ => null),
            new(typeof(ENetMultiplayerPeer), new[] { "Host" },
                (o, _) => ((ENetMultiplayerPeer)o).GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Disconnected, _ => null),
        };

        protected override void Members(MemberTable<GodotObject> m)
        {
            var table = m.Untyped;
            // Godot takes a zero quaternion and makes a transform of NaN of it.
            foreach (var member in table.Members.Where(x => x.Type == typeof(Quaternion) && x.CanWrite && x.Member != null).ToList())
                table.Add(member.Name, member.Type, member.Getter, member.SetValue,
                    (_, value) => value is Quaternion q && q.LengthSquared() == 0 ? "a quaternion of length 0 is no rotation; no rotation is (0, 0, 0, 1)" : null, owning: member.Owning);
            foreach (var guard in Guards.Where(g => g.Type.IsAssignableFrom(table.Type)))
                foreach (var member in guard.Members.Select(name => table.Members.FirstOrDefault(x => x.Name == name && x.Member != null)).Where(x => x != null))
                    Replace(table, member!, guard);
        }

        private static void Replace(MemberTable table, MemberAccessor member, Guard guard)
        {
            table.Add(member.Name, member.Type,
                o => guard.Ready((GodotObject)o, member.Name) ? member.Getter(o) : guard.Otherwise(member.Name),
                member.CanWrite ? member.SetValue : null, owning: member.Owning);
            if (guard.ExplicitOnly) table.ExplicitOnly(member.Name);
        }
    }
}

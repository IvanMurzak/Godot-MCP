/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    internal static class ProbeSnapshot
    {
        public static string Views(Window root)
        {
            var output = new StringBuilder();
            void Add(Viewport view)
            {
                output.Append(view.GetPath()).Append(" size=").Append(view.GetVisibleRect().Size);
                if (view.GetCamera3D() is { } camera) output.Append(" camera3D=").Append(camera.GetPath());
                if (view.GetCamera2D() is { } camera2D) output.Append(" camera2D=").Append(camera2D.GetPath());
                output.AppendLine();
            }
            Add(root);
            foreach (Node child in root.FindChildren("*", "Viewport", true, false))
            {
                if (output.Length > 10000) { output.Append("... truncated"); break; }
                if (child is Viewport view) Add(view);
            }
            return output.ToString();
        }

        public static string Read(Node target, string properties, int depth)
        {
            string[] names = properties.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (names.Length > 16 || depth < 0 || depth > 8)
                throw new ArgumentException("Specify 0..8 levels and at most 16 property names.");
            var output = new StringBuilder();
            var pending = new Queue<(Node, int)>();
            pending.Enqueue((target, 0));
            int count = 0;
            bool truncated = false;
            while (pending.TryDequeue(out var item))
            {
                var (node, level) = item;
                if (++count > 64 || output.Length > 10000) { truncated = true; break; }
                var row = new StringBuilder();
                row.Append(node.GetPath()).Append(" ").Append(node.GetType().Name);
                if (node is Viewport view) row.Append(" size=").Append(view.GetVisibleRect().Size);
                if (node is Camera3D camera) row.Append(" current=").Append(camera.Current);
                if (node is Node3D spatial && spatial.IsInsideTree())
                    row.Append(" position=").Append(spatial.GlobalPosition);
                if (node is RigidBody3D body)
                    row.Append(" mass=").Append(body.Mass).Append(" velocity=").Append(body.LinearVelocity)
                        .Append(" angularVelocity=").Append(body.AngularVelocity)
                        .Append(" constantForce=").Append(body.ConstantForce).Append(" contacts=").Append(body.GetContactCount());
                if (node is VehicleWheel3D wheel)
                    row.Append(" rpm=").Append(wheel.GetRpm()).Append(" grip=").Append(wheel.GetSkidinfo())
                        .Append(" grounded=").Append(wheel.IsInContact()).Append(" engineForce=").Append(wheel.EngineForce);
                foreach (string name in names)
                {
                    string value;
                    try { value = ReadValue(node, name); }
                    catch (Exception) { value = "<unavailable>"; }
                    row.Append(" ").Append(name).Append("=").Append(value.Length > 160 ? value[..160] + "..." : value);
                }
                output.AppendLine(row.ToString());
                if (level >= depth) continue;
                int children = node.GetChildCount();
                for (int i = 0; i < children; i++)
                {
                    if (count + pending.Count >= 64) { truncated = true; break; }
                    pending.Enqueue((node.GetChild(i), level + 1));
                }
            }
            if (truncated) output.Append("... truncated, inspect a subtree");
            return output.ToString();
        }

        // Read only named public instance values, including non-exported C# simulation state.
        static string ReadValue(Node node, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var type = node.GetType();
            var property = type.GetProperty(name, flags);
            object? value;
            if (property?.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0)
                value = property.GetValue(node);
            else if (type.GetField(name, flags) is FieldInfo field)
                value = field.GetValue(node);
            else
                return "<unknown>";
            return value switch
            {
                null => "null",
                Node other when other.IsInsideTree() => other.GetPath().ToString(),
                Resource resource => resource.ResourcePath,
                string s => s.Replace("\n", " ").Replace("\r", " "),
                ValueType scalar => Convert.ToString(scalar, CultureInfo.InvariantCulture) ?? "",
                _ => "<" + value.GetType().Name + ">"
            };
        }
    }
}
#endif

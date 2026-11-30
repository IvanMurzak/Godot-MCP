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
using System.Collections.Generic;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Data;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness.OtherNamespace
{
    /// <summary>A game's own type that happens to be named Vector3 (no adapter).</summary>
    public struct Vector3
    {
        public double x;
        public double y;
        public double z;
    }
}

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    public enum EngineTypeMode { Walk, Run }

    public class EngineTypeHolder
    {
        public Vector3 Position;
        public Color Tint = Colors.White;
        public Vector3? Pivot;
        public Vector3[]? Path;
        public Vector3 Velocity { get; set; }
    }

    public class EngineTypeOuter
    {
        public string Name = "";
        public EngineTypeInner Inner = new EngineTypeInner();
        public List<EngineTypeInner>? Items;
        public Dictionary<string, EngineTypeInner>? ByName;
    }

    public class EngineTypeInner
    {
        public EngineTypeLeaf Leaf = new EngineTypeLeaf();
    }

    public class EngineTypeLeaf
    {
        public Vector3 At;
        public Rect2 Area;
    }

    public class EngineTypeDerived : EngineTypeHolder
    {
        public Vector2I Cell;
    }

    public class EngineTypeBox<T> { public T Value = default!; }

    public struct EngineTypePair<T> { public T First; public T Second; }

    public class EngineTypeProperty<T> { public T Value { get; set; } = default!; }

    public class EngineTypeInit<T> { public T Value { get; init; } = default!; }

    public class EngineTypeCtor<T>
    {
        public EngineTypeCtor(T value) { Value = value; }
        public T Value { get; }
    }

    public record EngineTypePositional<T>(T Value);

    public record struct EngineTypeRecordStruct<T>(T Value);

    public readonly struct EngineTypeReadonly<T>
    {
        public EngineTypeReadonly(T value) { Value = value; }
        public T Value { get; }
    }

    public record EngineTypeRecord
    {
        public Vector3 Position { get; init; }
        public Quaternion Rotation { get; init; }
    }

    public record EngineTypePositionalRecord(Vector3 Position, Color Tint);

    public class EngineTypeCtorOnly
    {
        public EngineTypeCtorOnly(Vector3 position) { Position = position; }
        public Vector3 Position { get; }
    }

    public readonly struct EngineTypeReadonlyStruct
    {
        public EngineTypeReadonlyStruct(Vector3 position) { Position = position; }
        public Vector3 Position { get; }
    }

    public class EngineTypeSeveralConstructors
    {
        public EngineTypeSeveralConstructors(Vector3 position) { What = position; }
        public EngineTypeSeveralConstructors(string name, [System.ComponentModel.Description("how many")] int count = 3) { What = name + count; }
        public EngineTypeSeveralConstructors(int id) { What = id; }
        public EngineTypeSeveralConstructors(long id) { What = id; }
        public object What { get; }
    }

    /// <summary>A class with one read-only member beside a writable one.</summary>
    public class EngineTypeReadonlyMember
    {
        public string Name = "";
        public Vector3 Fixed { get; } = new Vector3(7, 8, 9);
    }

    /// <summary>A game's own struct without an adapter.</summary>
    public struct EngineTypeSpan
    {
        public float Min;
        public float Max;
        public Vector3 At;
    }

    /// <summary>Plain programmer tools: each method takes engine types and keeps what it received.</summary>
    public static class EngineTypeTools
    {
        public static readonly object NotCalled = new object();

        /// <summary>What the last called tool received (<see cref="NotCalled"/> = no tool body ran).</summary>
        public static object? Received = NotCalled;

        static string Got(object? received)
        {
            Received = received;
            return "ok";
        }

        // Structs with an RQL adapter
        public static string TakeVector2(Vector2 value) => Got(value);
        public static string TakeVector2I(Vector2I value) => Got(value);
        public static string TakeVector3(Vector3 value) => Got(value);
        public static string TakeVector3I(Vector3I value) => Got(value);
        public static string TakeVector4(Vector4 value) => Got(value);
        public static string TakeVector4I(Vector4I value) => Got(value);
        public static string TakeColor(Color value) => Got(value);
        public static string TakeQuaternion(Quaternion value) => Got(value);
        public static string TakeBasis(Basis value) => Got(value);
        public static string TakeTransform2D(Transform2D value) => Got(value);
        public static string TakeTransform3D(Transform3D value) => Got(value);
        public static string TakeRect2(Rect2 value) => Got(value);
        public static string TakeRect2I(Rect2I value) => Got(value);
        public static string TakeAabb(Aabb value) => Got(value);
        public static string TakePlane(Plane value) => Got(value);
        public static string TakeProjection(Projection value) => Got(value);
        public static string TakeRid(Rid value) => Got(value);

        // Native-backed values with an RQL adapter (live only)
        public static string TakeStringName(StringName value) => Got(value.ToString());
        public static string TakeNodePath(NodePath value) => Got(value.ToString());
        public static string TakeVariant(Variant value) => Got(value.VariantType + ":" + value);
        public static string TakeTypedGodotArray(global::Godot.Collections.Array<Vector3> value) => Got(new List<Vector3>(value));

        // Engine types without an adapter
        public static string TakeAxis(Vector3.Axis value) => Got(value);

        // Nullable, collections, defaults, mixes
        public static string TakeNullable(Vector3? value) => Got(value);
        public static string TakeNullableDefault(Vector3? value = null) => Got(value);
        public static string TakeArray(Vector3[] value) => Got(value);
        public static string TakeList(List<Vector3> value) => Got(value);
        public static string TakeReadOnlyList(IReadOnlyList<Vector3> value) => Got(value);
        public static string TakeEnumerable(IEnumerable<Vector3> value) => Got(value);
        public static string TakeMap(Dictionary<string, Vector3> value) => Got(value);
        public static string TakeEnumMap(Dictionary<EngineTypeMode, Vector3> value) => Got(value);
        public static string TakeNested(List<Vector3[]> value) => Got(value);
        public static string TakeRectArray(Rect2[] value) => Got(value);
        public static string TakeParams(params Vector3[] value) => Got(value);
        public static string TakeDefault(Vector3 value = default) => Got(value);
        public static string TakeMixed(string name, Vector3 at, int count, Color tint, bool loud, float scale = 2f, Quaternion? rotation = null) =>
            Got(new object?[] { name, at, count, tint, loud, scale, rotation });
        public static string TakeEnumAndVector(EngineTypeMode mode, Vector3 value) => Got(new object[] { mode, value });
        public static string TakeNodeRef(NodeRef value) => Got(value.InstanceId != 0 ? "id:" + value.InstanceId : "path:" + value.Path);
        public static string TakeResourceRef(ResourceRef value) => Got(value.InstanceId != 0 ? "id:" + value.InstanceId : "path:" + value.ResourcePath);
        public static string TakeNodeAndVector(Node target, Vector3 value) => Got(new object[] { target, value });
        public static string TakeNode3DAndVector(Node3D target, Vector3? value) => Got(new object?[] { target, value });

        // Custom types
        public static string TakeHolder(EngineTypeHolder value) => Got(value);
        public static string TakeOuter(EngineTypeOuter value) => Got(value);
        public static string TakeDerived(EngineTypeDerived value) => Got(value);
        public static string TakeBox(EngineTypeBox<Vector3> value) => Got(value.Value);
        public static string TakeBoxOfList(EngineTypeBox<List<Vector3>> value) => Got(value.Value);
        public static string TakePair(EngineTypePair<Vector3> value) => Got(new object[] { value.First, value.Second });
        public static string TakeRecord(EngineTypeRecord value) => Got(new object[] { value.Position, value.Rotation });
        public static string TakePositionalRecord(EngineTypePositionalRecord value) => Got(new object[] { value.Position, value.Tint });
        public static string TakeCtorOnly(EngineTypeCtorOnly value) => Got(value.Position);
        public static string TakeReadonlyStruct(EngineTypeReadonlyStruct value) => Got(value.Position);
        public static string TakeSeveralConstructors(EngineTypeSeveralConstructors value) => Got(value.What);
        public static string TakeReadonlyMember(EngineTypeReadonlyMember value) => Got(new object[] { value.Name, value.Fixed });
        public static string TakeSpan(EngineTypeSpan value) => Got(new object[] { value.Min, value.Max, value.At });
        public static string TakeOwnVector3(OtherNamespace.Vector3 value) => Got(new object[] { value.x, value.y, value.z });
        public static string TakeBothVector3(Vector3 engine, OtherNamespace.Vector3 own) => Got(new object[] { engine, own.x, own.y, own.z });
        public static string TakeNumericsVector3(System.Numerics.Vector3 value) => Got(value);

        // Results
        public static Vector3 GiveVector3() => new Vector3(1, 2.5f, -3);
        public static List<Vector3> GiveList() => new List<Vector3> { new Vector3(1, 2, 3), new Vector3(4, 5, 6) };
        public static Rect2 GiveRect2() => new Rect2(1, 2, 3, 4);
        public static EngineTypeHolder GiveHolder() => new EngineTypeHolder { Position = new Vector3(1, 2, 3), Velocity = new Vector3(4, 5, 6) };

        public static async Task<Vector3> GiveVector3Async(Vector3 value)
        {
            await Task.Delay(5).ConfigureAwait(false);
            return value * 2;
        }

        public static async Task<List<Vector3>> GiveListAsync(Vector3[] value)
        {
            await Task.Yield();
            var result = new List<Vector3>(value);
            result.Reverse();
            return result;
        }
    }

    /// <summary>An instance tool: on a live object, and on an instance McpPlugin makes per call.</summary>
    public class EngineTypeInstanceTools
    {
        public Vector3 Offset;

        public string Move(Vector3 value)
        {
            EngineTypeTools.Received = Offset + value;
            return "ok";
        }
    }
}

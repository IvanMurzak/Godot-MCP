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
using System.IO;
using System.Text;
using com.IvanMurzak.Godot.MCP.Editor;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>Whether a save wrote a scene file to its end (<see cref="SceneFileEnd"/>): no cut of a file may pass for the whole.</summary>
    public class SceneFileEndTests
    {
        const string Nodes = @"[gd_scene load_steps=2 format=3 uid=""uid://x""]

[sub_resource type=""GDScript"" id=""1""]
script/source = ""extends Node
var a = \""[node]\"" # ] ) }
""

[node name=""Root"" type=""Node3D"" groups=[""g [node"", ""h""]]
script = SubResource(""1"")
metadata/text = ""one
[node name=\""fake\""]
b = \\""
metadata/list = [{
""k"": [1, 2]
}, ""[connection""]

[node name=""Last"" type=""Node3D"" parent="".""]
visible = false
transform = Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 5, 0, 0)
""quoted name"" = 1
";
        const string Connections = @"
[connection signal=""timeout"" from=""Last"" to=""."" method=""a""]
[connection signal=""timeout"" from=""Last"" to=""."" method=""b"" binds= [1, ""]""]]
";
        const string Editables = @"
[editable path=""Last""]
";

        static bool IsWhole(byte[] file, int nodes = 2, int connections = 0, int editables = 0, int lastProperties = 3) =>
            SceneFileEnd.IsWhole(new MemoryStream(file), nodes, connections, editables, lastProperties);

        [Theory]
        [InlineData(Nodes, 0, 0)]
        [InlineData(Nodes + Connections, 2, 0)]
        [InlineData(Nodes + Editables, 0, 1)]
        [InlineData(Nodes + Connections + Editables, 2, 1)]
        public void OnlyTheWholeTextIsWhole(string text, int connections, int editables)
        {
            var file = Encoding.UTF8.GetBytes(text.Replace("\r", ""));
            Assert.True(IsWhole(file, 2, connections, editables));
            for (var length = 0; length < file.Length; length++)
                Assert.False(IsWhole(file[..length], 2, connections, editables), $"cut to {length} of {file.Length}");
        }

        [Fact]
        public void AnotherSceneIsNotWhole()
        {
            var file = Encoding.UTF8.GetBytes(Nodes.Replace("\r", ""));
            Assert.False(IsWhole(file, nodes: 3));
            Assert.False(IsWhole(file, lastProperties: 4));
        }

        [Theory]
        [InlineData("RSRC")]
        [InlineData("RSCC")]
        public void ABinaryFileEndsWithItsMagic(string magic)
        {
            var file = Encoding.ASCII.GetBytes(magic + new string('x', 40) + magic);
            Assert.True(IsWhole(file));
            for (var length = 0; length < file.Length; length++)
                Assert.False(IsWhole(file[..length]), $"cut to {length}");
        }
    }
}

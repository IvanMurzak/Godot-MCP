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
using System.Text.Json.Nodes;
using Rql.Execution;

namespace GameOfTheHarness
{
    /// <summary>A game's value with no members RQL could write.</summary>
    public sealed class Duration
    {
        public Duration(int minutes) { Minutes = minutes; }
        internal int Minutes { get; }
        public override bool Equals(object? other) => other is Duration d && d.Minutes == Minutes;
        public override int GetHashCode() => Minutes;
    }

    /// <summary>A game's own adapter, in a game's own module: found in the editor and in the running game.</summary>
    public sealed class DurationAdapter : RqlTypeAdapter<Duration>
    {
        public override string Description => "Duration: write as \"5m\"";

        protected override JsonNode? Encode(Duration value, EncodeContext context) => JsonValue.Create(value.Minutes + "m");

        public override AdapterOutcome TryCoerce(object? value, System.Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = null;
            reason = "a duration is written as \"5m\"";
            if (!(value is string text) || !text.EndsWith("m") || !int.TryParse(text[..^1], out var minutes)) return AdapterOutcome.Failed;
            result = new Duration(minutes);
            return AdapterOutcome.Ok;
        }
    }

    public sealed class GameModule : IRqlModule
    {
        public int Order => 100;

        public void Configure(RqlModuleContext ctx) => ctx.AddAdapter(new DurationAdapter());
    }
}

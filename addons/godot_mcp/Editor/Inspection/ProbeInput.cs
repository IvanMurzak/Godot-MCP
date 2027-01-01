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
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    internal sealed class ProbeInput
    {
        readonly Queue<(HashSet<string> Keys, int Ticks)> _steps = new();
        readonly HashSet<string> _held = new();
        int _left;

        // Parse and validate the entire sequence before changing any game input.
        public void Start(string sequence)
        {
            var plan = new List<(HashSet<string>, int)>();
            int total = 0;
            foreach (var step in sequence.Split(','))
            {
                var pair = step.Trim().Split(':');
                if (pair.Length != 2 || !int.TryParse(pair[1], out int ticks) || ticks < 1 ||
                    ticks > 600 || (total += ticks) > 600 || plan.Count >= 64)
                    throw new ArgumentException("Expected W:30,W+D:10,none:5. Maximum 64 steps and 600 physics ticks.");
                var keys = new HashSet<string>();
                if (pair[0] != "none")
                {
                    foreach (string token in pair[0].Split('+'))
                    {
                        var key = token.Trim();
                        if (key.Length == 0 || (key.StartsWith('@') ? !InputMap.HasAction(key[1..]) :
                            !Enum.TryParse<Key>(key, false, out var code) || !Enum.IsDefined(code) ||
                            code == Key.None || code.ToString() != key))
                            throw new ArgumentException("Unknown key or @action: " + key);
                        keys.Add(key);
                    }
                }
                plan.Add((keys, ticks));
            }
            foreach (var step in plan) _steps.Enqueue(step);
        }

        public bool Step()
        {
            if (_left > 0) { _left--; return false; }
            if (!_steps.TryDequeue(out var next)) { Release(); return true; }
            foreach (var key in new List<string>(_held))
                if (!next.Keys.Contains(key)) { Send(key, false); _held.Remove(key); }
            foreach (var key in next.Keys)
            {
                if (_held.Contains(key)) continue;
                bool down = key.StartsWith('@') ? Input.IsActionPressed(key[1..]) :
                    Input.IsPhysicalKeyPressed(Enum.Parse<Key>(key));
                if (down) throw new InvalidOperationException(key + " is already held.");
                _held.Add(key);
                Send(key, true);
            }
            _left = next.Ticks - 1;
            return false;
        }

        static void Send(string key, bool down)
        {
            if (key.StartsWith('@'))
            {
                if (down) Input.ActionPress(key[1..]);
                else Input.ActionRelease(key[1..]);
                return;
            }
            var code = Enum.Parse<Key>(key);
            using var evt = new InputEventKey { Keycode = code, PhysicalKeycode = code, Pressed = down,
                Location = KeyLocation.Left };
            Input.ParseInputEvent(evt);
        }

        public void Release()
        {
            foreach (var key in _held) Send(key, false);
            _held.Clear();
            _steps.Clear();
            _left = 0;
        }
    }
}
#endif

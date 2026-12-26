/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS || GODOT_MCP_UNIT_TESTS
namespace com.IvanMurzak.Godot.MCP.Connection
{
    internal sealed class LocalServerRetry
    {
        double _remaining;
        int _delay = 5;
        bool _paused;

        public void Pause(bool paused)
        {
            _paused = paused;
            _remaining = 0;
            _delay = 5;
        }

        public bool Tick(double elapsed, GodotMcpServerStatus status, bool connected)
        {
            if (_paused) return false;
            if (connected || status == GodotMcpServerStatus.Running)
            {
                _remaining = 2;
                _delay = 5;
                return false;
            }
            if (status != GodotMcpServerStatus.Stopped || (_remaining -= elapsed) > 0)
                return false;
            _remaining = _delay;
            _delay = System.Math.Min(60, _delay * 2);
            return true;
        }
    }
}
#endif

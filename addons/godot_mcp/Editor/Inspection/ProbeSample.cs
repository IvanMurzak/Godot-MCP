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
using System.Linq;
using Godot;
using Monitor = Godot.Performance.Monitor;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    internal sealed class ProbeSample
    {
        readonly Node? _node;
        readonly double[] _ms;
        int _frames, _ticks;
        double _process, _physics, _calls, _primitives, _renderSetup;
        readonly ulong _start = Time.GetTicksMsec();
        float _force, _speed;
        Vector3 _lastVelocity;
        ulong _last;

        public ProbeSample(Node? node, int frames)
        {
            if (frames < 2 || frames > 300) throw new ArgumentException("Sample 2..300 frames.");
            _node = node;
            _ms = new double[frames];
        }

        public void Physics(double delta)
        {
            if (_node is not RigidBody3D body || !GodotObject.IsInstanceValid(body) || delta <= 0) return;
            var velocity = body.LinearVelocity;
            _speed = Math.Max(_speed, velocity.Length());
            if (_ticks++ > 0)
                _force = Math.Max(_force, body.Mass * velocity.DistanceTo(_lastVelocity) / (float)delta);
            _lastVelocity = velocity;
        }

        public string? Frame()
        {
            if (Time.GetTicksMsec() - _start > 25000) throw new TimeoutException("Sample timed out before enough frames arrived.");
            ulong now = Time.GetTicksUsec();
            if (_last == 0) { _last = now; return null; }
            if (_node != null && !GodotObject.IsInstanceValid(_node))
                throw new InvalidOperationException("Sampled node was freed.");
            _ms[_frames++] = (now - _last) / 1000.0;
            _last = now;
            _process += Performance.GetMonitor(Monitor.TimeProcess) * 1000;
            _physics += Performance.GetMonitor(Monitor.TimePhysicsProcess) * 1000;
            _calls += Performance.GetMonitor(Monitor.RenderTotalDrawCallsInFrame);
            _renderSetup += RenderingServer.GetFrameSetupTimeCpu();
            _primitives += Performance.GetMonitor(Monitor.RenderTotalPrimitivesInFrame);
            if (_frames != _ms.Length) return null;
            Array.Sort(_ms);
            int p95 = (int)Math.Ceiling(_frames * .95) - 1;
            var report = FormattableString.Invariant(
                $"frames={_frames} meanMs={_ms.Average():F2} p95Ms={_ms[p95]:F2} maxMs={_ms[^1]:F2} processMonitorMs={_process/_frames:F2} physicsMonitorMs={_physics/_frames:F2} drawCalls={_calls/_frames:F1} primitives={_primitives/_frames:F0} renderSetupCpuMs={_renderSetup/_frames:F2} videoBytes={Performance.GetMonitor(Monitor.RenderVideoMemUsed):F0}");
            if (_ticks > 1)
                report += FormattableString.Invariant($" physicsTicks={_ticks} peakSpeed={_speed:F2} peakEstimatedNetForce={_force:F1}");
            return _node == null ? report : report + "\n" + ProbeSnapshot.Read(_node, "", 0);
        }
    }
}
#endif

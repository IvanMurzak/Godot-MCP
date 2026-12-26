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
using Godot;
using Array = Godot.Collections.Array;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    public partial class ProbeAgent : Node
    {
        const string Channel = "godot_mcp_probe";
        readonly ProbeInput _input = new();
        ProbeSample? _sample;
        ProbeCapture? _capture;
        int _inputId, _sampleId, _captureId;
        bool _registered;

        public override void _Ready()
        {
            ProcessMode = ProcessModeEnum.Always;
            ProcessPriority = -100;
            ProcessPhysicsPriority = -100;
            if (EngineDebugger.HasCapture(Channel)) { QueueFree(); return; }
            EngineDebugger.RegisterMessageCapture(Channel, Callable.From<string, Array, bool>(Receive));
            _registered = true;
        }

        static void Reply(int id, bool ok, string text)
        {
            if (EngineDebugger.IsActive())
                EngineDebugger.SendMessage(Channel + ":reply", new Array { id, ok, text });
        }

        bool Receive(string message, Array data)
        {
            if (message != "request" || data.Count != 6) return false;
            int id = data[0].AsInt32();
            try
            {
                string path = data[2].AsString(), options = data[3].AsString();
                int count = data[4].AsInt32();
                if (path.Length > 1024 || options.Length > 2048) throw new ArgumentException("Request too long.");
                Node Target() => GetNodeOrNull(path) ?? throw new ArgumentException("No live node at " + path);
                switch (data[1].AsString())
                {
                    case "views":
                        Reply(id, true, ProbeSnapshot.Views(GetTree().Root));
                        break;
                    case "inspect":
                        Reply(id, true, ProbeSnapshot.Read(Target(), options, count));
                        break;
                    case "input":
                        if (options == "cancel")
                        {
                            _input.Release();
                            if (_inputId != 0) Reply(_inputId, false, "Cancelled");
                            _inputId = 0;
                            Reply(id, true, "Released");
                            break;
                        }
                        if (_inputId != 0) throw new InvalidOperationException("Input in progress. Cancel first.");
                        _input.Start(options);
                        _inputId = id;
                        break;
                    case "sample":
                        if (_sample != null) throw new InvalidOperationException("Sample in progress.");
                        _sample = new ProbeSample(path == "" ? null : Target(), count);
                        _sampleId = id;
                        break;
                    case "capture":
                        if (_capture != null) throw new InvalidOperationException("Capture in progress.");
                        _capture = new ProbeCapture(Target(), count, data[5].AsInt32());
                        _captureId = id;
                        RenderingServer.FramePostDraw += AfterDraw;
                        break;
                    default: throw new ArgumentException("Unknown operation.");
                }
            }
            catch (Exception ex) { Reply(id, false, ex.Message); }
            return true;
        }

        public override void _PhysicsProcess(double delta)
        {
            if (_inputId != 0)
            {
                try
                {
                    if (_input.Step())
                    {
                        Reply(_inputId, true, "Input complete");
                        _inputId = 0;
                    }
                }
                catch (Exception ex)
                {
                    _input.Release();
                    Reply(_inputId, false, ex.Message);
                    _inputId = 0;
                }
            }
            _sample?.Physics(delta);
        }

        public override void _Process(double delta)
        {
            if (_sample != null)
            {
                try
                {
                    string? result = _sample.Frame();
                    if (result != null)
                    {
                        Reply(_sampleId, true, result);
                        _sample = null;
                    }
                }
                catch (Exception ex) { Reply(_sampleId, false, ex.Message); _sample = null; }
            }
            if (_capture?.TimedOut == true) EndCapture(false, "No rendered frames before timeout.");
            if (!EngineDebugger.IsActive()) QueueFree();
        }

        void AfterDraw()
        {
            if (_capture == null) return;
            try
            {
                var result = _capture.Frame();
                if (result != null) EndCapture(true, result);
            }
            catch (Exception ex) { EndCapture(false, ex.Message); }
        }

        void EndCapture(bool ok, string result)
        {
            RenderingServer.FramePostDraw -= AfterDraw;
            _capture?.Dispose();
            _capture = null;
            Reply(_captureId, ok, result);
        }

        public override void _ExitTree()
        {
            if (_registered) EngineDebugger.UnregisterMessageCapture(Channel);
            _input.Release();
            if (_capture != null) EndCapture(false, "Game stopped");
        }
    }
}
#endif

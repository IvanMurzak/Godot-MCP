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
using System.IO;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    // FramePostDraw reads the already rendered view, including a split-screen SubViewport.
    internal sealed class ProbeCapture : IDisposable
    {
        readonly Viewport _view;
        readonly int _seconds, _fps;
        readonly ulong _created = Time.GetTicksMsec();
        readonly List<byte[]> _frames = new();
        AudioEffectRecord? _record;
        ulong _start;
        int _width, _height;
        public bool TimedOut => Time.GetTicksMsec() - _created > 10000;

        public ProbeCapture(Node target, int seconds, int fps)
        {
            if (seconds < 0 || seconds > 5 || fps < 1 || fps > 24)
                throw new ArgumentException("Use 0..5 seconds and 1..24 fps.");
            if (DisplayServer.GetName() == "headless")
                throw new InvalidOperationException("A rendered game window is required.");
            _view = target switch
            {
                Viewport viewport => viewport,
                Camera3D camera when camera.Current => camera.GetViewport(),
                Camera2D camera when camera.IsCurrent() => camera.GetViewport(),
                _ => throw new ArgumentException("Select a Viewport or its current camera.")
            };
            _seconds = seconds;
            _fps = fps;
        }

        public string? Frame()
        {
            if (!GodotObject.IsInstanceValid(_view)) throw new InvalidOperationException("Viewport closed.");
            ulong now = Time.GetTicksMsec();
            if (_frames.Count == 0)
            {
                _start = now;
                if (_seconds > 0)
                {
                    _record = new AudioEffectRecord { Format = AudioStreamWav.FormatEnum.Format16Bits };
                    AudioServer.AddBusEffect(0, _record);
                    _record.SetRecordingActive(true);
                }
            }
            int index = (int)((now - _start) * (ulong)_fps / 1000);
            if (_seconds > 0 && index >= _seconds * _fps)
            {
                while (_frames.Count < _seconds * _fps) _frames.Add(_frames[^1]);
                _record!.SetRecordingActive(false);
                using var sound = _record.GetRecording();
                if (sound == null || !sound.Stereo || sound.Data.Length == 0)
                    throw new InvalidOperationException("Game audio unavailable.");
                string movie = NewPath(".avi");
                using var output = File.Open(movie, FileMode.CreateNew, System.IO.FileAccess.Write);
                ProbeMovie.Write(output, _frames, _fps, _width, _height, sound.Data, sound.MixRate);
                return movie;
            }
            if (index < _frames.Count) return null;
            using var image = _view.GetTexture().GetImage();
            if (image == null || image.IsEmpty()) throw new InvalidOperationException("Viewport has no rendered image.");
            if (_seconds == 0)
            {
                string still = NewPath(".png");
                using var output = File.Open(still, FileMode.CreateNew, System.IO.FileAccess.Write);
                output.Write(image.SavePngToBuffer());
                return still;
            }
            if (_frames.Count == 0)
            {
                double scale = Math.Min(1, Math.Min(960.0 / image.GetWidth(), 540.0 / image.GetHeight()));
                _width = Math.Max(2, (int)(image.GetWidth() * scale) & ~1);
                _height = Math.Max(2, (int)(image.GetHeight() * scale) & ~1);
            }
            if (image.GetWidth() != _width || image.GetHeight() != _height) image.Resize(_width, _height);
            while (_frames.Count < index) _frames.Add(_frames[^1]);
            _frames.Add(image.SaveJpgToBuffer(.84f));
            return null;
        }

        static string NewPath(string extension)
        {
            string folder = ProjectSettings.GlobalizePath("user://godot-mcp");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, Guid.NewGuid().ToString("N") + extension).Replace('\\', '/');
        }

        public void Dispose()
        {
            if (_record == null) return;
            if (_record.IsRecordingActive()) _record.SetRecordingActive(false);
            for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; --i)
                if (AudioServer.GetBusEffect(0, i) == _record) AudioServer.RemoveBusEffect(0, i);
            _record.Dispose();
            _record = null;
        }
    }
}
#endif

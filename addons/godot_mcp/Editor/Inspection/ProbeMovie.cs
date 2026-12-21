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
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    // Short RIFF AVI captures. Godot already encodes JPEG and stereo PCM. No external encoder.
    internal static class ProbeMovie
    {
        public static void Write(Stream stream, IReadOnlyList<byte[]> frames, int fps, int width, int height,
            byte[] pcm, int rate)
        {
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            var index = new List<(string type, int offset, int size)>();
            void Tag(string name) => writer.Write(Encoding.ASCII.GetBytes(name));
            void Ints(params int[] values) { foreach (int value in values) writer.Write(value); }
            void Chunk(string tag, Action data)
            {
                Tag(tag);
                long lengthAt = stream.Position;
                writer.Write(0);
                data();
                long end = stream.Position;
                int length = checked((int)(end - lengthAt - 4));
                stream.Position = lengthAt;
                writer.Write(length);
                stream.Position = end;
                if ((length & 1) != 0) writer.Write((byte)0);
            }

            int videoBuffer = frames.Max(f => f.Length);
            int samples = frames.Count * rate / fps;
            // Align the last block to the video duration, padding a partial audio buffer with silence.
            Array.Resize(ref pcm, samples * 4);
            void Header(bool video)
            {
                Tag("strl");
                Chunk("strh", () =>
                {
                    Tag(video ? "vids" : "auds");
                    if (video) Tag("MJPG"); else writer.Write(0);
                    Ints(0, 0, 0, 1, video ? fps : rate, 0, video ? frames.Count : samples,
                        video ? videoBuffer : (rate / fps + 1) * 4, -1, video ? 0 : 4, 0);
                    writer.Write((short)(video ? width : 0));
                    writer.Write((short)(video ? height : 0));
                });
                Chunk("strf", () =>
                {
                    if (video)
                    {
                        Ints(40, width, height, 1 | (24 << 16));
                        Tag("MJPG");
                        Ints(width * height * 3, 0, 0, 0, 0);
                    }
                    else Ints(1 | (2 << 16), rate, rate * 4, 4 | (16 << 16));
                });
            }

            Chunk("RIFF", () =>
            {
                Tag("AVI ");
                Chunk("LIST", () =>
                {
                    Tag("hdrl");
                    Chunk("avih", () => Ints(1000000 / fps, videoBuffer * fps + rate * 4, 0, 0x10,
                        frames.Count, 0, 2, videoBuffer, width, height, 0, 0, 0, 0));
                    Chunk("LIST", () => Header(true));
                    Chunk("LIST", () => Header(false));
                });
                Chunk("LIST", () =>
                {
                    long start = stream.Position;
                    Tag("movi");
                    for (int i = 0; i < frames.Count; i++)
                    {
                        byte[] frame = frames[i];
                        index.Add(("00dc", (int)(stream.Position - start), frame.Length));
                        Chunk("00dc", () => writer.Write(frame));
                        int from = i * rate / fps * 4;
                        int size = (i + 1) * rate / fps * 4 - from;
                        index.Add(("01wb", (int)(stream.Position - start), size));
                        Chunk("01wb", () => writer.Write(pcm, from, size));
                    }
                });
                Chunk("idx1", () =>
                {
                    foreach (var item in index)
                    {
                        Tag(item.type);
                        Ints(0x10, item.offset, item.size);
                    }
                });
            });
        }
    }
}
#endif

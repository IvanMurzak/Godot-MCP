/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
using System;
using System.IO;
using System.Text;
using com.IvanMurzak.Godot.MCP.Editor.Inspection;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    public class ProbeMovieTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(23)]
        [InlineData(24)]
        public void IndexAndStereoSamplesAlignEvenWithOddChunks(int fps)
        {
            const int rate = 44100;
            using var output = new MemoryStream();
            var frames = new byte[fps][];
            for (int i = 0; i < fps; i++) frames[i] = new byte[] { 1, 2, (byte)i };
            ProbeMovie.Write(output, frames, fps, 320, 240, new byte[] { 42, 1, 2, 3 }, rate);
            byte[] bytes = output.ToArray();
            string tags = Encoding.ASCII.GetString(bytes);
            Assert.StartsWith("RIFF", tags);
            Assert.Equal(bytes.Length - 8, BitConverter.ToInt32(bytes, 4));
            Assert.Contains("AVI ", tags);
            Assert.Contains("vidsMJPG", tags);
            Assert.Contains("auds", tags);
            int start = tags.IndexOf("movi", StringComparison.Ordinal);
            int index = tags.IndexOf("idx1", StringComparison.Ordinal);
            Assert.Equal(32 * fps, BitConverter.ToInt32(bytes, index + 4));
            Assert.Equal(bytes.Length, index + 8 + fps * 32);
            int audioLength = 0;
            for (int i = 0; i < fps * 2; i++)
            {
                int entry = index + 8 + i * 16;
                int pos = start + BitConverter.ToInt32(bytes, entry + 8);
                int size = BitConverter.ToInt32(bytes, entry + 12);
                Assert.Equal(0, pos % 2);
                Assert.Equal(tags.Substring(entry, 4), tags.Substring(pos, 4));
                Assert.Equal(size, BitConverter.ToInt32(bytes, pos + 4));
                if (i % 2 == 0)
                {
                    Assert.Equal("00dc", tags.Substring(pos, 4));
                    Assert.Equal(3, size);
                    Assert.Equal(i / 2, bytes[pos + 10]);
                }
                else
                {
                    Assert.Equal("01wb", tags.Substring(pos, 4));
                    Assert.Equal(0, size % 4);
                    if (i == 1) Assert.Equal(42, bytes[pos + 8]);
                    audioLength += size;
                }
            }
            Assert.Equal(rate * 4, audioLength);
        }
    }
}

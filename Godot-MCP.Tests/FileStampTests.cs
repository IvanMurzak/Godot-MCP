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
using System;
using System.IO;
using com.IvanMurzak.Godot.MCP.Editor;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>Whether a save wrote its file (<see cref="FileStamp"/>), whatever the file system's clock says.</summary>
    public sealed class FileStampTests : IDisposable
    {
        static readonly DateTime Tick = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        readonly string _file = Path.GetTempFileName();

        public void Dispose() => File.Delete(_file);

        void Write(string text, DateTime written)
        {
            File.WriteAllText(_file, text);
            File.SetLastWriteTimeUtc(_file, written);
        }

        [Theory]
        [InlineData(1)] // less than a second later
        [InlineData(-3_600_000)] // a clock that was set back
        public void AnotherTimeIsAWrite(int milliseconds)
        {
            Write("same", Tick);
            var before = FileStamp.Of(_file, withContent: false);
            Assert.False(before.IsReplacedBy(_file));
            Write("same", Tick.AddMilliseconds(milliseconds));
            Assert.True(before.IsReplacedBy(_file));
        }

        [Fact]
        public void WithinOneTickTheContentDecides()
        {
            Write("x = 1", Tick);
            var before = FileStamp.Of(_file, withContent: true);
            Write("x = 1", Tick);
            Assert.False(before.IsReplacedBy(_file));
            Write("x = 2", Tick);
            Assert.True(before.IsReplacedBy(_file));
            Assert.False(FileStamp.Of(_file, withContent: false).IsReplacedBy(_file));
        }

        [Fact]
        public void ALinkStandsForItsTarget()
        {
            Write("x = 1", Tick);
            var link = _file + ".link";
            try { File.CreateSymbolicLink(link, _file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // Windows without the right to
            try
            {
                var before = FileStamp.Of(link, withContent: false);
                Assert.False(before.IsReplacedBy(link));
                Write("x = 1", Tick.AddSeconds(1));
                Assert.True(before.IsReplacedBy(link));
            }
            finally { File.Delete(link); }
        }

        [Fact]
        public void AMissingFile()
        {
            var missing = _file + ".none";
            Assert.False(FileStamp.Of(missing, withContent: true).IsReplacedBy(missing));
            Assert.True(FileStamp.Of(missing, withContent: true).IsReplacedBy(_file));
        }
    }
}

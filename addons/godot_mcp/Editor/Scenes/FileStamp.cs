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
using System.Security.Cryptography;

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// A file as it was before a write, to tell whether the write replaced it. Compared with the file itself, never with the
    /// system clock: a file server's clock can be off by any amount, and some file systems count whole seconds.
    /// </summary>
    internal readonly struct FileStamp
    {
        readonly DateTime _written;
        readonly long _length;
        readonly byte[]? _hash;

        FileStamp(DateTime written, long length, byte[]? hash) { _written = written; _length = length; _hash = hash; }

        /// <param name="withContent">Keep the content's hash too, for a write within one tick of the file system's clock.</param>
        internal static FileStamp Of(string file, bool withContent)
        {
            var info = new FileInfo(file);
            if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target) info = target; // Godot writes the target
            return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length, withContent ? Hash(file) : null) : new FileStamp(default, -1, null);
        }

        /// <summary>Whether <paramref name="file"/> has been written since; false also when the write left the same bytes and time.</summary>
        internal bool IsReplacedBy(string file)
        {
            var now = Of(file, withContent: false);
            if (now._length < 0) return false;
            if (now._written != _written || now._length != _length) return true;
            return _hash != null && !_hash.AsSpan().SequenceEqual(Hash(file));
        }

        static byte[] Hash(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sha = SHA256.Create();
            return sha.ComputeHash(stream);
        }
    }
}

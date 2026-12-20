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
using System.IO;
using System.Text;

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// Whether a scene file was written to its end. A write that broke off leaves the beginning of the file, so it is whole when its
    /// last entry is there. Pure: bytes in, no Godot.
    /// </summary>
    internal static class SceneFileEnd
    {
        internal static bool IsWhole(Stream file, int nodes, int connections, int editables, int lastProperties)
        {
            var magic = new byte[4];
            if (file.Length < 2 * magic.Length) return false;
            ReadAll(file, magic);
            if (Encoding.ASCII.GetString(magic) is "RSRC" or "RSCC") // binary, plain or compressed: the magic is written again at the end
            {
                var end = new byte[4];
                file.Seek(-end.Length, SeekOrigin.End);
                ReadAll(file, end);
                return file.Length > 4 * magic.Length && Encoding.ASCII.GetString(end) == Encoding.ASCII.GetString(magic);
            }
            file.Seek(0, SeekOrigin.Begin);
            return IsWholeText(file, nodes, connections, editables, lastProperties);
        }

        static void ReadAll(Stream file, byte[] buffer)
        {
            for (var read = 0; read < buffer.Length;)
            {
                var count = file.Read(buffer, read, buffer.Length - read);
                if (count == 0) return;
                read += count;
            }
        }

        // The text form: sections "[node …]", "[connection …]", "[editable …]" in this order, each "name = value" of a node on lines
        // after it. Brackets in strings do not count, and a value can span lines inside brackets or a string.
        static bool IsWholeText(Stream file, int nodes, int connections, int editables, int lastProperties)
        {
            int foundNodes = 0, foundConnections = 0, foundEditables = 0, properties = 0, depth = 0;
            bool inString = false, escaped = false, lineIsEmpty = true, lineHasName = false;
            var tag = new StringBuilder();
            var readsTag = false;
            var last = 0;
            var buffer = new byte[1 << 16];
            for (int count; (count = file.Read(buffer, 0, buffer.Length)) > 0;)
                for (var i = 0; i < count; i++)
                {
                    var c = (char)buffer[i];
                    last = c;
                    if (inString)
                    {
                        if (escaped) escaped = false;
                        else if (c == '\\') escaped = true;
                        else if (c == '"') inString = false;
                        continue;
                    }
                    if (readsTag)
                    {
                        if (c >= 'a' && c <= 'z' || c == '_')
                        {
                            tag.Append(c);
                            continue;
                        }
                        readsTag = false;
                        switch (tag.ToString())
                        {
                            case "node": foundNodes++; properties = 0; break;
                            case "connection": foundConnections++; break;
                            case "editable": foundEditables++; break;
                        }
                    }
                    switch (c)
                    {
                        case '"': inString = true; break;
                        case '[':
                            if (depth++ == 0 && lineIsEmpty)
                            {
                                readsTag = true;
                                tag.Clear();
                            }
                            break;
                        case '(': case '{': depth++; break;
                        case ']': case ')': case '}': depth--; break;
                        case '=' when depth == 0 && !lineHasName:
                            lineHasName = true;
                            properties++;
                            break;
                        case '\n' when depth == 0:
                            lineIsEmpty = true;
                            lineHasName = false;
                            continue;
                    }
                    lineIsEmpty = false;
                }
            return !inString && depth == 0 && last == '\n' && foundNodes == nodes && foundConnections == connections
                && foundEditables == editables && properties == lastProperties;
        }
    }
}

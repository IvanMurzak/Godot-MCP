/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
using com.IvanMurzak.Godot.MCP.Connection;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    public class LocalServerRetryTests
    {
        [Fact]
        public void RespectsExistingServerManualStopAndBackoff()
        {
            var policy = new LocalServerRetry();
            const GodotMcpServerStatus stopped = GodotMcpServerStatus.Stopped;
            Assert.True(policy.Tick(.5, stopped, false));
            Assert.False(policy.Tick(4, stopped, false));
            Assert.True(policy.Tick(1, stopped, false));
            Assert.False(policy.Tick(9, stopped, false));
            Assert.False(policy.Tick(30, GodotMcpServerStatus.Starting, false));
            Assert.False(policy.Tick(30, GodotMcpServerStatus.Running, false));
            Assert.False(policy.Tick(30, stopped, true));
            Assert.True(policy.Tick(2, stopped, false));
            policy.Pause(true);
            Assert.False(policy.Tick(300, stopped, false));
            policy.Pause(false);
            Assert.True(policy.Tick(.5, stopped, false));
        }
    }
}

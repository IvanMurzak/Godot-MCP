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
using com.IvanMurzak.Godot.MCP.Editor;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// When a scene counts as unsaved (<see cref="SceneHistoryState"/>): a wrong "no unsaved changes" loses a user's work, so
    /// "false" needs both Godot's flag and a history followed since the scene equalled its file. The signals are replayed in
    /// the order real editors emit them.
    /// </summary>
    public class SceneHistoryStateTests
    {
        static readonly Func<bool> NotMarked = () => false;

        static void Commit(SceneHistoryState s, ulong version)
        {
            s.VersionChanged();
            s.CommittedOrCleared(version, 1, NotMarked);
        }

        static void UndoOrRedo(SceneHistoryState s, ulong version)
        {
            s.VersionChanged();
            s.UndoneOrRedone(version);
        }

        static bool? Dirty(SceneHistoryState s, bool? godotSays = false) => SceneHistoryState.IsDirty(s, s.Version, godotSays);

        [Fact]
        public void FollowsChangesUndoAndSaves()
        {
            var s = new SceneHistoryState(1, known: true);
            Assert.False(Dirty(s));
            Commit(s, 2);
            Assert.True(Dirty(s)); // also before Godot's tab shows it
            UndoOrRedo(s, 1);
            Assert.False(Dirty(s));
            UndoOrRedo(s, 2);
            s.Saved(2);
            Assert.False(Dirty(s));
            UndoOrRedo(s, 1);
            Assert.True(Dirty(s));
            UndoOrRedo(s, 2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void ChangeAfterUndoingPastTheSaveIsUnsaved()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.Saved(2);
            UndoOrRedo(s, 1);
            Commit(s, 2); // the saved version number again, with other content
            Assert.True(Dirty(s));
            s.Saved(2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void ChangeMergedIntoTheSavedActionIsUnsaved()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.Saved(2);
            Commit(s, 2);
            Assert.True(Dirty(s));
        }

        [Fact]
        public void ClearingTheHistoryOfAChangedSceneKeepsItUnsaved()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.CommittedOrCleared(2, 0, NotMarked);
            Assert.True(Dirty(s));

            var marked = new SceneHistoryState(1, known: true); // marked by a plugin, without an action
            marked.CommittedOrCleared(1, 0, () => true);
            Assert.True(Dirty(marked));

            var saved = new SceneHistoryState(1, known: true);
            Commit(saved, 2);
            saved.Saved(2);
            saved.CommittedOrCleared(2, 0, NotMarked);
            Assert.False(Dirty(saved));
        }

        [Fact]
        public void ClearingEveryHistoryKeepsACleanSceneClean()
        {
            var s = new SceneHistoryState(1, known: true); // a shader's tab was closed: the histories are cleared with a new version
            s.VersionChanged();
            s.CommittedOrCleared(2, 0, NotMarked);
            Assert.False(Dirty(s));
            Commit(s, 3);
            s.VersionChanged();
            s.CommittedOrCleared(4, 0, NotMarked);
            Assert.True(Dirty(s));
        }

        [Fact]
        public void AChangeOutsideTheHistoryLastsUntilTheSave()
        {
            var s = new SceneHistoryState(1, known: true);
            s.Lose();
            Assert.True(Dirty(s));
            s.Saved(1);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void AnotherScenesSignalsChangeNothing()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.Saved(2);
            s.CommittedOrCleared(2, 1, () => true);
            s.UndoneOrRedone(2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void AHistoryNobodyFollowedIsUnknown()
        {
            Assert.Null(SceneHistoryState.IsDirty(null, 0, false));
            var s = new SceneHistoryState(3, known: false);
            Assert.Null(Dirty(s));
            Assert.True(Dirty(s, godotSays: true));
            Assert.Null(Dirty(new SceneHistoryState(1, known: true), godotSays: null));
            UndoOrRedo(s, 1); // not a proof: a built-in text is not in the history
            Assert.Null(Dirty(s));
            Assert.Null(Dirty(new SceneHistoryState(1, known: false)));
            s.Saved(1);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void ADoubtLastsUntilTheSave()
        {
            var s = new SceneHistoryState(1, known: true);
            s.Doubt();
            Assert.Null(Dirty(s));
            Commit(s, 2);
            Assert.Null(Dirty(s));
            s.Saved(2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void ACommitAfterASaveThatIsReportedLateIsUnsaved()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.VersionChanged(); // the next action is already in the history when the Save As of version 2 is matched to its scene
            s.Saved(2);
            s.CommittedOrCleared(3, 2, NotMarked);
            Assert.True(Dirty(s));
            UndoOrRedo(s, 2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void AChangeWhoseKindIsNotKnownYetIsNotClean()
        {
            var s = new SceneHistoryState(1, known: true);
            s.VersionChanged();
            Assert.Null(Dirty(s));
        }

        [Fact]
        public void ASaveEndsAChangeWhoseKindNobodyTold()
        {
            var s = new SceneHistoryState(1, known: true);
            s.VersionChanged(); // committed on the UndoRedo itself
            s.Settle();
            s.Saved(2);
            Assert.False(Dirty(s));
        }

        [Fact]
        public void ASaveMatchedLateKeepsAnEditMergedIntoIt()
        {
            var s = new SceneHistoryState(1, known: true);
            Commit(s, 2);
            s.VersionChanged(); // the merge, which keeps the version
            s.Saved(2);
            s.CommittedOrCleared(2, 1, NotMarked);
            Assert.True(Dirty(s));
        }

        [Theory]
        [InlineData(2ul, false)]
        [InlineData(3ul, null)] // it moved on while nobody listened
        public void SurvivesAReloadOnlyUnchanged(ulong version, bool? dirty) =>
            Assert.Equal(dirty, Dirty(new SceneHistoryState(version, lastVersion: 2, savedVersion: version, known: true, lost: false)));

        [Fact]
        public void ReadsTheTabMarks()
        {
            var tabs = new[] { ("a", true), ("[empty]", false), ("dir/b(*)", true), ("[unsaved](*)", true) };
            Assert.Equal(new bool?[] { false, true, true }, SceneHistoryState.TabMarks(tabs, new[] { "res://a.tscn", "res://dir/b.tscn", "" }));
            // Another scene's tab, or another number of tabs (the bar has not caught up): not readable.
            Assert.Equal(new bool?[] { false, null, true }, SceneHistoryState.TabMarks(tabs, new[] { "res://a.tscn", "res://c.tscn", "" }));
            Assert.Equal(new bool?[] { null }, SceneHistoryState.TabMarks(tabs, new[] { "res://a.tscn" }));
        }
    }
}

using BugSplatUnity.Runtime.Util;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Util
{
    public class AndroidTempDirectoryTests
    {
        const string SystemTempPath = "/data/local/tmp/";
        const string CachePath = "/storage/emulated/0/Android/data/com.example.game/cache";

        List<string> probed;
        List<(string name, string value)> set;

        [SetUp]
        public void SetUp()
        {
            probed = new List<string>();
            set = new List<(string name, string value)>();
        }

        bool EnsureWritable(string temporaryCachePath, params string[] writableFolders)
        {
            return AndroidTempDirectory.EnsureWritable(
                temporaryCachePath,
                () => SystemTempPath,
                directory =>
                {
                    probed.Add(directory);
                    return Array.IndexOf(writableFolders, directory) >= 0;
                },
                (name, value) => set.Add((name, value)));
        }

        [Test]
        public void EnsureWritable_WhenTheTempPathCannotBeWritten_ShouldSetTmpDirToTheCachePath()
        {
            var changed = EnsureWritable(CachePath, CachePath);

            Assert.IsTrue(changed);
            Assert.AreEqual(new[] { ("TMPDIR", CachePath) }, set);
        }

        // Android 13 gives an app a temp folder, and an app may have chosen one of its own.
        [Test]
        public void EnsureWritable_WhenTheTempPathCanBeWritten_ShouldLeaveTheEnvironmentAlone()
        {
            var changed = EnsureWritable(CachePath, SystemTempPath, CachePath);

            Assert.IsFalse(changed);
            Assert.IsEmpty(set);
            Assert.AreEqual(new[] { SystemTempPath }, probed);
        }

        [TestCase(CachePath)]
        [TestCase("")]
        [TestCase(null)]
        public void EnsureWritable_WhenTheCachePathCannotBeWrittenEither_ShouldWarnAndLeaveTheEnvironmentAlone(string temporaryCachePath)
        {
            LogAssert.Expect(LogType.Warning, new Regex("cannot write to its temp folder"));

            var changed = EnsureWritable(temporaryCachePath);

            Assert.IsFalse(changed);
            Assert.IsEmpty(set);
        }

        [Test]
        public void EnsureWritable_WhenSettingTheVariableThrows_ShouldWarnAndReturnFalse()
        {
            LogAssert.Expect(LogType.Warning, new Regex("could not set TMPDIR"));

            var changed = AndroidTempDirectory.EnsureWritable(
                CachePath,
                () => SystemTempPath,
                directory => directory == CachePath,
                (name, value) => throw new InvalidOperationException("no"));

            Assert.IsFalse(changed);
        }

        [Test]
        public void CanCreateFolderIn_WhenTheFolderCanBeWritten_ShouldReturnTrueAndLeaveNothingBehind()
        {
            var directory = Path.Combine(Path.GetTempPath(), "bugsplat-temp-directory-tests", Path.GetRandomFileName());
            Directory.CreateDirectory(directory);
            try
            {
                Assert.IsTrue(AndroidTempDirectory.CanCreateFolderIn(directory));
                Assert.IsEmpty(Directory.GetFileSystemEntries(directory));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CanCreateFolderIn_WhenAFolderCannotBeCreatedThere_ShouldReturnFalse()
        {
            // A file stands where the folder would be, so nothing can be created under it.
            var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            File.WriteAllText(file, "not a folder");
            try
            {
                Assert.IsFalse(AndroidTempDirectory.CanCreateFolderIn(file));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestCase("")]
        [TestCase(null)]
        public void CanCreateFolderIn_WhenThereIsNoFolder_ShouldReturnFalse(string directory)
        {
            Assert.IsFalse(AndroidTempDirectory.CanCreateFolderIn(directory));
        }
    }
}

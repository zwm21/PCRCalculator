using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PCRCaculator;

namespace DynamicVersionTests
{
    [TestFixture]
    public sealed class DynamicVersionTests
    {
        private string tempRoot;

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "pcrcalc-version-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            WriteProjectSettings(tempRoot, "2.11.1");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Test]
        public void Scenario1_CleanGit_WritesResourceAndFormatsLogAndUiDeterministically()
        {
            Directory.CreateDirectory(Path.Combine(tempRoot, "build"));
            File.WriteAllText(Path.Combine(tempRoot, "build", "output.bin"), "ignored-build-output");
            Directory.CreateDirectory(Path.Combine(tempRoot, "Assets", "Resources"));
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "Resources", "build-version.txt"), "stale");

            var mockGit = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = "?? build/output.bin\0?? Assets/Resources/build-version.txt\0?? Assets/Resources/build-version.txt.meta\0",
            };

            string firstContent = BuildVersionCollector.WriteBuildVersionResource(tempRoot, gitRunner: mockGit);
            string secondContent = BuildVersionCollector.WriteBuildVersionResource(tempRoot, gitRunner: mockGit);

            Assert.That(firstContent, Is.EqualTo("2.11.1|97|3f91c2a|"));
            Assert.That(secondContent, Is.EqualTo(firstContent));

            string writtenFile = File.ReadAllText(Path.Combine(tempRoot, "Assets", "Resources", "build-version.txt"), Encoding.UTF8);
            Assert.That(writtenFile, Is.EqualTo("2.11.1|97|3f91c2a|"));

            BuildVersionInfo runtimeInfo = BuildVersion.Parse(writtenFile, "2.11.1");
            Assert.That(runtimeInfo.IsGit, Is.True);
            Assert.That(runtimeInfo.IsDirty, Is.False);
            Assert.That(runtimeInfo.IsFallback, Is.False);
            Assert.That(runtimeInfo.LogVersion, Is.EqualTo("2.11.1.0+r97.g3f91c2a"));
            Assert.That(runtimeInfo.UiVersion, Is.EqualTo("v2.11.1.97"));
        }

        [Test]
        public void Scenario2_TwoDifferentDirtyStates_ProduceDistinctDeterministicDeltas()
        {
            Directory.CreateDirectory(Path.Combine(tempRoot, "Assets"));
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "untracked.txt"), "alpha", Encoding.UTF8);

            var dirtyState1 = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = " M Assets/Main.cs\0?? Assets/untracked.txt\0",
                CachedDiffBytes = Encoding.UTF8.GetBytes(string.Empty),
                WorktreeDiffBytes = Encoding.UTF8.GetBytes("diff --git a/Assets/Main.cs b/Assets/Main.cs\n+int x = 1;\n"),
            };

            string raw1A = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: dirtyState1);
            string raw1B = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: dirtyState1);
            Assert.That(raw1A, Is.EqualTo(raw1B), "Dirty version must be deterministic.");

            // Adding files in build/ must not alter the dirty delta hash.
            Directory.CreateDirectory(Path.Combine(tempRoot, "build"));
            File.WriteAllText(Path.Combine(tempRoot, "build", "temp.dll"), "build-noise");
            dirtyState1.StatusPorcelainZ = " M Assets/Main.cs\0?? Assets/untracked.txt\0?? build/temp.dll\0";
            string raw1WithBuildNoise = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: dirtyState1);
            Assert.That(raw1WithBuildNoise, Is.EqualTo(raw1A));

            // Dirty state 2: different tracked diff and/or different untracked content.
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "untracked.txt"), "beta", Encoding.UTF8);
            var dirtyState2 = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = " M Assets/Main.cs\0?? Assets/untracked.txt\0",
                CachedDiffBytes = Encoding.UTF8.GetBytes(string.Empty),
                WorktreeDiffBytes = Encoding.UTF8.GetBytes("diff --git a/Assets/Main.cs b/Assets/Main.cs\n+int x = 2;\n"),
            };

            string raw2 = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: dirtyState2);
            Assert.That(raw2, Is.Not.EqualTo(raw1A));

            BuildVersionInfo info1 = BuildVersion.Parse(raw1A, "2.11.1");
            BuildVersionInfo info2 = BuildVersion.Parse(raw2, "2.11.1");

            Assert.That(info1.IsGit, Is.True);
            Assert.That(info1.IsDirty, Is.True);
            Assert.That(info1.Delta, Does.Match("^[0-9a-f]{8}$"));
            Assert.That(info1.LogVersion, Is.EqualTo($"2.11.1.0+r97.g3f91c2a+{info1.Delta}"));
            Assert.That(info1.UiVersion, Is.EqualTo("v2.11.1.97"));

            Assert.That(info2.IsGit, Is.True);
            Assert.That(info2.IsDirty, Is.True);
            Assert.That(info2.Delta, Does.Match("^[0-9a-f]{8}$"));
            Assert.That(info2.Delta, Is.Not.EqualTo(info1.Delta));
            Assert.That(info2.LogVersion, Is.EqualTo($"2.11.1.0+r97.g3f91c2a+{info2.Delta}"));
            Assert.That(info2.UiVersion, Is.EqualTo("v2.11.1.97"));

            // Also verify changing only untracked file content yields a distinct dirty delta.
            var untrackedOnlyA = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = "?? Assets/untracked.txt\0",
            };
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "untracked.txt"), "state-A", Encoding.UTF8);
            string rawUntrackedA = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: untrackedOnlyA);
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "untracked.txt"), "state-B", Encoding.UTF8);
            string rawUntrackedB = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: untrackedOnlyA);
            Assert.That(rawUntrackedB, Is.Not.EqualTo(rawUntrackedA));
        }

        [Test]
        public void Scenario3_NoGit_UsesDeterministicSourceFingerprintAndNumericUiHash()
        {
            File.WriteAllText(Path.Combine(tempRoot, ".gitignore"), "*.ignored\nignored_dir/\n", Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(tempRoot, "Assets"));
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "Main.cs"), "class Main {}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempRoot, "secret.ignored"), "ignore-me-1", Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(tempRoot, "ignored_dir"));
            File.WriteAllText(Path.Combine(tempRoot, "ignored_dir", "data.bin"), "ignore-me-2", Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(tempRoot, "build"));
            File.WriteAllText(Path.Combine(tempRoot, "build", "artifact.zip"), "ignore-me-3", Encoding.UTF8);

            var noGit = new MockGitRunner
            {
                GitMissing = true,
            };

            string raw1 = BuildVersionCollector.WriteBuildVersionResource(tempRoot, gitRunner: noGit);
            string raw2 = BuildVersionCollector.WriteBuildVersionResource(tempRoot, gitRunner: noGit);
            Assert.That(raw2, Is.EqualTo(raw1));

            // Changing ignored / build files / build-version.txt must not change no-git fingerprint.
            File.WriteAllText(Path.Combine(tempRoot, "secret.ignored"), "changed-ignored", Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempRoot, "ignored_dir", "data.bin"), "changed-ignored-dir", Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempRoot, "build", "artifact.zip"), "changed-build", Encoding.UTF8);
            string rawAfterIgnoredEdit = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: noGit);
            Assert.That(rawAfterIgnoredEdit, Is.EqualTo(raw1));

            BuildVersionInfo info1 = BuildVersion.Parse(raw1, "2.11.1");
            Assert.That(info1.IsGit, Is.False);
            Assert.That(info1.IsFallback, Is.False);
            Assert.That(info1.Commit, Does.Match("^src\\.[0-9a-f]{8}$"));
            string fp8 = info1.Commit.Substring(4);
            string expectedUiNumber = BuildVersion.ComputeFingerprintUiNumber(fp8);
            Assert.That(uint.TryParse(expectedUiNumber, NumberStyles.None, CultureInfo.InvariantCulture, out _), Is.True);
            Assert.That(info1.LogVersion, Is.EqualTo($"2.11.1.0+src.{fp8}"));
            Assert.That(info1.UiVersion, Is.EqualTo($"v2.11.1.{expectedUiNumber}"));

            // Changing a real source file changes the fingerprint and UI number.
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "Main.cs"), "class Main { int v = 2; }", Encoding.UTF8);
            string rawAfterSourceEdit = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: noGit);
            BuildVersionInfo info2 = BuildVersion.Parse(rawAfterSourceEdit, "2.11.1");
            Assert.That(info2.LogVersion, Is.Not.EqualTo(info1.LogVersion));
            Assert.That(info2.UiVersion, Is.Not.EqualTo(info1.UiVersion));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   \r\n  ")]
        [TestCase("corrupted-payload")]
        [TestCase("2.11.1|97")]
        [TestCase("2.11.1|97|3f91c2a||extra")]
        [TestCase("2.11.1|not-a-number|3f91c2a|")]
        [TestCase("2.11.1|-1|3f91c2a|")]
        [TestCase("|97|3f91c2a|")]
        [TestCase("bad.base.x|97|3f91c2a|")]
        [TestCase("2.11.1|97|123456|")]
        [TestCase("2.11.1|97|12345678|")]
        [TestCase("2.11.1|97|zzzzzzz|")]
        [TestCase("2.11.1|97|3f91c2a|bad-delta")]
        [TestCase("2.11.1|97|3f91c2a|4a1b2c3")]
        [TestCase("2.11.1|97|src.bad|")]
        [TestCase("2.11.1|97|src.12345678|4a1b2c3d")]
        [TestCase("2.11.1|97|3f91c2a|\nmultiline")]
        public void Scenario4_MissingOrCorruptResource_FallsBackSafelyWithoutThrowing(string corruptContent)
        {
            BuildVersionInfo info = null;
            Assert.DoesNotThrow(() => info = BuildVersion.Parse(corruptContent, "2.11.1"));

            Assert.That(info.IsFallback, Is.True);
            Assert.That(info.LogVersion, Is.EqualTo("2.11.1.0+src.unknown"));
            Assert.That(info.UiVersion, Is.EqualTo("v2.11.1.0"));
        }

        [Test]
        public void Scenario4_ThrowingResourceReader_FallsBackSafelyWithoutThrowing()
        {
            BuildVersionInfo info = null;
            Assert.DoesNotThrow(() =>
                info = BuildVersion.ResolveFromReader(() => throw new IOException("disk failure"), "2.11.1"));

            Assert.That(info.IsFallback, Is.True);
            Assert.That(info.LogVersion, Is.EqualTo("2.11.1.0+src.unknown"));
            Assert.That(info.UiVersion, Is.EqualTo("v2.11.1.0"));
        }

        [Test]
        public void Runtime_AcceptsOptionalOmittedTrailingDeltaField()
        {
            BuildVersionInfo info = BuildVersion.Parse("2.11.1|97|3f91c2a", "2.11.1");
            Assert.That(info.IsFallback, Is.False);
            Assert.That(info.IsGit, Is.True);
            Assert.That(info.IsDirty, Is.False);
            Assert.That(info.LogVersion, Is.EqualTo("2.11.1.0+r97.g3f91c2a"));
            Assert.That(info.UiVersion, Is.EqualTo("v2.11.1.97"));
        }

        [Test]
        public void Runtime_FirstLineStartupLogger_EmitsExactLogVersion()
        {
            var loggedLines = new List<string>();
            BuildVersion.ResolveAndLog(() => "2.11.1|97|3f91c2a|4a1b2c3d", "2.11.1", loggedLines.Add);

            Assert.That(loggedLines, Has.Count.EqualTo(1));
            Assert.That(loggedLines[0], Is.EqualTo("2.11.1.0+r97.g3f91c2a+4a1b2c3d"));
        }

        [Test]
        public void RealGitRepo_Integration_CleanDirtyUntrackedIgnoredBuildAndNoGit()
        {
            RunRealGit(tempRoot, "init");
            RunRealGit(tempRoot, "config user.email test@example.com");
            RunRealGit(tempRoot, "config user.name TestUser");

            File.WriteAllText(Path.Combine(tempRoot, ".gitignore"), "*.tmp\nignored/\n", Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(tempRoot, "Assets"));
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "Code.cs"), "int a = 1;", Encoding.UTF8);

            RunRealGit(tempRoot, "add -A");
            RunRealGit(tempRoot, "commit -m init");

            string clean = BuildVersionCollector.CollectResourceContent(tempRoot);
            BuildVersionInfo cleanInfo = BuildVersion.Parse(clean, "2.11.1");
            Assert.That(cleanInfo.IsGit, Is.True);
            Assert.That(cleanInfo.IsDirty, Is.False);
            Assert.That(cleanInfo.Commits, Is.EqualTo("1"));
            Assert.That(cleanInfo.Commit, Does.Match("^[0-9a-f]{7}$"));

            // Ignored and build/ files keep repo clean.
            File.WriteAllText(Path.Combine(tempRoot, "scratch.tmp"), "tmp", Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(tempRoot, "build"));
            File.WriteAllText(Path.Combine(tempRoot, "build", "pkg.zip"), "zip", Encoding.UTF8);
            Assert.That(BuildVersionCollector.CollectResourceContent(tempRoot), Is.EqualTo(clean));

            // Dirty state 1: modify tracked file.
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "Code.cs"), "int a = 2;", Encoding.UTF8);
            string dirty1 = BuildVersionCollector.CollectResourceContent(tempRoot);
            BuildVersionInfo dirty1Info = BuildVersion.Parse(dirty1, "2.11.1");
            Assert.That(dirty1Info.IsDirty, Is.True);
            Assert.That(dirty1Info.Delta, Does.Match("^[0-9a-f]{8}$"));

            // Dirty state 2: add untracked non-ignored file.
            File.WriteAllText(Path.Combine(tempRoot, "Assets", "NewFile.cs"), "int b = 3;", Encoding.UTF8);
            string dirty2 = BuildVersionCollector.CollectResourceContent(tempRoot);
            BuildVersionInfo dirty2Info = BuildVersion.Parse(dirty2, "2.11.1");
            Assert.That(dirty2Info.IsDirty, Is.True);
            Assert.That(dirty2Info.Delta, Is.Not.EqualTo(dirty1Info.Delta));

            // Real no-git directory: remove .git and verify deterministic src.<8-hex> + numeric UI hash.
            DeleteDirectoryForce(Path.Combine(tempRoot, ".git"));
            string noGit1 = BuildVersionCollector.CollectResourceContent(tempRoot);
            string noGit2 = BuildVersionCollector.CollectResourceContent(tempRoot);
            Assert.That(noGit2, Is.EqualTo(noGit1));
            BuildVersionInfo noGitInfo = BuildVersion.Parse(noGit1, "2.11.1");
            Assert.That(noGitInfo.IsGit, Is.False);
            Assert.That(noGitInfo.IsFallback, Is.False);
            Assert.That(noGitInfo.LogVersion, Does.Match("^2\\.11\\.1\\.0\\+src\\.[0-9a-f]{8}$"));
            Assert.That(noGitInfo.UiVersion, Does.Match("^v2\\.11\\.1\\.[0-9]+$"));

            // Ignored and build/ changes must not change real no-git fingerprint.
            File.WriteAllText(Path.Combine(tempRoot, "scratch.tmp"), "tmp-changed", Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempRoot, "build", "pkg.zip"), "zip-changed", Encoding.UTF8);
            Assert.That(BuildVersionCollector.CollectResourceContent(tempRoot), Is.EqualTo(noGit1));
        }

        [Test]
        public void MockGit_HandlesRenamePorcelainZAndBuildExclusion()
        {
            var renameInBuildOnly = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = "R  build/new.bin\0build/old.bin\0",
            };
            Assert.That(BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: renameInBuildOnly),
                Is.EqualTo("2.11.1|97|3f91c2a|"));

            var renameSource = new MockGitRunner
            {
                IsInsideWorkTree = true,
                CommitCount = "97",
                ShortCommitHash = "3f91c2a",
                StatusPorcelainZ = "R  Assets/NewName.cs\0Assets/OldName.cs\0",
                CachedDiffBytes = Encoding.UTF8.GetBytes("rename-diff"),
            };
            string dirtyRename = BuildVersionCollector.CollectResourceContent(tempRoot, gitRunner: renameSource);
            BuildVersionInfo info = BuildVersion.Parse(dirtyRename, "2.11.1");
            Assert.That(info.IsDirty, Is.True);
            Assert.That(info.Delta, Does.Match("^[0-9a-f]{8}$"));
        }

        private static void DeleteDirectoryForce(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(path, true);
        }

        private static void WriteProjectSettings(string root, string bundleVersion)
        {
            string dir = Path.Combine(root, "ProjectSettings");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "ProjectSettings.asset"), $"PlayerSettings:\n  bundleVersion: {bundleVersion}\n", Encoding.UTF8);
        }

        private static void RunRealGit(string workingDir, string args)
        {
            var info = new ProcessStartInfo("git", args)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(info);
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"git {args} failed ({proc.ExitCode}): {stdout}\n{stderr}");
            }
        }

        private sealed class MockGitRunner : IGitRunner
        {
            public bool GitMissing { get; set; }
            public bool IsInsideWorkTree { get; set; }
            public string CommitCount { get; set; } = "0";
            public string ShortCommitHash { get; set; } = "0000000";
            public string StatusPorcelainZ { get; set; } = string.Empty;
            public byte[] CachedDiffBytes { get; set; } = Array.Empty<byte>();
            public byte[] WorktreeDiffBytes { get; set; } = Array.Empty<byte>();

            public GitCommandResult Run(string workingDirectory, string arguments)
            {
                if (GitMissing)
                {
                    return new GitCommandResult(-1, Array.Empty<byte>(), "git not found", unavailable: true);
                }

                if (arguments.Contains("rev-parse --is-inside-work-tree"))
                {
                    return IsInsideWorkTree
                        ? GitCommandResult.FromText(0, "true\n")
                        : GitCommandResult.FromText(128, string.Empty, "fatal: not a git repository");
                }

                if (!IsInsideWorkTree)
                {
                    return GitCommandResult.FromText(128, string.Empty, "fatal: not a git repository");
                }

                if (arguments.Contains("rev-list --count HEAD"))
                {
                    return GitCommandResult.FromText(0, CommitCount + "\n");
                }

                if (arguments.Contains("rev-parse --short=7 HEAD"))
                {
                    return GitCommandResult.FromText(0, ShortCommitHash + "\n");
                }

                if (arguments.Contains("status --porcelain=v1 -z"))
                {
                    return new GitCommandResult(0, Encoding.UTF8.GetBytes(StatusPorcelainZ), string.Empty, unavailable: false);
                }

                if (arguments.Contains("diff --cached"))
                {
                    return new GitCommandResult(0, CachedDiffBytes, string.Empty, unavailable: false);
                }

                if (arguments.Contains("diff "))
                {
                    return new GitCommandResult(0, WorktreeDiffBytes, string.Empty, unavailable: false);
                }

                return GitCommandResult.FromText(1, string.Empty, $"unexpected git args: {arguments}");
            }
        }
    }
}

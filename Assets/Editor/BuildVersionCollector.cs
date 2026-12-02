using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PCRCaculator
{
    public sealed class GitCommandResult
    {
        public GitCommandResult(int exitCode, byte[] stdOutBytes, string stdErr, bool unavailable)
        {
            ExitCode = exitCode;
            StdOutBytes = stdOutBytes ?? Array.Empty<byte>();
            StdErr = stdErr ?? string.Empty;
            Unavailable = unavailable;
        }

        public int ExitCode { get; }
        public byte[] StdOutBytes { get; }
        public string StdOutText => Encoding.UTF8.GetString(StdOutBytes);
        public string StdErr { get; }
        public bool Unavailable { get; }

        public static GitCommandResult FromText(int exitCode, string stdOut, string stdErr = "")
        {
            return new GitCommandResult(
                exitCode,
                Encoding.UTF8.GetBytes(stdOut ?? string.Empty),
                stdErr ?? string.Empty,
                unavailable: false);
        }
    }

    public interface IGitRunner
    {
        GitCommandResult Run(string workingDirectory, string arguments);
    }

    public sealed class ProcessGitRunner : IGitRunner
    {
        public GitCommandResult Run(string workingDirectory, string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = arguments,
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8,
                    CreateNoWindow = true,
                };

                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        return new GitCommandResult(-1, Array.Empty<byte>(), "Failed to start git.", unavailable: true);
                    }

                    Task<byte[]> stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream);
                    Task<string> stderrTask = process.StandardError.ReadToEndAsync();
                    process.WaitForExit();

                    byte[] stdout = stdoutTask.GetAwaiter().GetResult();
                    string stderr = stderrTask.GetAwaiter().GetResult();
                    return new GitCommandResult(process.ExitCode, stdout, stderr, unavailable: false);
                }
            }
            catch (Win32Exception ex)
            {
                return new GitCommandResult(-1, Array.Empty<byte>(), ex.Message, unavailable: true);
            }
            catch (FileNotFoundException ex)
            {
                return new GitCommandResult(-1, Array.Empty<byte>(), ex.Message, unavailable: true);
            }
            catch (InvalidOperationException ex)
            {
                return new GitCommandResult(-1, Array.Empty<byte>(), ex.Message, unavailable: true);
            }
        }

        private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            using (var ms = new MemoryStream())
            {
                await stream.CopyToAsync(ms).ConfigureAwait(false);
                return ms.ToArray();
            }
        }
    }

    public static class BuildVersionCollector
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly Regex BundleVersionRegex = new Regex(
            @"^\s*bundleVersion:\s*([^\r\n]+)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private sealed class StatusEntry
        {
            public StatusEntry(string status, string path, string origPath)
            {
                Status = status;
                Path = path;
                OrigPath = origPath;
            }

            public string Status { get; }
            public string Path { get; }
            public string OrigPath { get; }
            public bool IsUntracked => Status == "??";
        }

        private sealed class GitIgnoreRule
        {
            public GitIgnoreRule(string baseDirRel, Regex regex, bool negated, bool directoryOnly)
            {
                BaseDirRel = baseDirRel;
                Regex = regex;
                Negated = negated;
                DirectoryOnly = directoryOnly;
            }

            public string BaseDirRel { get; }
            public Regex Regex { get; }
            public bool Negated { get; }
            public bool DirectoryOnly { get; }
        }

        public static string ReadBaseVersionFromProjectSettings(string projectRoot, string fallback = "0.0.0")
        {
            try
            {
                string settingsPath = Path.Combine(projectRoot, "ProjectSettings", "ProjectSettings.asset");
                if (File.Exists(settingsPath))
                {
                    string text = File.ReadAllText(settingsPath, Encoding.UTF8);
                    if (TryExtractBundleVersion(text, out string candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
                // Fall back to provided default below.
            }

            return string.IsNullOrWhiteSpace(fallback) ? "0.0.0" : fallback.Trim();
        }

        private static bool TryExtractBundleVersion(string projectSettingsText, out string bundleVersion)
        {
            bundleVersion = null;
            if (string.IsNullOrEmpty(projectSettingsText))
            {
                return false;
            }

            Match match = BundleVersionRegex.Match(projectSettingsText);
            if (!match.Success)
            {
                return false;
            }

            string candidate = match.Groups[1].Value.Trim();
            if (string.IsNullOrEmpty(candidate))
            {
                return false;
            }

            bundleVersion = candidate;
            return true;
        }

        private static bool AreBaseVersionsEquivalent(string a, string b)
        {
            string trimmedA = (a ?? string.Empty).Trim();
            string trimmedB = (b ?? string.Empty).Trim();
            if (BuildVersion.TryNormalizeBaseVersion(trimmedA, out string a3, out _) &&
                BuildVersion.TryNormalizeBaseVersion(trimmedB, out string b3, out _))
            {
                return string.Equals(a3, b3, StringComparison.Ordinal);
            }

            return string.Equals(trimmedA, trimmedB, StringComparison.Ordinal);
        }

        public static string CollectResourceContent(
            string projectRoot,
            string baseVersion = null,
            IGitRunner gitRunner = null)
        {
            if (string.IsNullOrEmpty(projectRoot))
            {
                throw new ArgumentException("Project root cannot be empty.", nameof(projectRoot));
            }

            string resolvedRoot = Path.GetFullPath(projectRoot);
            string resolvedBase = string.IsNullOrWhiteSpace(baseVersion)
                ? ReadBaseVersionFromProjectSettings(resolvedRoot)
                : baseVersion.Trim();

            IGitRunner runner = gitRunner ?? new ProcessGitRunner();
            if (TryCollectGitVersion(resolvedRoot, resolvedBase, runner, out string gitResource))
            {
                return gitResource;
            }

            string fp8 = ComputeSourceFingerprint8(resolvedRoot);
            string uiNum = BuildVersion.ComputeFingerprintUiNumber(fp8);
            return resolvedBase + "|" + uiNum + "|src." + fp8 + "|";
        }

        public static string WriteBuildVersionResource(
            string projectRoot,
            string baseVersion = null,
            IGitRunner gitRunner = null,
            string outputRelativePath = BuildVersion.ResourceAssetRelativePath)
        {
            string resolvedRoot = Path.GetFullPath(projectRoot);
            string content = CollectResourceContent(resolvedRoot, baseVersion, gitRunner);
            string targetPath = Path.IsPathRooted(outputRelativePath)
                ? outputRelativePath
                : Path.Combine(resolvedRoot, outputRelativePath.Replace('/', Path.DirectorySeparatorChar));

            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (!File.Exists(targetPath) || File.ReadAllText(targetPath, Utf8NoBom) != content)
            {
                File.WriteAllText(targetPath, content, Utf8NoBom);
            }

            return content;
        }

        private static bool TryCollectGitVersion(
            string projectRoot,
            string baseVersion,
            IGitRunner runner,
            out string resourceContent)
        {
            resourceContent = null;

            GitCommandResult workTreeResult = runner.Run(projectRoot, "rev-parse --is-inside-work-tree");
            if (workTreeResult == null ||
                workTreeResult.Unavailable ||
                workTreeResult.ExitCode != 0 ||
                !string.Equals(workTreeResult.StdOutText.Trim(), "true", StringComparison.Ordinal))
            {
                return false;
            }

            if (!TryComputeIncrementalCommitCount(projectRoot, baseVersion, runner, out ulong commitCount))
            {
                return false;
            }

            GitCommandResult hashResult = runner.Run(projectRoot, "rev-parse --short=7 HEAD");
            if (hashResult == null || hashResult.Unavailable || hashResult.ExitCode != 0)
            {
                return false;
            }

            string rawHash = hashResult.StdOutText.Trim();
            if (rawHash.Length < 7)
            {
                return false;
            }

            string commit7 = rawHash.Substring(0, 7).ToLowerInvariant();
            if (!BuildVersion.IsHexString(commit7, 7))
            {
                return false;
            }

            GitCommandResult statusResult = runner.Run(
                projectRoot,
                "-c core.quotepath=false status --porcelain=v1 -z --untracked-files=all");
            if (statusResult == null || statusResult.Unavailable || statusResult.ExitCode != 0)
            {
                return false;
            }

            ParseStatusEntries(
                statusResult.StdOutBytes,
                out List<StatusEntry> trackedEntries,
                out List<StatusEntry> untrackedEntries,
                out bool hadExcludedTrackedEntries);

            if (trackedEntries.Count == 0 && untrackedEntries.Count == 0)
            {
                resourceContent = baseVersion + "|" + commitCount.ToString(CultureInfo.InvariantCulture) + "|" + commit7 + "|";
                return true;
            }

            string delta8 = ComputeDirtyDeltaSha256_8(
                projectRoot,
                runner,
                trackedEntries,
                untrackedEntries,
                hadExcludedTrackedEntries);
            resourceContent = baseVersion + "|" + commitCount.ToString(CultureInfo.InvariantCulture) + "|" + commit7 + "|" + delta8;
            return true;
        }

        private static bool TryComputeIncrementalCommitCount(
            string projectRoot,
            string baseVersion,
            IGitRunner runner,
            out ulong commitCount)
        {
            commitCount = 0;

            // Walk first-parent history of ProjectSettings.asset to find when the current
            // bundleVersion was introduced on this branch, without being misled by merged PRs
            // that forked from an older baseVersion.
            GitCommandResult historyResult = runner.Run(
                projectRoot,
                "rev-list --first-parent HEAD -- ProjectSettings/ProjectSettings.asset");
            if (historyResult == null || historyResult.Unavailable || historyResult.ExitCode != 0)
            {
                return false;
            }

            string baseCommit = null;
            string[] commitLines = historyResult.StdOutText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < commitLines.Length; i++)
            {
                string commitSha = commitLines[i].Trim();
                if (string.IsNullOrEmpty(commitSha))
                {
                    continue;
                }

                GitCommandResult showResult = runner.Run(
                    projectRoot,
                    "show " + commitSha + ":ProjectSettings/ProjectSettings.asset");
                if (showResult == null || showResult.Unavailable)
                {
                    return false;
                }
                if (showResult.ExitCode != 0)
                {
                    break;
                }

                if (!TryExtractBundleVersion(showResult.StdOutText, out string commitBaseVersion) ||
                    !AreBaseVersionsEquivalent(commitBaseVersion, baseVersion))
                {
                    break;
                }

                baseCommit = commitSha;
            }

            if (string.IsNullOrEmpty(baseCommit))
            {
                commitCount = 0;
                return true;
            }

            GitCommandResult countResult = runner.Run(
                projectRoot,
                "rev-list --count " + baseCommit + "..HEAD");
            if (countResult == null ||
                countResult.Unavailable ||
                countResult.ExitCode != 0 ||
                !ulong.TryParse(countResult.StdOutText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong sinceCount))
            {
                return false;
            }

            commitCount = 1 + sinceCount;
            return true;
        }

        private static void ParseStatusEntries(
            byte[] stdoutBytes,
            out List<StatusEntry> trackedEntries,
            out List<StatusEntry> untrackedEntries,
            out bool hadExcludedTrackedEntries)
        {
            trackedEntries = new List<StatusEntry>();
            untrackedEntries = new List<StatusEntry>();
            hadExcludedTrackedEntries = false;

            if (stdoutBytes == null || stdoutBytes.Length == 0)
            {
                return;
            }

            List<string> tokens = SplitNullDelimitedUtf8(stdoutBytes);
            for (int i = 0; i < tokens.Count; i++)
            {
                string record = tokens[i];
                if (record.Length < 4 || record[2] != ' ')
                {
                    continue;
                }

                string status = record.Substring(0, 2);
                string path = NormalizeRelativePath(record.Substring(3));
                string origPath = string.Empty;

                bool isRenameOrCopy = status[0] == 'R' || status[0] == 'C' || status[1] == 'R' || status[1] == 'C';
                if (isRenameOrCopy && i + 1 < tokens.Count)
                {
                    origPath = NormalizeRelativePath(tokens[++i]);
                }

                bool pathExcluded = IsExcludedPath(path);
                bool origExcluded = string.IsNullOrEmpty(origPath) || IsExcludedPath(origPath);

                if (status != "??" && (pathExcluded || (!string.IsNullOrEmpty(origPath) && origExcluded)))
                {
                    hadExcludedTrackedEntries = true;
                }

                if (pathExcluded && origExcluded)
                {
                    continue;
                }

                var entry = new StatusEntry(status, path, origPath);
                if (entry.IsUntracked)
                {
                    untrackedEntries.Add(entry);
                }
                else
                {
                    trackedEntries.Add(entry);
                }
            }

            trackedEntries.Sort(CompareStatusEntries);
            untrackedEntries.Sort(CompareStatusEntries);
        }

        private static int CompareStatusEntries(StatusEntry a, StatusEntry b)
        {
            int cmp = StringComparer.Ordinal.Compare(a.Path, b.Path);
            if (cmp != 0)
            {
                return cmp;
            }
            cmp = StringComparer.Ordinal.Compare(a.OrigPath, b.OrigPath);
            if (cmp != 0)
            {
                return cmp;
            }
            return StringComparer.Ordinal.Compare(a.Status, b.Status);
        }

        private static string ComputeDirtyDeltaSha256_8(
            string projectRoot,
            IGitRunner runner,
            List<StatusEntry> trackedEntries,
            List<StatusEntry> untrackedEntries,
            bool hadExcludedTrackedEntries)
        {
            using (var ms = new MemoryStream())
            {
                WriteTag(ms, "DELTA_V1");

                if (trackedEntries.Count > 0)
                {
                    foreach (StatusEntry entry in trackedEntries)
                    {
                        WriteTag(ms, "T");
                        WriteTextField(ms, entry.Status);
                        WriteTextField(ms, entry.Path);
                        WriteTextField(ms, entry.OrigPath);
                    }

                    string excludeSuffix = hadExcludedTrackedEntries
                        ? " -- . \":(exclude)build/\" \":(exclude)**/build/\" \":(exclude)Assets/Resources/build-version.txt\" \":(exclude)Assets/Resources/build-version.txt.meta\""
                        : string.Empty;

                    GitCommandResult cachedDiff = runner.Run(
                        projectRoot,
                        "-c core.quotepath=false -c diff.mnemonicPrefix=false diff --cached --binary --no-ext-diff --no-color" + excludeSuffix);
                    GitCommandResult worktreeDiff = runner.Run(
                        projectRoot,
                        "-c core.quotepath=false -c diff.mnemonicPrefix=false diff --binary --no-ext-diff --no-color" + excludeSuffix);

                    WriteTag(ms, "INDEX_DIFF");
                    WriteBytesField(ms, cachedDiff != null ? cachedDiff.StdOutBytes : Array.Empty<byte>());
                    WriteTag(ms, "WORKTREE_DIFF");
                    WriteBytesField(ms, worktreeDiff != null ? worktreeDiff.StdOutBytes : Array.Empty<byte>());
                }

                if (untrackedEntries.Count > 0)
                {
                    foreach (StatusEntry entry in untrackedEntries)
                    {
                        WriteTag(ms, "U");
                        WriteTextField(ms, entry.Path);

                        string fullPath = Path.Combine(projectRoot, entry.Path.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(fullPath))
                        {
                            WriteTag(ms, "F");
                            WriteBytesField(ms, File.ReadAllBytes(fullPath));
                        }
                        else if (Directory.Exists(fullPath))
                        {
                            WriteTag(ms, "D");
                        }
                        else
                        {
                            WriteTag(ms, "M");
                        }
                    }
                }

                return ComputeSha256Prefix8(ms.ToArray());
            }
        }

        private static string ComputeSourceFingerprint8(string projectRoot)
        {
            var files = new List<string>();
            var rootRules = LoadGitIgnoreRules(projectRoot, string.Empty);
            CollectSourceFilesRecursive(projectRoot, string.Empty, rootRules, files);
            files.Sort(StringComparer.Ordinal);

            using (var ms = new MemoryStream())
            {
                WriteTag(ms, "SRC_V1");
                foreach (string relPath in files)
                {
                    string fullPath = Path.Combine(projectRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fullPath))
                    {
                        continue;
                    }

                    WriteTag(ms, "S");
                    WriteTextField(ms, relPath);
                    WriteBytesField(ms, File.ReadAllBytes(fullPath));
                }

                return ComputeSha256Prefix8(ms.ToArray());
            }
        }

        private static void CollectSourceFilesRecursive(
            string currentDir,
            string currentRelDir,
            List<GitIgnoreRule> inheritedRules,
            List<string> collectedFiles)
        {
            List<GitIgnoreRule> activeRules = inheritedRules;
            string gitIgnorePath = Path.Combine(currentDir, ".gitignore");
            if (!string.IsNullOrEmpty(currentRelDir) && File.Exists(gitIgnorePath))
            {
                activeRules = new List<GitIgnoreRule>(inheritedRules);
                activeRules.AddRange(LoadGitIgnoreRules(currentDir, currentRelDir));
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
            }
            catch
            {
                return;
            }

            Array.Sort(subDirs, StringComparer.Ordinal);
            foreach (string subDir in subDirs)
            {
                string name = Path.GetFileName(subDir);
                string relDir = string.IsNullOrEmpty(currentRelDir) ? name : currentRelDir + "/" + name;
                if (IsExcludedPath(relDir) || IsIgnoredByRules(relDir, isDirectory: true, activeRules))
                {
                    continue;
                }

                CollectSourceFilesRecursive(subDir, relDir, activeRules, collectedFiles);
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(currentDir);
            }
            catch
            {
                return;
            }

            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                string relFile = string.IsNullOrEmpty(currentRelDir) ? name : currentRelDir + "/" + name;
                if (IsExcludedPath(relFile) || IsIgnoredByRules(relFile, isDirectory: false, activeRules))
                {
                    continue;
                }

                collectedFiles.Add(relFile);
            }
        }

        private static List<GitIgnoreRule> LoadGitIgnoreRules(string dirPath, string baseDirRel)
        {
            var rules = new List<GitIgnoreRule>();
            string gitIgnorePath = Path.Combine(dirPath, ".gitignore");
            if (!File.Exists(gitIgnorePath))
            {
                return rules;
            }

            string[] lines = File.ReadAllLines(gitIgnorePath, Encoding.UTF8);
            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                // Trim unescaped trailing spaces.
                while (line.EndsWith(" ", StringComparison.Ordinal) &&
                       (line.Length < 2 || line[line.Length - 2] != '\\'))
                {
                    line = line.Substring(0, line.Length - 1);
                }

                if (line.Length == 0)
                {
                    continue;
                }

                bool negated = false;
                if (line.StartsWith("!", StringComparison.Ordinal))
                {
                    negated = true;
                    line = line.Substring(1);
                }
                else if (line.StartsWith("\\#", StringComparison.Ordinal) || line.StartsWith("\\!", StringComparison.Ordinal))
                {
                    line = line.Substring(1);
                }

                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                bool directoryOnly = line.EndsWith("/", StringComparison.Ordinal);
                if (directoryOnly)
                {
                    line = line.TrimEnd('/');
                }

                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                bool anchored = line.StartsWith("/", StringComparison.Ordinal) || line.IndexOf('/') >= 0;
                if (line.StartsWith("/", StringComparison.Ordinal))
                {
                    line = line.Substring(1);
                }

                string regexPattern = ConvertGlobToRegex(line, anchored);
                rules.Add(new GitIgnoreRule(
                    baseDirRel,
                    new Regex(regexPattern, RegexOptions.CultureInvariant),
                    negated,
                    directoryOnly));
            }

            return rules;
        }

        private static bool IsIgnoredByRules(string relPath, bool isDirectory, List<GitIgnoreRule> rules)
        {
            bool ignored = false;
            foreach (GitIgnoreRule rule in rules)
            {
                if (rule.DirectoryOnly && !isDirectory)
                {
                    continue;
                }

                string scopedPath = relPath;
                if (!string.IsNullOrEmpty(rule.BaseDirRel))
                {
                    string prefix = rule.BaseDirRel + "/";
                    if (!relPath.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    scopedPath = relPath.Substring(prefix.Length);
                }

                if (rule.Regex.IsMatch(scopedPath))
                {
                    ignored = !rule.Negated;
                }
            }

            return ignored;
        }

        private static string ConvertGlobToRegex(string glob, bool anchored)
        {
            var sb = new StringBuilder();
            sb.Append(anchored ? "^" : "(?:^|/)");

            for (int i = 0; i < glob.Length; i++)
            {
                char c = glob[i];
                if (c == '\\' && i + 1 < glob.Length)
                {
                    sb.Append(Regex.Escape(glob[++i].ToString()));
                    continue;
                }

                if (c == '*')
                {
                    bool isDoubleStar = i + 1 < glob.Length && glob[i + 1] == '*';
                    if (isDoubleStar)
                    {
                        i++;
                        bool followedBySlash = i + 1 < glob.Length && glob[i + 1] == '/';
                        if (followedBySlash)
                        {
                            i++;
                            sb.Append("(?:.*/)?");
                        }
                        else
                        {
                            sb.Append(".*");
                        }
                    }
                    else
                    {
                        sb.Append("[^/]*");
                    }
                }
                else if (c == '?')
                {
                    sb.Append("[^/]");
                }
                else
                {
                    sb.Append(Regex.Escape(c.ToString()));
                }
            }

            sb.Append("$");
            return sb.ToString();
        }

        internal static bool IsExcludedPath(string relativePath)
        {
            string normalized = NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (string.Equals(normalized, BuildVersion.ResourceAssetRelativePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, BuildVersion.ResourceAssetRelativePath + ".meta", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string[] segments = normalized.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(segment, "build", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string normalized = path.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(2);
            }
            return normalized.Trim('/');
        }

        private static List<string> SplitNullDelimitedUtf8(byte[] bytes)
        {
            var result = new List<string>();
            int start = 0;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 0)
                {
                    if (i > start)
                    {
                        result.Add(Encoding.UTF8.GetString(bytes, start, i - start));
                    }
                    start = i + 1;
                }
            }

            if (start < bytes.Length)
            {
                result.Add(Encoding.UTF8.GetString(bytes, start, bytes.Length - start));
            }

            return result;
        }

        private static void WriteTag(Stream stream, string tag)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(tag);
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
        }

        private static void WriteTextField(Stream stream, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            WriteBytesField(stream, bytes);
        }

        private static void WriteBytesField(Stream stream, byte[] bytes)
        {
            byte[] lenBytes = Encoding.UTF8.GetBytes((bytes?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
            stream.Write(lenBytes, 0, lenBytes.Length);
            stream.WriteByte(0);
            if (bytes != null && bytes.Length > 0)
            {
                stream.Write(bytes, 0, bytes.Length);
            }
            stream.WriteByte(0);
        }

        private static string ComputeSha256Prefix8(byte[] data)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(data);
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }
    }
}

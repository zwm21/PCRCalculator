using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace PCRCaculator
{
    public sealed class BuildVersionInfo
    {
        public BuildVersionInfo(
            string baseVersion,
            string commits,
            string commit,
            string delta,
            bool isGit,
            bool isDirty,
            bool isFallback,
            string logVersion,
            string uiVersion)
        {
            BaseVersion = baseVersion;
            Commits = commits;
            Commit = commit;
            Delta = delta;
            IsGit = isGit;
            IsDirty = isDirty;
            IsFallback = isFallback;
            LogVersion = logVersion;
            UiVersion = uiVersion;
        }

        public string BaseVersion { get; }
        public string Commits { get; }
        public string Commit { get; }
        public string Delta { get; }
        public bool IsGit { get; }
        public bool IsDirty { get; }
        public bool IsFallback { get; }
        public string LogVersion { get; }
        public string UiVersion { get; }
    }

    public static class BuildVersion
    {
        public const string ResourceName = "build-version";
        public const string ResourceFileName = "build-version.txt";
        public const string ResourceAssetRelativePath = "Assets/Resources/build-version.txt";
        public const string FallbackUiNumber = "0";
        public const string FallbackCommitMarker = "src.unknown";

        private static readonly object CacheGate = new object();
        private static BuildVersionInfo cached;
        private static bool loggedStartup;

        public static BuildVersionInfo Current
        {
            get
            {
                lock (CacheGate)
                {
                    if (cached == null)
                    {
                        cached = ResolveFromReader(ReadResourceText, GetDefaultFallbackBaseVersion());
                    }
                    return cached;
                }
            }
        }

        public static string LogVersion => Current.LogVersion;
        public static string UiVersion => Current.UiVersion;

#if UNITY_5_3_OR_NEWER
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSessionState()
        {
            lock (CacheGate)
            {
                cached = null;
                loggedStartup = false;
            }
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void OnBeforeSceneLoad()
        {
            LogStartupVersion();
        }
#endif

        public static void LogStartupVersion(Action<string> logger = null)
        {
            lock (CacheGate)
            {
                if (loggedStartup && logger == null)
                {
                    return;
                }
                if (logger == null)
                {
                    loggedStartup = true;
                }
            }

            string line = Current.LogVersion;
            EmitLog(line, logger);
        }

        public static BuildVersionInfo ResolveAndLog(
            Func<string> resourceReader,
            string fallbackBaseVersion,
            Action<string> logger)
        {
            BuildVersionInfo info = ResolveFromReader(resourceReader, fallbackBaseVersion);
            EmitLog(info.LogVersion, logger);
            return info;
        }

        public static BuildVersionInfo ResolveFromReader(Func<string> resourceReader, string fallbackBaseVersion = null)
        {
            string rawContent = null;
            try
            {
                rawContent = resourceReader != null ? resourceReader() : null;
            }
            catch
            {
                rawContent = null;
            }

            return Parse(rawContent, fallbackBaseVersion);
        }

        public static BuildVersionInfo Parse(string rawContent, string fallbackBaseVersion = null)
        {
            BuildVersionInfo fallback = CreateFallback(fallbackBaseVersion);
            if (string.IsNullOrWhiteSpace(rawContent))
            {
                return fallback;
            }

            try
            {
                string trimmed = rawContent.Trim();
                if (trimmed.IndexOf('\n') >= 0 || trimmed.IndexOf('\r') >= 0 || trimmed.IndexOf('\0') >= 0)
                {
                    return fallback;
                }

                string[] parts = trimmed.Split('|');
                if (parts.Length != 3 && parts.Length != 4)
                {
                    return fallback;
                }

                if (!TryNormalizeBaseVersion(parts[0], out string base3, out string base4))
                {
                    return fallback;
                }

                string rawCommits = parts[1];
                if (!IsAsciiDigits(rawCommits) ||
                    !ulong.TryParse(rawCommits, NumberStyles.None, CultureInfo.InvariantCulture, out ulong commitsValue))
                {
                    return fallback;
                }

                string rawCommit = parts[2];
                string rawDelta = parts.Length == 4 ? parts[3] : string.Empty;

                if (rawCommit.StartsWith("src.", StringComparison.Ordinal))
                {
                    if (rawCommit.Length != 12 || !string.IsNullOrEmpty(rawDelta))
                    {
                        return fallback;
                    }

                    string rawFingerprint = rawCommit.Substring(4);
                    if (!IsHexString(rawFingerprint, 8))
                    {
                        return fallback;
                    }

                    string fp8 = rawFingerprint.ToLowerInvariant();
                    string uiNumber = ComputeFingerprintUiNumber(fp8);
                    return new BuildVersionInfo(
                        base3,
                        uiNumber,
                        "src." + fp8,
                        string.Empty,
                        isGit: false,
                        isDirty: false,
                        isFallback: false,
                        logVersion: base4 + "+src." + fp8,
                        uiVersion: "v" + base3 + "." + uiNumber);
                }

                if (!IsHexString(rawCommit, 7))
                {
                    return fallback;
                }

                string delta8 = string.Empty;
                if (!string.IsNullOrEmpty(rawDelta))
                {
                    if (!IsHexString(rawDelta, 8))
                    {
                        return fallback;
                    }
                    delta8 = rawDelta.ToLowerInvariant();
                }

                string commit7 = rawCommit.ToLowerInvariant();
                string commitsStr = commitsValue.ToString(CultureInfo.InvariantCulture);
                bool isDirty = delta8.Length > 0;
                string logVersion = isDirty
                    ? base4 + "+r" + commitsStr + ".g" + commit7 + "+" + delta8
                    : base4 + "+r" + commitsStr + ".g" + commit7;
                string uiVersion = "v" + base3 + "." + commitsStr;

                return new BuildVersionInfo(
                    base3,
                    commitsStr,
                    commit7,
                    delta8,
                    isGit: true,
                    isDirty: isDirty,
                    isFallback: false,
                    logVersion: logVersion,
                    uiVersion: uiVersion);
            }
            catch
            {
                return fallback;
            }
        }

        public static string ComputeFingerprintUiNumber(string fingerprint8Hex)
        {
            if (!IsHexString(fingerprint8Hex, 8))
            {
                return FallbackUiNumber;
            }

            uint value = uint.Parse(fingerprint8Hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            uint nonNegativeInt32 = value & 0x7FFFFFFFu;
            return nonNegativeInt32.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool TryNormalizeBaseVersion(string rawBase, out string base3, out string base4)
        {
            base3 = null;
            base4 = null;
            if (string.IsNullOrEmpty(rawBase))
            {
                return false;
            }

            string trimmed = rawBase.Trim();
            string[] segments = trimmed.Split('.');
            if (segments.Length < 1 || segments.Length > 4)
            {
                return false;
            }

            string[] normalized = new string[4];
            for (int i = 0; i < 4; i++)
            {
                if (i < segments.Length)
                {
                    if (!IsAsciiDigits(segments[i]) ||
                        !ulong.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out ulong num))
                    {
                        return false;
                    }
                    normalized[i] = num.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    normalized[i] = "0";
                }
            }

            base3 = normalized[0] + "." + normalized[1] + "." + normalized[2];
            base4 = base3 + "." + normalized[3];
            return true;
        }

        private static BuildVersionInfo CreateFallback(string fallbackBaseVersion)
        {
            if (!TryNormalizeBaseVersion(fallbackBaseVersion, out string base3, out string base4))
            {
                base3 = "0.0.0";
                base4 = "0.0.0.0";
            }

            return new BuildVersionInfo(
                base3,
                FallbackUiNumber,
                FallbackCommitMarker,
                string.Empty,
                isGit: false,
                isDirty: false,
                isFallback: true,
                logVersion: base4 + "+" + FallbackCommitMarker,
                uiVersion: "v" + base3 + "." + FallbackUiNumber);
        }

        private static bool IsAsciiDigits(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }
            return true;
        }

        public static bool IsHexString(string value, int expectedLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length != expectedLength)
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool isHex = (c >= '0' && c <= '9') ||
                             (c >= 'a' && c <= 'f') ||
                             (c >= 'A' && c <= 'F');
                if (!isHex)
                {
                    return false;
                }
            }
            return true;
        }

        private static void EmitLog(string message, Action<string> logger)
        {
            if (logger != null)
            {
                logger(message);
                return;
            }

#if UNITY_5_3_OR_NEWER
            UnityEngine.Debug.Log(message);
#else
            Console.WriteLine(message);
#endif
        }

        private static string GetDefaultFallbackBaseVersion()
        {
#if UNITY_5_3_OR_NEWER
            try
            {
                return UnityEngine.Application.version;
            }
            catch
            {
                return "0.0.0";
            }
#else
            try
            {
                Assembly assembly = Assembly.GetEntryAssembly() ?? typeof(BuildVersion).Assembly;
                foreach (AssemblyMetadataAttribute attr in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (attr.Key == "PCRCalcBaseVersion" && !string.IsNullOrWhiteSpace(attr.Value))
                    {
                        return attr.Value;
                    }
                }

                AssemblyInformationalVersionAttribute infoAttr =
                    assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                if (infoAttr != null && !string.IsNullOrWhiteSpace(infoAttr.InformationalVersion))
                {
                    string ver = infoAttr.InformationalVersion;
                    int plusIdx = ver.IndexOf('+');
                    if (plusIdx > 0)
                    {
                        ver = ver.Substring(0, plusIdx);
                    }
                    if (TryNormalizeBaseVersion(ver, out _, out _))
                    {
                        return ver;
                    }
                }
            }
            catch
            {
                // Ignore reflection errors and fall back to default.
            }

            return "0.0.0";
#endif
        }

        private static string ReadResourceText()
        {
#if UNITY_5_3_OR_NEWER
            try
            {
                UnityEngine.TextAsset asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>(ResourceName);
                return asset != null ? asset.text : null;
            }
            catch
            {
                return null;
            }
#else
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, ResourceFileName);
                if (!File.Exists(path))
                {
                    return null;
                }
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                return null;
            }
#endif
        }
    }
}

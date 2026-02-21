using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Browser {

    /// <summary>
    /// Detects whether the current process is running under Wine/Proton.
    /// </summary>
    internal static class WineDetector {

        private static readonly Lazy<bool> _isWine = new Lazy<bool>(DetectWine);

        public static bool IsWine => _isWine.Value;

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        private static bool DetectWine() {
            try {
                IntPtr ntdll = GetModuleHandle("ntdll.dll");
                if (ntdll == IntPtr.Zero) return false;

                return GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero;
            } catch {
                return false;
            }
        }

    }

    /// <summary>
    /// Locates an installed Chromium-based browser without downloading or bundling one.
    /// </summary>
    public static class BrowserLocator {

        private static readonly string[] RegistryExecutables = {
            "msedge.exe",
            "chrome.exe",
            "brave.exe",
            "chromium.exe"
        };

        private static readonly string[] EnvironmentOverrides = {
            "BLISH_BROWSER_EXECUTABLE",
            "PUPPETEER_EXECUTABLE_PATH",
            "CHROME_PATH",
            "BROWSER_PATH"
        };

        /// <summary>
        /// Returns the first browser executable that can be found, or <c>null</c> if none exists.
        /// </summary>
        public static string FindExecutable(string configuredPath) {
            if (!string.IsNullOrWhiteSpace(configuredPath)) {
                string cleaned = CleanPath(configuredPath);
                if (File.Exists(cleaned)) return cleaned;
            }

            foreach (string variable in EnvironmentOverrides) {
                string candidate = CleanPath(Environment.GetEnvironmentVariable(variable));
                if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate)) return candidate;
            }

            foreach (string candidate in GetRegistryCandidates()) {
                if (File.Exists(candidate)) return candidate;
            }

            foreach (string candidate in GetCommonPathCandidates()) {
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        /// <summary>
        /// Lists the well-known locations checked during auto-detection (used for diagnostics).
        /// </summary>
        public static IReadOnlyList<string> GetSearchSummary() {
            var summary = new List<string>();
            summary.AddRange(EnvironmentOverrides);
            summary.Add("Registry App Paths (msedge.exe, chrome.exe, brave.exe, chromium.exe)");
            summary.AddRange(GetCommonPathCandidates());
            return summary;
        }

        private static string CleanPath(string path) {
            if (string.IsNullOrWhiteSpace(path)) return null;

            path = path.Trim();
            if (path.Length >= 2 && path[0] == '"' && path[path.Length - 1] == '"') {
                path = path.Substring(1, path.Length - 2).Trim();
            }

            try {
                return Environment.ExpandEnvironmentVariables(path);
            } catch {
                return path;
            }
        }

        private static IEnumerable<string> GetRegistryCandidates() {
            string[] roots = {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"
            };

            foreach (string executable in RegistryExecutables) {
                foreach (string root in roots) {
                    string keyPath = $@"{root}\{executable}";

                    foreach (string hive in new[] { "HKLM", "HKCU" }) {
                        string value = null;
                        try {
                            value = Microsoft.Win32.Registry.GetValue($@"{hive}\{keyPath}", string.Empty, null) as string;
                        } catch {
                            // Registry access can be restricted; fall through to the next candidate.
                        }

                        string cleaned = CleanPath(value);
                        if (!string.IsNullOrEmpty(cleaned)) yield return cleaned;
                    }
                }
            }
        }

        private static IEnumerable<string> GetCommonPathCandidates() {
            var roots = new List<string>();

            void AddRoot(Environment.SpecialFolder folder, string suffix) {
                try {
                    string root = Environment.GetFolderPath(folder);
                    if (!string.IsNullOrEmpty(root)) roots.Add(Path.Combine(root, suffix));
                } catch {
                    // Ignore unavailable special folders.
                }
            }

            void AddEnvRoot(string variable, string suffix) {
                string root = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrWhiteSpace(root)) roots.Add(Path.Combine(root, suffix));
            }

            var relativePaths = new[] {
                @"Microsoft\Edge\Application\msedge.exe",
                @"Google\Chrome\Application\chrome.exe",
                @"BraveSoftware\Brave-Browser\Application\brave.exe",
                @"Chromium\Application\chrome.exe"
            };

            var rootFolders = new List<string>();
            AddRoot(Environment.SpecialFolder.ProgramFilesX86, string.Empty);
            AddRoot(Environment.SpecialFolder.ProgramFiles, string.Empty);
            AddRoot(Environment.SpecialFolder.LocalApplicationData, string.Empty);
            AddEnvRoot("ProgramFiles(x86)", string.Empty);
            AddEnvRoot("ProgramFiles", string.Empty);
            AddEnvRoot("LOCALAPPDATA", string.Empty);

            foreach (string root in rootFolders) {
                if (string.IsNullOrWhiteSpace(root)) continue;
                foreach (string relative in relativePaths) {
                    yield return Path.Combine(root, relative);
                }
            }

            // Common Linux locations, reachable from a Wine/Proton process through the Z: drive.
            var linuxPaths = new[] {
                "/usr/bin/google-chrome",
                "/usr/bin/google-chrome-stable",
                "/usr/bin/chromium",
                "/usr/bin/chromium-browser",
                "/usr/bin/microsoft-edge",
                "/usr/bin/microsoft-edge-stable",
                "/usr/bin/brave-browser",
                "/snap/bin/chromium",
                "/var/lib/flatpak/exports/bin/com.google.Chrome",
                "/var/lib/flatpak/exports/bin/org.chromium.Chromium"
            };

            foreach (string linuxPath in linuxPaths) {
                yield return linuxPath.Replace('/', '\\');
                yield return @"Z:" + linuxPath.Replace('/', '\\');
            }
        }

    }

}

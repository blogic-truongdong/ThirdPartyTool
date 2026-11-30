using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ThirdPartyTool.Update
{
    /// <summary>
    /// The version.json published as an asset of each GitHub release (see Tools\Publish-Release.ps1).
    /// </summary>
    public class UpdateManifest
    {
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("date")] public string Date { get; set; }
        /// <summary>File name of the zip asset in the same release.</summary>
        [JsonProperty("package")] public string Package { get; set; }
        [JsonProperty("sha256")] public string Sha256 { get; set; }
        /// <summary>True: the tool cannot be used until it is updated.</summary>
        [JsonProperty("mandatory")] public bool Mandatory { get; set; }
        [JsonProperty("notes")] public List<string> Notes { get; set; }

        [JsonIgnore] public Version ParsedVersion { get; set; }
    }

    /// <summary>
    /// Self-update from the latest GitHub release of the tool:
    ///   1. read releases/latest/download/version.json,
    ///   2. download the zip it names and check its SHA-256,
    ///   3. rename each file being replaced to *.update-old (Windows allows renaming a running exe/dll),
    ///      copy the new file in, and roll everything back if any step fails,
    ///   4. start the new exe and exit; the next start deletes the *.update-old files.
    /// Files that are not in the zip (Logs, ...) are left alone.
    /// </summary>
    public static class AppUpdater
    {
        public const string GitHubRepo = "blogic-truongdong/ThirdPartyTool";
        public const string ManifestFileName = "version.json";
        public const string OldFileSuffix = ".update-old";
        public const string NoUpdateArg = "--no-update";
        public const string UpdatedFromArg = "--updated-from";

        /// <summary>Points the updater at another folder (testing). Debug builds only check when this is set.</summary>
        public const string BaseUrlEnvironmentVariable = "THIRDPARTYTOOL_UPDATE_BASEURL";

        private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

        public static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version;

        public static string InstallDirectory => Path.GetDirectoryName(Application.ExecutablePath);

        public static string WorkDirectory => Path.Combine(Path.GetTempPath(), "ThirdPartyTool_update");

        /// <summary>Folder URL (ending in '/') that holds version.json and the zip.</summary>
        public static string BaseUrl
        {
            get
            {
                string overrideUrl = Environment.GetEnvironmentVariable(BaseUrlEnvironmentVariable);
                if (!string.IsNullOrWhiteSpace(overrideUrl))
                    return overrideUrl.Trim().TrimEnd('/') + "/";
                return $"https://github.com/{GitHubRepo}/releases/latest/download/";
            }
        }

        /// <summary>
        /// Release builds always check. Debug builds (bin\Debug of a developer) only check when the
        /// override variable is set, so a developer's build is never replaced by the published one.
        /// </summary>
        public static bool IsEnabled(string[] args)
        {
            if (args != null && args.Any(a => string.Equals(a, NoUpdateArg, StringComparison.OrdinalIgnoreCase)))
                return false;
#if DEBUG
            return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BaseUrlEnvironmentVariable));
#else
            return true;
#endif
        }

        /// <summary>Returns the manifest when a newer version is published, otherwise null.</summary>
        public static async Task<UpdateManifest> CheckAsync(Version current)
        {
            using (HttpClient http = CreateClient(CheckTimeout))
            {
                string json = await http.GetStringAsync(BaseUrl + ManifestFileName).ConfigureAwait(false);
                UpdateManifest manifest = JsonConvert.DeserializeObject<UpdateManifest>(json);

                if (manifest == null || !System.Version.TryParse(manifest.Version, out Version published))
                    throw new InvalidDataException($"{ManifestFileName} has no valid \"version\".");
                if (string.IsNullOrWhiteSpace(manifest.Package) || string.IsNullOrWhiteSpace(manifest.Sha256))
                    throw new InvalidDataException($"{ManifestFileName} must name the \"package\" and its \"sha256\".");
                if (manifest.Package.IndexOfAny(new[] { '/', '\\' }) >= 0 || manifest.Package.Contains(".."))
                    throw new InvalidDataException($"{ManifestFileName} \"package\" must be a plain file name.");

                manifest.ParsedVersion = published;
                if (manifest.Notes == null)
                    manifest.Notes = new List<string>();

                return published > current ? manifest : null;
            }
        }

        /// <summary>
        /// Downloads and unpacks the package. Returns the folder whose layout matches the install folder.
        /// </summary>
        public static async Task<string> DownloadAsync(UpdateManifest manifest, IProgress<int> progress, CancellationToken cancel)
        {
            string work = WorkDirectory;
            if (Directory.Exists(work))
                Directory.Delete(work, true);
            Directory.CreateDirectory(work);

            string zipPath = Path.Combine(work, "package.zip");
            using (HttpClient http = CreateClient(DownloadTimeout))
            using (HttpResponseMessage response = await http.GetAsync(BaseUrl + Uri.EscapeDataString(manifest.Package),
                HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;

                using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (FileStream target = File.Create(zipPath))
                {
                    byte[] buffer = new byte[81920];
                    long received = 0;
                    int lastPercent = -1;
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer, 0, read, cancel).ConfigureAwait(false);
                        received += read;
                        if (total.HasValue && total.Value > 0)
                        {
                            int percent = (int)(received * 100 / total.Value);
                            if (percent != lastPercent)
                            {
                                lastPercent = percent;
                                progress?.Report(percent);
                            }
                        }
                    }
                }
            }

            string actualHash = ComputeSha256(zipPath);
            if (!string.Equals(actualHash, manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded update is damaged (SHA-256 does not match). Please try again later.");

            string extracted = Path.Combine(work, "files");
            // .NET Framework 4.6.2+ refuses entries that would land outside this folder.
            ZipFile.ExtractToDirectory(zipPath, extracted);

            // Accept a zip that wraps everything in one top folder.
            string root = extracted;
            if (Directory.GetFiles(root).Length == 0 && Directory.GetDirectories(root).Length == 1)
                root = Directory.GetDirectories(root)[0];

            string exeName = Path.GetFileName(Application.ExecutablePath);
            if (!File.Exists(Path.Combine(root, exeName)))
                throw new InvalidDataException($"The update package does not contain {exeName}.");

            return root;
        }

        /// <summary>
        /// Copies every file of <paramref name="sourceRoot"/> over <paramref name="installDirectory"/>.
        /// All or nothing: on any error the files already replaced are put back and the error is rethrown.
        /// </summary>
        public static void Apply(string sourceRoot, string installDirectory)
        {
            sourceRoot = Path.GetFullPath(sourceRoot).TrimEnd('\\') + "\\";
            installDirectory = Path.GetFullPath(installDirectory);

            List<string> renamed = new List<string>();
            List<string> copied = new List<string>();
            try
            {
                foreach (string source in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
                {
                    string relative = source.Substring(sourceRoot.Length);
                    string target = Path.Combine(installDirectory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));

                    if (File.Exists(target))
                    {
                        string old = target + OldFileSuffix;
                        if (File.Exists(old))
                        {
                            File.SetAttributes(old, FileAttributes.Normal);
                            File.Delete(old);
                        }
                        File.Move(target, old);
                        renamed.Add(target);
                    }

                    File.Copy(source, target);
                    copied.Add(target);
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Error("**** Update: copying the new files failed, restoring the old ones.", ex);
                foreach (string target in copied)
                {
                    try { File.Delete(target); }
                    catch (Exception deleteEx) { BLogicLogger.Error($"**** Update rollback: could not delete {target}", deleteEx); }
                }
                foreach (string target in renamed)
                {
                    try { File.Move(target + OldFileSuffix, target); }
                    catch (Exception moveEx) { BLogicLogger.Error($"**** Update rollback: could not restore {target}", moveEx); }
                }
                throw;
            }
        }

        /// <summary>Starts the (new) exe. The caller must exit right after.</summary>
        public static void StartNewVersion(Version previous)
        {
            // UseShellExecute=false: the child inherits this process's elevation, no second UAC prompt.
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, $"{UpdatedFromArg} {previous}")
            {
                UseShellExecute = false,
                WorkingDirectory = InstallDirectory
            });
        }

        /// <summary>
        /// Deletes the *.update-old files and the download folder left by an update. Runs in the background
        /// and retries for a few seconds, because the previous process may still be exiting.
        /// </summary>
        public static void CleanupInBackground()
        {
            string installDirectory = InstallDirectory;
            Task.Run(() =>
            {
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    if (DeleteOldFiles(installDirectory) == 0)
                        break;
                    Thread.Sleep(1000);
                }
                try
                {
                    if (Directory.Exists(WorkDirectory))
                        Directory.Delete(WorkDirectory, true);
                }
                catch (Exception ex)
                {
                    BLogicLogger.Debug($"Update cleanup: could not delete {WorkDirectory}: {ex.Message}");
                }
            });
        }

        /// <summary>Returns how many *.update-old files are still there.</summary>
        public static int DeleteOldFiles(string installDirectory)
        {
            int remaining = 0;
            string[] files;
            try
            {
                files = Directory.GetFiles(installDirectory, "*" + OldFileSuffix, SearchOption.AllDirectories);
            }
            catch (Exception ex)
            {
                BLogicLogger.Debug($"Update cleanup: could not list {installDirectory}: {ex.Message}");
                return 0;
            }

            foreach (string file in files)
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                catch (Exception)
                {
                    remaining++;
                }
            }
            return remaining;
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static HttpClient CreateClient(TimeSpan timeout)
        {
            // Older Windows / .NET defaults may not offer TLS 1.2, which GitHub requires.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            HttpClient http = new HttpClient { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ThirdPartyTool-Updater");
            http.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            return http;
        }
    }
}

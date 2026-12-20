using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace G502Battery
{
    internal static class GitHubUpdates
    {
        private const string Executable = "G502Battery.exe";
        private const string HashFile = "sha256.txt";
        private const int MaximumAssetBytes = 4 * 1024 * 1024;
        private static readonly string CacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "G502Battery", "GitHub", BuildInfo.Repository.Replace('/', Path.DirectorySeparatorChar));

        internal static bool Enabled { get { return BuildInfo.Repository.Length != 0; } }
        internal static string LauncherPath { get { return Path.Combine(CacheDirectory, Executable); } }
        internal static Version CurrentVersion { get { return typeof(GitHubUpdates).Assembly.GetName().Version; } }

        internal static bool HandOffAtStartup(string executablePath, string[] args)
        {
            if (!Enabled)
                return false;
            try
            {
                int processId;
                if (args.Length == 2 && args[0] == "--after-process" && int.TryParse(args[1], out processId))
                {
                    try
                    {
                        using (var parent = Process.GetProcessById(processId))
                            parent.WaitForExit(15000);
                    }
                    catch (ArgumentException) { }
                }

                Directory.CreateDirectory(CacheDirectory);
                if (!File.Exists(LauncherPath))
                {
                    string temporary = Path.Combine(CacheDirectory, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        File.Copy(executablePath, temporary);
                        File.Move(temporary, LauncherPath);
                    }
                    catch (IOException)
                    {
                        if (!File.Exists(LauncherPath))
                            throw;
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }
                }

                string cached = FindNewerCache(CacheDirectory, CurrentVersion);
                if (cached == null)
                    return false;
                Start(cached, null);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (Win32Exception) { return false; }
        }

        internal static string DownloadLatest()
        {
            string root = CacheDirectory;
            Directory.CreateDirectory(root);
            string cached = FindNewerCache(root, CurrentVersion);
            if (cached != null)
                return cached;

            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var metadataUrl = new Uri("https://api.github.com/repos/" + BuildInfo.Repository + "/releases/latest");
            Release release;
            using (var response = Get(metadataUrl, true))
            using (var stream = response.GetResponseStream())
                release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);

            Version version;
            if (release == null || release.Draft || release.Prerelease || !TryReadTag(release.Tag, out version) || version <= CurrentVersion)
                return null;
            var asset = (release.Assets ?? new ReleaseAsset[0]).FirstOrDefault(item => item.Name == Executable && item.State == "uploaded");
            if (asset == null || !IsDigest(asset.Digest) || asset.Size <= 0 || asset.Size > MaximumAssetBytes)
                throw new InvalidDataException("The release has no verified Windows executable.");

            // Build the URL from the pinned repository and validated tag, not from arbitrary release metadata.
            var assetUrl = new Uri("https://github.com/" + BuildInfo.Repository + "/releases/download/" + release.Tag + "/" + Executable);
            using (var response = Get(assetUrl, false))
            using (var stream = response.GetResponseStream())
                return Stage(root, version, asset.Digest, asset.Size, stream);
        }

        internal static string Stage(string root, Version version, string digest, int bytes, Stream source)
        {
            if (!IsDigest(digest) || bytes <= 0 || bytes > MaximumAssetBytes)
                throw new InvalidDataException("Invalid release asset metadata.");
            var temporary = Directory.CreateDirectory(Path.Combine(root, "pending-" + Guid.NewGuid().ToString("N")));
            string finalDirectory = Path.Combine(root, "v" + version.ToString(3));
            string path = Path.Combine(temporary.FullName, Executable);
            try
            {
                using (var output = File.Create(path))
                {
                    var buffer = new byte[16384];
                    int count, total = 0;
                    while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        total += count;
                        if (total > bytes)
                            throw new InvalidDataException("The download exceeds the published file size.");
                        output.Write(buffer, 0, count);
                    }
                    if (total != bytes)
                        throw new InvalidDataException("The download is incomplete.");
                }
                if (!Verify(path, version, digest))
                    throw new InvalidDataException("The program version or SHA-256 digest does not match the release.");
                File.WriteAllText(Path.Combine(temporary.FullName, HashFile), digest);
                if (Directory.Exists(finalDirectory))
                {
                    if (!Verify(Path.Combine(finalDirectory, Executable), version, digest))
                        throw new InvalidDataException("This version already exists with different contents.");
                    File.WriteAllText(Path.Combine(finalDirectory, HashFile), digest);
                }
                else
                {
                    Directory.Move(temporary.FullName, finalDirectory);
                }
                return Path.Combine(finalDirectory, Executable);
            }
            finally
            {
                if (Directory.Exists(temporary.FullName))
                {
                    File.Delete(path);
                    File.Delete(Path.Combine(temporary.FullName, HashFile));
                    Directory.Delete(temporary.FullName);
                }
            }
        }

        internal static string FindNewerCache(string root, Version current)
        {
            string newest = null;
            foreach (var directory in Directory.EnumerateDirectories(root, "v*"))
            {
                Version version;
                if (!TryReadTag(Path.GetFileName(directory), out version) || version <= current)
                    continue;
                string executable = Path.Combine(directory, Executable);
                string checksum = Path.Combine(directory, HashFile);
                if (!File.Exists(checksum) || !Verify(executable, version, File.ReadAllText(checksum)))
                    continue;
                newest = executable;
                current = version;
            }
            return newest;
        }

        internal static void Start(string executablePath, int? afterProcess)
        {
            var start = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath),
                Arguments = afterProcess.HasValue ? "--after-process " + afterProcess.Value.ToString(CultureInfo.InvariantCulture) : ""
            };
            using (var child = Process.Start(start))
                if (child == null)
                    throw new IOException("Windows did not start the downloaded program.");
        }

        internal static bool TryReadTag(string tag, out Version version)
        {
            version = null;
            return tag != null && Regex.IsMatch(tag, @"\Av(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z") &&
                Version.TryParse(tag.Substring(1) + ".0", out version);
        }

        private static bool IsDigest(string digest)
        {
            return digest != null && Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z");
        }

        private static bool Verify(string executable, Version expectedVersion, string digest)
        {
            if (!IsDigest(digest) || !File.Exists(executable))
                return false;
            var version = FileVersionInfo.GetVersionInfo(executable);
            if (new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart) != expectedVersion)
                return false;
            using (var sha = SHA256.Create())
            using (var input = File.OpenRead(executable))
                return string.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-", ""), digest.Substring(7), StringComparison.OrdinalIgnoreCase);
        }

        private static HttpWebResponse Get(Uri url, bool metadata)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "G502Battery/" + CurrentVersion.ToString(3);
            request.Timeout = 12000;
            request.ReadWriteTimeout = 12000;
            request.AllowAutoRedirect = !metadata;
            if (metadata)
            {
                request.Accept = "application/vnd.github+json";
                request.Headers["X-GitHub-Api-Version"] = "2022-11-28";
            }
            var response = (HttpWebResponse)request.GetResponse();
            if (response.StatusCode == HttpStatusCode.OK && response.ResponseUri.Scheme == Uri.UriSchemeHttps)
                return response;
            response.Dispose();
            throw new WebException("GitHub did not return a valid HTTPS response.");
        }

        [DataContract]
        private sealed class Release
        {
            [DataMember(Name = "tag_name")] public string Tag { get; set; }
            [DataMember(Name = "draft")] public bool Draft { get; set; }
            [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
            [DataMember(Name = "assets")] public ReleaseAsset[] Assets { get; set; }
        }

        [DataContract]
        private sealed class ReleaseAsset
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "state")] public string State { get; set; }
            [DataMember(Name = "digest")] public string Digest { get; set; }
            [DataMember(Name = "size")] public int Size { get; set; }
        }
    }
}

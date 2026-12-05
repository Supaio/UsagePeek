using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UsagePeek
{
    internal static class AntigravityCliQuota
    {
        private const int MaximumOutputLength = 128 * 1024;
        private static readonly Version MinimumVersion = new Version(1, 1, 11);
        private static readonly Regex VersionLine = new Regex(
            @"^(?:(?:Antigravity CLI|agy)\s+)?v?(\d+\.\d+\.\d+)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static SourceQuotaSnapshot Read(CancellationToken cancellation)
        {
            string executable = FindExecutable();
            if (executable == null || !SupportsQuotaQuery(Run(executable, "--version", 4000, cancellation)))
                return null;

            string response = Run(executable, "-p /usage --output-format json", 24000, cancellation);
            return SourceQuotaStatusLine.ParseAntigravityCli(response, DateTime.UtcNow);
        }

        internal static bool SupportsQuotaQuery(string output)
        {
            Match match = VersionLine.Match((output ?? string.Empty).Trim());
            Version version;
            return match.Success && Version.TryParse(match.Groups[1].Value, out version) &&
                version >= MinimumVersion;
        }

        private static string FindExecutable()
        {
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "agy", "bin", "agy.exe");
            if (Path.IsPathRooted(local) && File.Exists(local)) return local;

            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string entry in path.Split(Path.PathSeparator))
            {
                string directory = entry.Trim().Trim('"');
                try
                {
                    if (!Path.IsPathRooted(directory)) continue;
                    string candidate = Path.Combine(directory, "agy.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        private static string Run(string executable, string arguments, int timeout, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(executable, arguments)
            {
                WorkingDirectory = Path.GetDirectoryName(executable),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            try
            {
                using (Process process = Process.Start(start))
                {
                    if (process == null) return null;
                    try
                    {
                        using (cancellation.Register(delegate { Stop(process); }))
                        {
                            process.StandardInput.Close();
                            process.ErrorDataReceived += delegate { };
                            process.BeginErrorReadLine();
                            StreamReader reader = process.StandardOutput;
                            Task<string> output = Task.Run(() => ReadOutput(reader));
                            Stopwatch elapsed = Stopwatch.StartNew();
                            if (!process.WaitForExit(timeout)) return null;
                            cancellation.ThrowIfCancellationRequested();
                            int remaining = Math.Max(0, timeout - (int)elapsed.ElapsedMilliseconds);
                            return process.ExitCode == 0 && output.Wait(remaining, cancellation)
                                ? output.Result : null;
                        }
                    }
                    finally { Stop(process); }
                }
            }
            catch (Win32Exception) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static string ReadOutput(StreamReader reader)
        {
            try
            {
                char[] buffer = new char[MaximumOutputLength + 1];
                int length = reader.ReadBlock(buffer, 0, buffer.Length);
                return length <= MaximumOutputLength ? new string(buffer, 0, length) : null;
            }
            catch (IOException) { return null; }
            catch (ObjectDisposedException) { return null; }
        }

        private static void Stop(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace UsagePeek
{
    internal enum AntigravityModelAccess { Unknown, Basic, Paid }

    internal static class AntigravityCliQuota
    {
        private const int MaximumOutputLength = 128 * 1024;
        private static readonly Version MinimumVersion = new Version(1, 1, 11);
        private static readonly Version UsageCommandVersion = new Version(1, 5, 22);
        private static readonly Regex VersionLine = new Regex(
            @"^(?:(?:Antigravity CLI|agy)\s+)?v?(\d+\.\d+\.\d+)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static SourceQuotaSnapshot Read(CancellationToken cancellation)
        {
            return Read(FindExecutable(), cancellation);
        }

        internal static SourceQuotaSnapshot Read(string executable, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (executable == null) return null;

            // CREATE_NO_WINDOW applies to agy.exe itself. A helper it launches can still
            // request a console. Keep both invocations on one never-activated Win32 desktop.
            string name = "UsagePeek-Quota-" + Guid.NewGuid().ToString("N");
            IntPtr desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, DesktopCreateWindow, IntPtr.Zero);
            if (desktop == IntPtr.Zero) return null;
            try
            {
                string arguments = QuotaArguments(Run(executable, "--version", name, 4000, cancellation));
                if (arguments == null) return null;
                string response = Run(executable, arguments, name, 24000, cancellation);
                SourceQuotaSnapshot quota = SourceQuotaStatusLine.ParseAntigravityCli(response, DateTime.UtcNow);
                if (quota != null && arguments == "usage --json" &&
                    quota.FindWindow(AntigravityQuotaBuckets.GeminiWeekly) != null)
                {
                    // Model availability is optional. A failed lookup must not discard a good balance.
                    try { quota.ModelAccess = ReadModelAccess(Run(executable, "models", name, 6000, cancellation)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return quota;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally { CloseDesktop(desktop); }
        }

        internal static AntigravityModelAccess ReadModelAccess(string output)
        {
            // "agy models" lists available IDs in column one. Never match descriptions,
            // model names from past sessions or the word "Pro" in a Gemini model name.
            bool helium = false, hydrogen = false, unknown = false;
            using (var lines = new StringReader(output ?? string.Empty))
            {
                string line;
                while ((line = lines.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string id = line.Trim().Split(new[] { '\t', ' ' }, 2)[0].ToLowerInvariant();
                    if (Regex.IsMatch(id, @"^(?:gemini-(?:4-)?(?:neon|carbon)|claude-(?:sonnet|opus)|gpt-[0-9])(?:[.-][a-z0-9.-]+)?$"))
                        return AntigravityModelAccess.Paid;
                    if (Regex.IsMatch(id, @"^gemini-(?:4-)?helium(?:-(?:low|medium|high|xhigh))?$")) helium = true;
                    else if (Regex.IsMatch(id, @"^gemini-(?:4-)?hydrogen(?:-(?:low|medium|high|xhigh))?$")) hydrogen = true;
                    else unknown = true;
                }
            }
            return helium && hydrogen && !unknown ? AntigravityModelAccess.Basic : AntigravityModelAccess.Unknown;
        }

        internal static string QuotaArguments(string output)
        {
            Match match = VersionLine.Match((output ?? string.Empty).Trim());
            Version version;
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version) ||
                version < MinimumVersion) return null;
            return version >= UsageCommandVersion ? "usage --json" : "-p /usage --output-format json";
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

        private static string Run(string executable, string arguments, string desktop, int timeout,
            CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var security = new SecurityAttributes
            {
                Size = Marshal.SizeOf(typeof(SecurityAttributes)), InheritHandle = 1
            };
            using (SafeFileHandle nul = CreateFile("NUL", GenericReadWrite, FileShare.ReadWrite,
                ref security, FileMode.Open, 0, IntPtr.Zero))
            using (var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable))
            {
                if (nul.IsInvalid) return null;
                var start = new StartupInfo
                {
                    Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = desktop,
                    Flags = StartUseStdHandles | StartUseShowWindow | StartForceOffFeedback, ShowWindow = 0,
                    StdInput = nul.DangerousGetHandle(), StdError = nul.DangerousGetHandle(),
                    StdOutput = output.ClientSafePipeHandle.DangerousGetHandle()
                };
                var command = new StringBuilder("\"" + executable + "\" " + arguments);
                ProcessInfo process;
                if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true, CreateNoWindow,
                    IntPtr.Zero, Path.GetDirectoryName(executable), ref start, out process)) return null;
                CloseHandle(process.Thread);
                try
                {
                    output.DisposeLocalCopyOfClientHandle();
                    return ReadOutput(process.Process, output, timeout, cancellation);
                }
                finally
                {
                    if (WaitForSingleObject(process.Process, 0) == WaitTimeout)
                        TerminateProcess(process.Process, 1);
                    CloseHandle(process.Process);
                }
            }
        }

        // Drain the bounded pipe while the CLI runs. Don't depend on EOF: a helper
        // can keep a copy of the output handle after the quota command has exited.
        private static string ReadOutput(IntPtr process, AnonymousPipeServerStream output, int timeout,
            CancellationToken cancellation)
        {
            var elapsed = Stopwatch.StartNew();
            byte[] buffer = new byte[MaximumOutputLength + 1];
            int length = 0;
            bool exited = false;
            while (elapsed.ElapsedMilliseconds < timeout)
            {
                cancellation.ThrowIfCancellationRequested();
                int available;
                if (PeekNamedPipe(output.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out available, IntPtr.Zero) &&
                    available > 0)
                {
                    int read = output.Read(buffer, length, Math.Min(available, buffer.Length - length));
                    if (read == 0 || (length += read) > MaximumOutputLength) return null;
                    continue;
                }
                if (exited)
                {
                    int code;
                    return GetExitCodeProcess(process, out code) && code == 0
                        ? Encoding.UTF8.GetString(buffer, 0, length).TrimStart('\uFEFF') : null;
                }
                uint result = WaitForSingleObject(process, 25);
                if (result != 0 && result != WaitTimeout) return null;
                exited = result == 0;
            }
            return null;
        }

        private const uint DesktopCreateWindow = 0x0002, CreateNoWindow = 0x08000000;
        private const uint GenericReadWrite = 0xC0000000, WaitTimeout = 258;
        private const int StartUseShowWindow = 1, StartForceOffFeedback = 0x80, StartUseStdHandles = 0x100;

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            public int Size;
            public IntPtr Descriptor;
            public int InheritHandle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved;
            public string Desktop;
            public IntPtr Title;
            public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr ReservedBytes, StdInput, StdOutput, StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
            ref SecurityAttributes security, FileMode mode, int flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string executable, StringBuilder command, IntPtr processAttributes,
            IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref StartupInfo startup, out ProcessInfo process);
        [DllImport("kernel32.dll")]
        private static extern bool PeekNamedPipe(SafePipeHandle pipe, IntPtr buffer, int size, IntPtr read,
            out int available, IntPtr remaining);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")]
        private static extern bool GetExitCodeProcess(IntPtr process, out int code);
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Finvia.BackupNative
{
    public static class FsGuard
    {
        private const int ERROR_ALREADY_EXISTS = 183;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateDirectoryW(string lpPathName, IntPtr lpSecurityAttributes);

        public static void AssertNoReparsePoint(string pathToCheck)
        {
            if (string.IsNullOrWhiteSpace(pathToCheck))
                throw new ArgumentException("Path cannot be empty.", "pathToCheck");

            string resolved = Path.GetFullPath(pathToCheck);
            string root = Path.GetPathRoot(resolved);
            string current = resolved;
            while (!string.IsNullOrEmpty(current) && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    FileAttributes attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new IOException("Refusing reparse point/symlink path: " + current);
                    }
                }
                current = Path.GetDirectoryName(current);
            }
        }

        public static void CreateDirectoryExclusive(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path cannot be empty.", "path");

            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parent))
            {
                AssertNoReparsePoint(parent);
            }

            if (!CreateDirectoryW(fullPath, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_ALREADY_EXISTS)
                {
                    throw new IOException("Refusing to reuse existing directory (ERROR_ALREADY_EXISTS): " + fullPath);
                }
                throw new Win32Exception(err, "CreateDirectoryW failed for: " + fullPath);
            }

            AssertNoReparsePoint(fullPath);
        }

        public static void AssertRestrictedDirectoryAcl(string path)
        {
            AssertNoReparsePoint(path);
            SecurityIdentifier currentSid = WindowsIdentity.GetCurrent().User;
            DirectorySecurity acl = Directory.GetAccessControl(path);
            if (!acl.AreAccessRulesProtected)
            {
                throw new UnauthorizedAccessException("Directory must disable ACL inheritance: " + path);
            }

            AuthorizationRuleCollection rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier));
            if (rules.Count == 0)
            {
                throw new UnauthorizedAccessException("Directory has no access rules: " + path);
            }

            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.IsInherited)
                {
                    throw new UnauthorizedAccessException("Directory contains inherited ACL rule for " + rule.IdentityReference + ": " + path);
                }
                if (!rule.IdentityReference.Equals(currentSid))
                {
                    throw new UnauthorizedAccessException("Directory grants unexpected ACL access to " + rule.IdentityReference + ": " + path);
                }
                if (rule.AccessControlType != AccessControlType.Allow)
                {
                    throw new UnauthorizedAccessException("Directory contains non-Allow ACL rule: " + path);
                }
            }
        }

        public static void NewRestrictedDirectoryExclusive(string path)
        {
            CreateDirectoryExclusive(path);

            SecurityIdentifier currentSid = WindowsIdentity.GetCurrent().User;
            DirectorySecurity acl = Directory.GetAccessControl(path);
            acl.SetAccessRuleProtection(true, false);
            AuthorizationRuleCollection existing = acl.GetAccessRules(true, false, typeof(SecurityIdentifier));
            foreach (FileSystemAccessRule rule in existing)
            {
                acl.RemoveAccessRule(rule);
            }

            var allowRule = new FileSystemAccessRule(
                currentSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);
            acl.SetAccessRule(allowRule);
            Directory.SetAccessControl(path, acl);

            AssertRestrictedDirectoryAcl(path);
        }

        public static void WriteCreateOnlyUtf8File(string path, string content)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            {
                throw new DirectoryNotFoundException("Parent directory does not exist: " + parent);
            }
            AssertNoReparsePoint(parent);

            byte[] bytes = new UTF8Encoding(false).GetBytes(content);
            using (var fs = File.Open(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush();
            }
        }
    }

    public sealed class JobContainedProcess : IDisposable
    {
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint STARTF_USESHOWWINDOW = 0x00000001;
        private const uint STARTF_USESTDHANDLES = 0x00000100;
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint WAIT_OBJECT_0 = 0x00000000;
        private const uint STILL_ACTIVE = 259;

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bInheritHandle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOW
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public uint dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int JobObjectInfoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION lpJobObjectInfo, int cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateProcessW(
            string lpApplicationName,
            StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFOW lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr hThread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private IntPtr _hJob;
        private IntPtr _hProcess;
        private readonly FileStream _stdinStream;
        private readonly FileStream _stdoutStream;
        private readonly FileStream _stderrStream;
        private readonly StreamWriter _stdinWriter;
        private readonly StreamReader _stdoutReader;
        private readonly Task<string> _stderrTask;
        private bool _disposed;

        public int ProcessId { get; private set; }

        private JobContainedProcess(
            IntPtr hJob,
            IntPtr hProcess,
            int processId,
            FileStream stdinStream,
            FileStream stdoutStream,
            FileStream stderrStream)
        {
            _hJob = hJob;
            _hProcess = hProcess;
            ProcessId = processId;
            _stdinStream = stdinStream;
            _stdoutStream = stdoutStream;
            _stderrStream = stderrStream;
            _stdinWriter = new StreamWriter(stdinStream, new UTF8Encoding(false)) { AutoFlush = true };
            _stdoutReader = new StreamReader(stdoutStream, Encoding.UTF8);
            _stderrTask = Task.Run(() =>
            {
                using (var sr = new StreamReader(stderrStream, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            });
        }

        public static JobContainedProcess Start(string fileName, string arguments)
        {
            IntPtr hJob = CreateJobObjectW(IntPtr.Zero, null);
            if (hJob == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed.");

            IntPtr stdinRead = IntPtr.Zero, stdinWrite = IntPtr.Zero;
            IntPtr stdoutRead = IntPtr.Zero, stdoutWrite = IntPtr.Zero;
            IntPtr stderrRead = IntPtr.Zero, stderrWrite = IntPtr.Zero;
            var pi = new PROCESS_INFORMATION();

            try
            {
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int infoSize = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                if (!SetInformationJobObject(hJob, JobObjectExtendedLimitInformation, ref info, infoSize))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetInformationJobObject failed.");

                var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)), bInheritHandle = true };
                if (!CreatePipe(out stdinRead, out stdinWrite, ref sa, 0) ||
                    !CreatePipe(out stdoutRead, out stdoutWrite, ref sa, 0) ||
                    !CreatePipe(out stderrRead, out stderrWrite, ref sa, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe failed.");

                if (!SetHandleInformation(stdinWrite, HANDLE_FLAG_INHERIT, 0) ||
                    !SetHandleInformation(stdoutRead, HANDLE_FLAG_INHERIT, 0) ||
                    !SetHandleInformation(stderrRead, HANDLE_FLAG_INHERIT, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetHandleInformation failed.");

                var si = new STARTUPINFOW
                {
                    cb = Marshal.SizeOf(typeof(STARTUPINFOW)),
                    dwFlags = STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES,
                    wShowWindow = 0,
                    hStdInput = stdinRead,
                    hStdOutput = stdoutWrite,
                    hStdError = stderrWrite
                };

                StringBuilder cmdLine;
                if (fileName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
                {
                    string comspec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                    cmdLine = new StringBuilder("\"" + comspec + "\" /d /c \"\"" + fileName + "\" " + (arguments ?? string.Empty) + "\"");
                }
                else
                {
                    cmdLine = new StringBuilder("\"" + fileName + "\" " + (arguments ?? string.Empty));
                }
                uint flags = CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW;
                if (!CreateProcessW(null, cmdLine, IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, null, ref si, out pi))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessW failed for: " + fileName);

                // Assign to Job Object BEFORE resuming thread so no child can escape containment.
                if (!AssignProcessToJobObject(hJob, pi.hProcess))
                {
                    int err = Marshal.GetLastWin32Error();
                    TerminateJobObject(hJob, 1);
                    throw new Win32Exception(err, "AssignProcessToJobObject failed.");
                }

                if (ResumeThread(pi.hThread) == unchecked((uint)-1))
                {
                    int err = Marshal.GetLastWin32Error();
                    TerminateJobObject(hJob, 1);
                    throw new Win32Exception(err, "ResumeThread failed.");
                }

                CloseHandle(pi.hThread);
                pi.hThread = IntPtr.Zero;

                CloseHandle(stdinRead); stdinRead = IntPtr.Zero;
                CloseHandle(stdoutWrite); stdoutWrite = IntPtr.Zero;
                CloseHandle(stderrWrite); stderrWrite = IntPtr.Zero;

                var stdinFs = new FileStream(new SafeFileHandle(stdinWrite, true), FileAccess.Write, 4096, false);
                stdinWrite = IntPtr.Zero;
                var stdoutFs = new FileStream(new SafeFileHandle(stdoutRead, true), FileAccess.Read, 65536, false);
                stdoutRead = IntPtr.Zero;
                var stderrFs = new FileStream(new SafeFileHandle(stderrRead, true), FileAccess.Read, 4096, false);
                stderrRead = IntPtr.Zero;

                IntPtr procHandle = pi.hProcess;
                int pid = pi.dwProcessId;
                pi.hProcess = IntPtr.Zero;
                IntPtr jobHandle = hJob;
                hJob = IntPtr.Zero;

                return new JobContainedProcess(jobHandle, procHandle, pid, stdinFs, stdoutFs, stderrFs);
            }
            finally
            {
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                if (stdinRead != IntPtr.Zero) CloseHandle(stdinRead);
                if (stdinWrite != IntPtr.Zero) CloseHandle(stdinWrite);
                if (stdoutRead != IntPtr.Zero) CloseHandle(stdoutRead);
                if (stdoutWrite != IntPtr.Zero) CloseHandle(stdoutWrite);
                if (stderrRead != IntPtr.Zero) CloseHandle(stderrRead);
                if (stderrWrite != IntPtr.Zero) CloseHandle(stderrWrite);
                if (hJob != IntPtr.Zero)
                {
                    TerminateJobObject(hJob, 1);
                    CloseHandle(hJob);
                }
            }
        }

        public bool HasExited
        {
            get
            {
                if (_hProcess == IntPtr.Zero) return true;
                return WaitForSingleObject(_hProcess, 0) == WAIT_OBJECT_0;
            }
        }

        public void WriteStdinLine(string text)
        {
            _stdinWriter.WriteLine(text);
            _stdinWriter.Flush();
        }

        public void CloseStdin()
        {
            _stdinWriter.Dispose();
        }

        public string ReadStdoutLine(int timeoutMs)
        {
            Task<string> t = _stdoutReader.ReadLineAsync();
            if (!t.Wait(Math.Max(1, timeoutMs)))
            {
                throw new TimeoutException("Timed out waiting for process stdout line.");
            }
            return t.GetAwaiter().GetResult();
        }

        public void CopyStdoutBinaryTo(Stream destination, int timeoutMs)
        {
            Task copyTask = _stdoutStream.CopyToAsync(destination);
            if (!copyTask.Wait(Math.Max(1, timeoutMs)))
            {
                throw new TimeoutException("Timed out copying binary stdout.");
            }
            copyTask.GetAwaiter().GetResult();
        }

        public string DrainStdoutText(int timeoutMs)
        {
            Task<string> t = _stdoutReader.ReadToEndAsync();
            if (!t.Wait(Math.Max(1, timeoutMs)))
            {
                throw new TimeoutException("Timed out draining stdout.");
            }
            return t.GetAwaiter().GetResult();
        }

        public string DrainStderrText(int timeoutMs)
        {
            if (!_stderrTask.Wait(Math.Max(1, timeoutMs)))
            {
                throw new TimeoutException("Timed out draining stderr.");
            }
            return _stderrTask.GetAwaiter().GetResult();
        }

        public int RunAndDrainText(int timeoutMs, out string stdoutText, out string stderrText)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Task<string> outTask = _stdoutReader.ReadToEndAsync();
            if (!Task.WaitAll(new Task[] { outTask, _stderrTask }, Math.Max(1, timeoutMs)))
            {
                TerminateAndVerify(3000);
                throw new TimeoutException("Process timed out draining stdout/stderr after " + timeoutMs + "ms.");
            }
            stdoutText = outTask.GetAwaiter().GetResult();
            stderrText = _stderrTask.GetAwaiter().GetResult();
            int remaining = Math.Max(100, timeoutMs - (int)sw.ElapsedMilliseconds);
            try
            {
                return WaitForExit(remaining);
            }
            catch (TimeoutException)
            {
                TerminateAndVerify(3000);
                throw;
            }
        }

        public int WaitForExit(int timeoutMs)
        {
            if (_hProcess == IntPtr.Zero) return -1;
            uint wait = WaitForSingleObject(_hProcess, (uint)Math.Max(0, timeoutMs));
            if (wait != WAIT_OBJECT_0)
            {
                throw new TimeoutException("Process did not exit within timeout.");
            }
            uint code;
            if (!GetExitCodeProcess(_hProcess, out code))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetExitCodeProcess failed.");
            }
            return unchecked((int)code);
        }

        public void TerminateAndVerify(int verifyTimeoutMs)
        {
            if (_hJob != IntPtr.Zero)
            {
                TerminateJobObject(_hJob, 1);
            }
            if (_hProcess != IntPtr.Zero)
            {
                uint wait = WaitForSingleObject(_hProcess, (uint)Math.Max(100, verifyTimeoutMs));
                if (wait != WAIT_OBJECT_0)
                {
                    throw new TimeoutException("Owned process tree failed to terminate within verification timeout.");
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _stdinWriter.Dispose(); } catch { }
            try { _stdoutReader.Dispose(); } catch { }
            try { _stdinStream.Dispose(); } catch { }
            try { _stdoutStream.Dispose(); } catch { }
            try { _stderrStream.Dispose(); } catch { }
            if (_hJob != IntPtr.Zero)
            {
                try { TerminateJobObject(_hJob, 1); } catch { }
                CloseHandle(_hJob);
                _hJob = IntPtr.Zero;
            }
            if (_hProcess != IntPtr.Zero)
            {
                CloseHandle(_hProcess);
                _hProcess = IntPtr.Zero;
            }
        }
    }
}

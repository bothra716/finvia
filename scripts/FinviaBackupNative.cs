using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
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
        private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateDirectoryW(string lpPathName, IntPtr lpSecurityAttributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string lpFileName);

        public static void AssertNoReparsePoint(string pathToCheck)
        {
            if (string.IsNullOrWhiteSpace(pathToCheck))
                throw new ArgumentException("Path cannot be empty.", "pathToCheck");

            string resolved = Path.GetFullPath(pathToCheck);
            string root = Path.GetPathRoot(resolved);
            var components = new List<string>();
            string current = resolved;
            while (!string.IsNullOrEmpty(current) && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                components.Add(current);
                current = Path.GetDirectoryName(current);
            }
            if (!string.IsNullOrEmpty(root))
            {
                components.Add(root);
            }

            // Check from root down to leaf using Win32 GetFileAttributesW (detects dangling reparse points too).
            for (int i = components.Count - 1; i >= 0; i--)
            {
                string comp = components[i];
                uint attrs = GetFileAttributesW(comp);
                if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    throw new IOException("Refusing reparse point/symlink path component: " + comp);
                }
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

        public static bool IsOwnedByCurrentUserRegularFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            uint attrs = GetFileAttributesW(path);
            if (attrs == INVALID_FILE_ATTRIBUTES || (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                return false;

            try
            {
                SecurityIdentifier currentSid = WindowsIdentity.GetCurrent().User;
                FileSecurity sec = File.GetAccessControl(path, AccessControlSections.Owner);
                IdentityReference owner = sec.GetOwner(typeof(SecurityIdentifier));
                return owner != null && owner.Equals(currentSid);
            }
            catch
            {
                return false;
            }
        }

        public static void AssertExactRegularFilesInDirectory(string dirPath, string[] expectedFileNames)
        {
            AssertNoReparsePoint(dirPath);
            string[] subDirs = Directory.GetDirectories(dirPath);
            if (subDirs.Length > 0)
            {
                throw new IOException("Staging directory contains unexpected subdirectories: " + string.Join(", ", subDirs));
            }

            string[] actualFiles = Directory.GetFiles(dirPath);
            var expectedSet = new HashSet<string>(expectedFileNames, StringComparer.OrdinalIgnoreCase);
            if (actualFiles.Length != expectedSet.Count)
            {
                throw new IOException("Staging directory expected " + expectedSet.Count + " files, found " + actualFiles.Length + ".");
            }

            foreach (string file in actualFiles)
            {
                uint attrs = GetFileAttributesW(file);
                if (attrs == INVALID_FILE_ATTRIBUTES || (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    throw new IOException("Staging file is missing or is a reparse point: " + file);
                }
                string name = Path.GetFileName(file);
                if (!expectedSet.Remove(name))
                {
                    throw new IOException("Staging directory contains unexpected file: " + name);
                }
            }

            if (expectedSet.Count > 0)
            {
                throw new IOException("Staging directory is missing expected files: " + string.Join(", ", expectedSet));
            }
        }
    }

    public sealed class JobContainedProcess : IDisposable
    {
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
        private const uint STARTF_USESHOWWINDOW = 0x00000001;
        private const uint STARTF_USESTDHANDLES = 0x00000100;
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        private const int JobObjectBasicAccountingInformation = 1;
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint WAIT_OBJECT_0 = 0x00000000;
        private static readonly IntPtr PROC_THREAD_ATTRIBUTE_HANDLE_LIST = (IntPtr)0x00020002;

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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOEXW
        {
            public STARTUPINFOW StartupInfo;
            public IntPtr lpAttributeList;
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
        private struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
        {
            public long TotalUserTime;
            public long TotalKernelTime;
            public long ThisPeriodTotalUserTime;
            public long ThisPeriodTotalKernelTime;
            public uint TotalPageFaultCount;
            public uint TotalProcesses;
            public uint ActiveProcesses;
            public uint TotalTerminatedProcesses;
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
        private static extern bool QueryInformationJobObject(IntPtr hJob, int JobObjectInfoClass, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION lpJobObjectInfo, int cbJobObjectInfoLength, out int lpReturnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr Attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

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
            ref STARTUPINFOEXW lpStartupInfo,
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
        private bool _simulateTerminateFailure;

        [ThreadStatic]
        public static int LastStartedProcessId;

        [ThreadStatic]
        public static uint LastCleanupActiveJobProcesses;

        public int ProcessId { get; private set; }

        public void SetSimulateTerminateFailureForTest(bool simulate)
        {
            _simulateTerminateFailure = simulate;
        }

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

        private static string BuildControlledEnvironmentBlock()
        {
            var allowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SystemRoot", "SystemDrive", "WINDIR", "ComSpec", "PATH", "PATHEXT",
                "TEMP", "TMP", "ProgramFiles", "ProgramFiles(x86)", "CommonProgramFiles",
                "LOCALAPPDATA", "APPDATA", "USERPROFILE", "OS", "NUMBER_OF_PROCESSORS",
                "PGPASSWORD", "PGPASSFILE", "PGSSLMODE"
            };

            var sorted = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                string key = entry.Key as string;
                string val = entry.Value as string;
                if (string.IsNullOrEmpty(key) || val == null) continue;
                if (allowKeys.Contains(key) || key.StartsWith("FINVIA_MOCK_", StringComparison.OrdinalIgnoreCase))
                {
                    sorted[key] = val;
                }
            }

            var sb = new StringBuilder();
            foreach (var kvp in sorted)
            {
                sb.Append(kvp.Key).Append('=').Append(kvp.Value).Append('\0');
            }
            sb.Append('\0');
            return sb.ToString();
        }

        private static void TerminateUnassignedProcessAndVerify(IntPtr hProcess, bool simulateTerminateFailure = false)
        {
            if (hProcess == IntPtr.Zero) return;
            if (simulateTerminateFailure)
            {
                throw new Win32Exception(5, "Simulated TerminateProcess failure for unassigned suspended process.");
            }
            if (!TerminateProcess(hProcess, 1))
            {
                int termErr = Marshal.GetLastWin32Error();
                if (WaitForSingleObject(hProcess, 0) != WAIT_OBJECT_0)
                {
                    throw new Win32Exception(termErr, "TerminateProcess failed for unassigned suspended process.");
                }
            }
            if (WaitForSingleObject(hProcess, 5000) != WAIT_OBJECT_0)
            {
                throw new TimeoutException("Unassigned suspended process did not terminate within 5000ms.");
            }
        }

        public static JobContainedProcess Start(string fileName, string arguments)
        {
            int ignoredPid;
            uint ignoredActive;
            return StartInternal(fileName, arguments, false, false, false, out ignoredPid, out ignoredActive);
        }

        public static JobContainedProcess StartWithFaultInjection(
            string fileName,
            string arguments,
            bool simulateAssignFailure,
            bool simulateResumeFailure)
        {
            int ignoredPid;
            uint ignoredActive;
            return StartInternal(fileName, arguments, simulateAssignFailure, simulateResumeFailure, false, out ignoredPid, out ignoredActive);
        }

        public static JobContainedProcess StartWithFaultInjection(
            string fileName,
            string arguments,
            bool simulateAssignFailure,
            bool simulateResumeFailure,
            bool simulateTerminateFailure,
            out int spawnedProcessId,
            out uint activeJobProcesses)
        {
            return StartInternal(
                fileName,
                arguments,
                simulateAssignFailure,
                simulateResumeFailure,
                simulateTerminateFailure,
                out spawnedProcessId,
                out activeJobProcesses);
        }

        private static JobContainedProcess StartInternal(
            string fileName,
            string arguments,
            bool simulateAssignFailure,
            bool simulateResumeFailure,
            bool simulateTerminateFailure,
            out int spawnedProcessId,
            out uint activeJobProcesses)
        {
            spawnedProcessId = 0;
            activeJobProcesses = 0;
            LastStartedProcessId = 0;
            LastCleanupActiveJobProcesses = 0;
            IntPtr hJob = CreateJobObjectW(IntPtr.Zero, null);
            if (hJob == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed.");

            IntPtr stdinRead = IntPtr.Zero, stdinWrite = IntPtr.Zero;
            IntPtr stdoutRead = IntPtr.Zero, stdoutWrite = IntPtr.Zero;
            IntPtr stderrRead = IntPtr.Zero, stderrWrite = IntPtr.Zero;
            IntPtr attrList = IntPtr.Zero;
            IntPtr handleListMem = IntPtr.Zero;
            IntPtr envMem = IntPtr.Zero;
            var pi = new PROCESS_INFORMATION();
            bool assignedToJob = false;
            bool ownershipTransferred = false;
            Exception primaryException = null;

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

                // Restrict inherited handles explicitly to stdinRead, stdoutWrite, stderrWrite.
                IntPtr attrSize = IntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
                attrList = Marshal.AllocHGlobal(attrSize);
                if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList failed.");

                IntPtr[] inheritedHandles = new IntPtr[] { stdinRead, stdoutWrite, stderrWrite };
                int handleListBytes = IntPtr.Size * inheritedHandles.Length;
                handleListMem = Marshal.AllocHGlobal(handleListBytes);
                Marshal.Copy(inheritedHandles, 0, handleListMem, inheritedHandles.Length);
                if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handleListMem, (IntPtr)handleListBytes, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateProcThreadAttribute failed.");

                var siEx = new STARTUPINFOEXW();
                siEx.StartupInfo = new STARTUPINFOW
                {
                    cb = Marshal.SizeOf(typeof(STARTUPINFOEXW)),
                    dwFlags = STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES,
                    wShowWindow = 0,
                    hStdInput = stdinRead,
                    hStdOutput = stdoutWrite,
                    hStdError = stderrWrite
                };
                siEx.lpAttributeList = attrList;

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

                string envBlock = BuildControlledEnvironmentBlock();
                envMem = Marshal.StringToHGlobalUni(envBlock);

                uint flags = CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT;
                if (!CreateProcessW(null, cmdLine, IntPtr.Zero, IntPtr.Zero, true, flags, envMem, null, ref siEx, out pi))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessW failed for: " + fileName);

                spawnedProcessId = unchecked((int)pi.dwProcessId);
                LastStartedProcessId = spawnedProcessId;

                // Assign to Job Object BEFORE resuming thread so no child can escape containment.
                if (simulateAssignFailure || !AssignProcessToJobObject(hJob, pi.hProcess))
                {
                    int err = simulateAssignFailure ? 5 : Marshal.GetLastWin32Error();
                    var assignEx = new Win32Exception(
                        err,
                        simulateAssignFailure
                            ? "Simulated AssignProcessToJobObject failure."
                            : "AssignProcessToJobObject failed.");
                    try
                    {
                        TerminateUnassignedProcessAndVerify(pi.hProcess, simulateTerminateFailure);
                    }
                    catch (Exception cleanupEx)
                    {
                        throw new AggregateException(
                            "AssignProcessToJobObject failed and unassigned process cleanup also failed.",
                            assignEx,
                            cleanupEx);
                    }
                    throw assignEx;
                }
                assignedToJob = true;

                if (simulateResumeFailure || ResumeThread(pi.hThread) == unchecked((uint)-1))
                {
                    int err = simulateResumeFailure ? 5 : Marshal.GetLastWin32Error();
                    throw new Win32Exception(
                        err,
                        simulateResumeFailure
                            ? "Simulated ResumeThread failure."
                            : "ResumeThread failed.");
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

                var result = new JobContainedProcess(hJob, pi.hProcess, pi.dwProcessId, stdinFs, stdoutFs, stderrFs);
                ownershipTransferred = true;
                pi.hProcess = IntPtr.Zero;
                hJob = IntPtr.Zero;
                return result;
            }
            catch (Exception ex)
            {
                primaryException = ex;
                throw;
            }
            finally
            {
                Exception cleanupException = null;
                if (assignedToJob && !ownershipTransferred && hJob != IntPtr.Zero)
                {
                    uint activeCount = 0;
                    bool jobQueryable = false;
                    try
                    {
                        TerminateJobAndVerify(hJob, pi.hProcess, 5000, simulateTerminateFailure, out activeCount, out jobQueryable);
                        activeJobProcesses = activeCount;
                        LastCleanupActiveJobProcesses = activeCount;
                    }
                    catch (Exception ex)
                    {
                        if (jobQueryable)
                        {
                            activeJobProcesses = activeCount;
                            LastCleanupActiveJobProcesses = activeCount;
                        }
                        cleanupException = ex;
                    }
                }

                if (attrList != IntPtr.Zero)
                {
                    DeleteProcThreadAttributeList(attrList);
                    Marshal.FreeHGlobal(attrList);
                }
                if (handleListMem != IntPtr.Zero) Marshal.FreeHGlobal(handleListMem);
                if (envMem != IntPtr.Zero) Marshal.FreeHGlobal(envMem);
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                if (stdinRead != IntPtr.Zero) CloseHandle(stdinRead);
                if (stdinWrite != IntPtr.Zero) CloseHandle(stdinWrite);
                if (stdoutRead != IntPtr.Zero) CloseHandle(stdoutRead);
                if (stdoutWrite != IntPtr.Zero) CloseHandle(stdoutWrite);
                if (stderrRead != IntPtr.Zero) CloseHandle(stderrRead);
                if (stderrWrite != IntPtr.Zero) CloseHandle(stderrWrite);
                if (hJob != IntPtr.Zero) CloseHandle(hJob);

                if (cleanupException != null)
                {
                    if (primaryException != null)
                    {
                        throw new AggregateException("Process startup failed and job cleanup also failed.", primaryException, cleanupException);
                    }
                    throw cleanupException;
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

        public uint GetActiveJobProcessCount()
        {
            return GetActiveJobProcessCount(_hJob);
        }

        private static uint GetActiveJobProcessCount(IntPtr hJob)
        {
            if (hJob == IntPtr.Zero) return 0;
            JOBOBJECT_BASIC_ACCOUNTING_INFORMATION acct;
            int retLen;
            if (!QueryInformationJobObject(hJob, JobObjectBasicAccountingInformation, out acct, Marshal.SizeOf(typeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION)), out retLen))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "QueryInformationJobObject failed.");
            }
            return acct.ActiveProcesses;
        }

        private static void TerminateJobAndVerify(
            IntPtr hJob,
            IntPtr hProcess,
            int verifyTimeoutMs,
            bool simulateTerminateFailure,
            out uint activeJobProcesses,
            out bool jobQueryable)
        {
            activeJobProcesses = 0;
            jobQueryable = false;
            int boundedTimeoutMs = Math.Max(100, verifyTimeoutMs);

            if (hJob != IntPtr.Zero)
            {
                Exception jobTerminateEx = null;
                if (simulateTerminateFailure)
                {
                    jobTerminateEx = new Win32Exception(5, "Simulated TerminateJobObject failure.");
                }
                else if (!TerminateJobObject(hJob, 1))
                {
                    int termErr = Marshal.GetLastWin32Error();
                    jobTerminateEx = new Win32Exception(termErr, "TerminateJobObject failed.");
                }

                if (jobTerminateEx == null)
                {
                    var sw = Stopwatch.StartNew();
                    while (true)
                    {
                        uint remaining = GetActiveJobProcessCount(hJob);
                        jobQueryable = true;
                        activeJobProcesses = remaining;
                        bool rootExited = hProcess == IntPtr.Zero || WaitForSingleObject(hProcess, 0) == WAIT_OBJECT_0;
                        if (remaining == 0 && rootExited)
                        {
                            return;
                        }
                        if (sw.ElapsedMilliseconds >= boundedTimeoutMs)
                        {
                            if (remaining > 0)
                            {
                                throw new TimeoutException("Job Object still has " + remaining + " active process(es) after " + verifyTimeoutMs + "ms.");
                            }
                            throw new TimeoutException("Owned root process failed to terminate within " + verifyTimeoutMs + "ms.");
                        }
                        Thread.Sleep(25);
                    }
                }

                // Normal job termination failed: perform bounded fallback cleanup while retaining process and job handles
                // for explicit verification; never treat closing the job handle alone as proof of termination.
                Exception fallbackEx = null;
                if (hProcess != IntPtr.Zero)
                {
                    if (!TerminateProcess(hProcess, 1))
                    {
                        int procErr = Marshal.GetLastWin32Error();
                        if (WaitForSingleObject(hProcess, 0) != WAIT_OBJECT_0)
                        {
                            fallbackEx = new Win32Exception(procErr, "Fallback TerminateProcess failed after TerminateJobObject failure.");
                        }
                    }

                    if (fallbackEx == null && WaitForSingleObject(hProcess, (uint)boundedTimeoutMs) != WAIT_OBJECT_0)
                    {
                        fallbackEx = new TimeoutException("Fallback TerminateProcess did not terminate owned root process within " + boundedTimeoutMs + "ms.");
                    }
                }

                Exception verificationEx = null;
                var verifySw = Stopwatch.StartNew();
                while (true)
                {
                    JOBOBJECT_BASIC_ACCOUNTING_INFORMATION acct;
                    int retLen;
                    if (!QueryInformationJobObject(hJob, JobObjectBasicAccountingInformation, out acct, Marshal.SizeOf(typeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION)), out retLen))
                    {
                        int queryErr = Marshal.GetLastWin32Error();
                        jobQueryable = false;
                        verificationEx = new Win32Exception(queryErr, "Job-wide termination could not be verified: QueryInformationJobObject failed after TerminateJobObject failure.");
                        break;
                    }

                    jobQueryable = true;
                    activeJobProcesses = acct.ActiveProcesses;
                    if (acct.ActiveProcesses == 0)
                    {
                        break;
                    }
                    if (verifySw.ElapsedMilliseconds >= boundedTimeoutMs)
                    {
                        verificationEx = new TimeoutException("Job-wide termination failed/unverified: Job Object still has " + acct.ActiveProcesses + " active process(es) after fallback cleanup within " + boundedTimeoutMs + "ms.");
                        break;
                    }
                    Thread.Sleep(25);
                }

                var failures = new List<Exception> { jobTerminateEx };
                if (fallbackEx != null) failures.Add(fallbackEx);
                if (verificationEx != null) failures.Add(verificationEx);
                if (failures.Count == 1)
                {
                    throw jobTerminateEx;
                }
                throw new AggregateException("TerminateJobObject failed and fallback cleanup/verification also reported errors.", failures);
            }

            if (hProcess != IntPtr.Zero && WaitForSingleObject(hProcess, (uint)boundedTimeoutMs) != WAIT_OBJECT_0)
            {
                throw new TimeoutException("Owned process failed to terminate within verification timeout.");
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

        public int RunAndDrainText(int timeoutMs, out string stdoutText, out string stderrText)
        {
            var sw = Stopwatch.StartNew();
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

        public string DrainStderrText(int timeoutMs)
        {
            if (!_stderrTask.Wait(Math.Max(1, timeoutMs)))
            {
                throw new TimeoutException("Timed out draining stderr.");
            }
            return _stderrTask.GetAwaiter().GetResult();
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
            uint ignoredActive;
            bool ignoredQueryable;
            TerminateJobAndVerify(_hJob, _hProcess, verifyTimeoutMs, _simulateTerminateFailure, out ignoredActive, out ignoredQueryable);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Exception cleanupException = null;
            try
            {
                if (_hJob != IntPtr.Zero)
                {
                    uint ignoredActive;
                    bool ignoredQueryable;
                    TerminateJobAndVerify(_hJob, _hProcess, 5000, _simulateTerminateFailure, out ignoredActive, out ignoredQueryable);
                }
                else if (_hProcess != IntPtr.Zero && WaitForSingleObject(_hProcess, 5000) != WAIT_OBJECT_0)
                {
                    throw new TimeoutException("Owned process failed to terminate within verification timeout.");
                }
            }
            catch (Exception ex)
            {
                cleanupException = ex;
            }
            finally
            {
                try { _stdinWriter.Dispose(); } catch { }
                try { _stdoutReader.Dispose(); } catch { }
                try { _stdinStream.Dispose(); } catch { }
                try { _stdoutStream.Dispose(); } catch { }
                try { _stderrStream.Dispose(); } catch { }
                if (_hJob != IntPtr.Zero)
                {
                    CloseHandle(_hJob);
                    _hJob = IntPtr.Zero;
                }
                if (_hProcess != IntPtr.Zero)
                {
                    CloseHandle(_hProcess);
                    _hProcess = IntPtr.Zero;
                }
            }
            if (cleanupException != null)
            {
                throw cleanupException;
            }
        }
    }
}

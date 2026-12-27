using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Masmgr.GitCli.Benchmarks
{
    // Job accounting retains CPU and I/O counters for children that have already exited.
    internal static class JobMetrics
    {
        private static readonly SafeFileHandle? Job = CreateJob();

        private static SafeFileHandle? CreateJob()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return null;
            }
            var job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
            using var process = Process.GetCurrentProcess();
            if (job.IsInvalid || !AssignProcessToJobObject(job, process.Handle))
            {
                job.Dispose();
                return null;
            }
            return job;
        }

        internal static (long Cpu, long Read, long Written, long Peak) Snapshot()
        {
            if (Job == null)
            {
                return default;
            }
            // JOBOBJECT_BASIC_AND_IO_ACCOUNTING_INFORMATION and JOBOBJECT_EXTENDED_LIMIT_INFORMATION.
            var counters = new byte[96];
            Query(8, counters);
            var cpu = BitConverter.ToInt64(counters, 0) + BitConverter.ToInt64(counters, 8);
            var read = BitConverter.ToInt64(counters, 72);
            var written = BitConverter.ToInt64(counters, 80);
            counters = new byte[IntPtr.Size == 8 ? 144 : 112];
            Query(9, counters);
            var peak = IntPtr.Size == 8 ? BitConverter.ToInt64(counters, 136) : BitConverter.ToUInt32(counters, 108);
            return (cpu, read, written, peak);
        }

        internal static string Delta((long Cpu, long Read, long Written, long Peak) before)
        {
            if (Job == null)
            {
                return "job metrics unavailable";
            }
            var after = Snapshot();
            return FormattableString.Invariant($"cpu_ms={TimeSpan.FromTicks(after.Cpu - before.Cpu).TotalMilliseconds:F1} read_B={after.Read - before.Read} write_B={after.Written - before.Written} job_peak_B={after.Peak}");
        }

        private static void Query(int infoClass, byte[] counters)
        {
            if (!QueryInformationJobObject(Job!, infoClass, counters, counters.Length, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, IntPtr name);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool QueryInformationJobObject(SafeFileHandle job, int infoClass, [Out] byte[] data, int length, IntPtr returned);
    }
}

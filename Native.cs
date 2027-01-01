using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ZipEasy
{
    static class Native
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int AssocQueryStringW(uint flags, uint kind, string assoc, string extra, StringBuilder output, ref uint chars);

        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        /// <summary>프로세스가 지금까지 읽은 용량. 알 수 없으면 0.</summary>
        public static long ReadBytes(System.Diagnostics.Process p)
        {
            try
            {
                IoCounters c;
                return p != null && GetProcessIoCounters(p.Handle, out c) ? (long)Math.Min(c.ReadBytes, (ulong)long.MaxValue) : 0;
            }
            catch { return 0; }
        }

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

        public const uint AssocExecutable = 2, AssocFriendlyAppName = 4;

        public static string Association(string ext, uint kind)
        {
            try
            {
                uint n = 32768;
                var b = new StringBuilder((int)n);
                return AssocQueryStringW(0, kind, ext, null, b, ref n) == 0 ? b.ToString() : "";
            }
            catch { return ""; }
        }

        /// <summary>
        /// 확장자의 현재 기본 앱 상태. 0.3.0의 PowerShell 판정(Associations.ps1)과 같이
        /// 실행 파일이 실제로 존재할 때만 "연결됨"/"다른 앱"으로 확정합니다.
        /// </summary>
        public enum AssocState { Connected, Other, Unknown }

        public static AssocState GetState(string ext, string expectedExe, out string name)
        {
            string exe = Association(ext, AssocExecutable);
            string friendly = Association(ext, AssocFriendlyAppName);
            if (exe.Length > 0) exe = Environment.ExpandEnvironmentVariables(exe.Trim('"'));
            if (exe.Length > 0 && string.Equals(exe, expectedExe, StringComparison.OrdinalIgnoreCase) && File.Exists(expectedExe))
            {
                name = "ZipEasy";
                return AssocState.Connected;
            }
            if (exe.Length > 0 && File.Exists(exe))
            {
                name = friendly.Length > 0 ? friendly : Path.GetFileNameWithoutExtension(exe);
                return AssocState.Other;
            }
            name = friendly.Length > 0 ? friendly + " (확인 필요)" : "확인 불가 / 연결 없음";
            return AssocState.Unknown;
        }

        public static void NotifyAssociationsChanged()
        {
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
        }
    }
}

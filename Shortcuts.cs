using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ZipEasy
{
    /// <summary>
    /// 시작 메뉴·바탕화면 바로가기(.lnk). Windows 기본 셸 기능(IShellLink)만 사용합니다.
    /// 지울 때는 바로가기가 실제로 설치된 ZipEasy.exe를 가리킬 때만 지워, 사용자가 만든 다른 바로가기는 건드리지 않습니다.
    /// </summary>
    static class Shortcuts
    {
        const string FileName = "ZipEasy.lnk";

        public static string StartMenuPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), FileName); }
        }

        public static string DesktopPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), FileName); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        /// <summary>바로가기를 만들거나 같은 이름이 있으면 덮어씁니다.</summary>
        public static void Create(string linkPath, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath));
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetDescription("7-Zip 엔진을 사용하는 한글 압축 프로그램");
                link.SetIconLocation(target, 0);
                ((IPersistFile)link).Save(linkPath, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
            if (!File.Exists(linkPath)) throw new IOException("바로가기를 만들지 못했습니다: " + linkPath);
        }

        public static string ReadTarget(string linkPath)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(linkPath, 0);
                var sb = new StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 4 /* SLGP_RAWPATH */);
                return Environment.ExpandEnvironmentVariables(sb.ToString());
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        /// <summary>설치된 ZipEasy.exe를 가리키는 바로가기만 지웁니다.</summary>
        public static bool RemoveIfOurs(string linkPath, string target)
        {
            try
            {
                if (!File.Exists(linkPath)) return true;
                if (!string.Equals(Path.GetFullPath(ReadTarget(linkPath)), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return true;
                File.Delete(linkPath);
                return true;
            }
            catch { return false; }
        }

        /// <summary>시작 메뉴 바로가기가 없거나 다른 곳을 가리키면 다시 만듭니다(설치·업데이트 후 호출).</summary>
        public static void EnsureStartMenu(string target, Action<string> log)
        {
            try
            {
                string p = StartMenuPath;
                bool ok = false;
                if (File.Exists(p))
                {
                    try { ok = string.Equals(Path.GetFullPath(ReadTarget(p)), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase); } catch { }
                }
                if (!ok)
                {
                    Create(p, target);
                    if (log != null) log("시작 메뉴 바로가기 생성: " + p);
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("시작 메뉴 바로가기를 만들지 못했습니다(사용에는 지장 없음): " + ex.Message);
            }
        }

        /// <summary>자체 검사용: 임시 폴더에 바로가기를 만들고 대상 경로를 다시 읽어 비교합니다.</summary>
        public static void SelfTest(string target)
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZipEasy-lnktest-" + Guid.NewGuid().ToString("N"));
            try
            {
                string p = Path.Combine(dir, FileName);
                Create(p, target);
                if (!string.Equals(Path.GetFullPath(ReadTarget(p)), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    throw new Exception("바로가기 대상 경로 확인 실패");
                if (!RemoveIfOurs(p, target) || File.Exists(p)) throw new Exception("바로가기 삭제 확인 실패");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}

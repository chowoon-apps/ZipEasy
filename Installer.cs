using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZipEasy
{
    /// <summary>고정 설치 경로와 버전 정보.</summary>
    static class AppInfo
    {
        public const string Version = "0.4.7";
        public const string EngineVersion = "26.06";
        public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ZipEasy");
        public static readonly string InstalledExe = Path.Combine(InstallDir, "ZipEasy.exe");
        public static string SelfPath { get { return Path.GetFullPath(Assembly.GetExecutingAssembly().Location); } }

        public static bool RunningFromInstallDir
        {
            get { return string.Equals(SelfPath, Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        public static readonly string[] Extensions = { ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".zst", ".tgz", ".tbz2", ".txz", ".001", ".r00", ".z01", ".cab", ".iso", ".wim", ".arj", ".lzh" };

        public static string InstalledVersion()
        {
            try
            {
                if (!File.Exists(InstalledExe)) return null;
                var v = FileVersionInfo.GetVersionInfo(InstalledExe).FileVersion ?? "";
                Version parsed;
                if (System.Version.TryParse(v, out parsed)) return parsed.Major + "." + parsed.Minor + "." + Math.Max(0, parsed.Build);
                return v.Length > 0 ? v : "알 수 없음";
            }
            catch { return "알 수 없음"; }
        }
    }

    /// <summary>EXE 안에 들어 있는 7-Zip 엔진과 아이콘을 꺼냅니다.</summary>
    static class Payload
    {
        public static readonly string[] EngineFiles = { "7z.exe", "7z.dll", "License.txt", "readme.txt", "History.txt", "Source.txt" };
        public static readonly string[] IconFiles = { "ZIP.ico", "RAR.ico", "7Z.ico", "TAR.ico", "ARC.ico" };

        public static byte[] Read(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new IOException("내장 파일이 없습니다: " + name);
                using (var m = new MemoryStream())
                {
                    s.CopyTo(m);
                    return m.ToArray();
                }
            }
        }

        /// <summary>내용이 다를 때만 씁니다. 임시 파일에 먼저 쓰고 교체합니다.</summary>
        public static void Write(string resource, string target)
        {
            byte[] data = Read(resource);
            if (File.Exists(target) && Hash(File.ReadAllBytes(target)) == Hash(data)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp = target + ".new";
            File.WriteAllBytes(temp, data);
            if (File.Exists(target)) File.Replace(temp, target, null);
            else File.Move(temp, target);
            if (Hash(File.ReadAllBytes(target)) != Hash(data)) throw new IOException("파일 기록 검사 실패: " + target);
        }

        public static void ExtractEngine(string root)
        {
            foreach (var f in EngineFiles) Write("engine/" + f, Path.Combine(root, "engine", f));
        }

        public static void ExtractIcons(string root)
        {
            foreach (var f in IconFiles) Write("Icons/" + f, Path.Combine(root, "Icons", f));
        }

        public static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        public static string FileHash(string path)
        {
            using (var sha = SHA256.Create())
            using (var s = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
        }

        /// <summary>설치 폴더의 엔진이 없거나 내장 엔진과 다르면 내장 엔진으로 복구합니다(실행 중 자동 복구).</summary>
        public static void EnsureEngine(string root)
        {
            string exe = Path.Combine(root, "engine", "7z.exe"), dll = Path.Combine(root, "engine", "7z.dll");
            bool ok = File.Exists(exe) && File.Exists(dll);
            try
            {
                if (ok && FileHash(exe) == Hash(Read("engine/7z.exe")) && FileHash(dll) == Hash(Read("engine/7z.dll"))) return;
                ExtractEngine(root);
            }
            catch
            {
                // 다른 ZipEasy 창이 엔진을 쓰는 중이면 교체하지 못할 수 있습니다. 기존 엔진이 있으면 그대로 사용합니다.
                if (!ok) throw;
            }
        }
    }

    /// <summary>레지스트리 등록(기본 앱 후보, 우클릭 메뉴, 설치된 앱 목록). 0.3.0 PowerShell 스크립트와 같은 키를 사용합니다.</summary>
    static class Registration
    {
        const string Classes = @"Software\Classes";
        const string Cap = @"Software\ZipEasy\Capabilities";
        const string Registered = @"Software\RegisteredApplications";
        const string Application = Classes + @"\Applications\ZipEasy.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ZipEasy";
        const string MenuBase = @"Software\Classes\SystemFileAssociations";

        static RegistryKey CU { get { return Registry.CurrentUser; } }

        static void Set(string path, string name, string value)
        {
            using (var k = CU.CreateSubKey(path)) k.SetValue(name, value, RegistryValueKind.String);
        }

        static void SetDword(string path, string name, int value)
        {
            using (var k = CU.CreateSubKey(path)) k.SetValue(name, value, RegistryValueKind.DWord);
        }

        static void DelValue(string path, string name)
        {
            using (var k = CU.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false);
        }

        static void DelKey(string path)
        {
            CU.DeleteSubKeyTree(path, false);
        }

        /// <summary>기본 앱 후보와 우클릭 메뉴가 정상 등록되어 있는지(= 업데이트 상황인지) 확인합니다.</summary>
        public static bool IsRegistered(string exe)
        {
            try
            {
                using (var r = CU.OpenSubKey(Registered))
                using (var c = CU.OpenSubKey(Application + @"\shell\open\command"))
                using (var cap = CU.OpenSubKey(Cap))
                    return r != null && (r.GetValue("ZipEasy") as string) == Cap && c != null && (c.GetValue("") as string) == "\"" + exe + "\" \"%1\"" && cap != null;
            }
            catch { return false; }
        }

        public static void RegisterApplication(string exe, string root)
        {
            string command = "\"" + exe + "\" \"%1\"", icon = "\"" + exe + "\",0";
            Set(Cap, "ApplicationName", "ZipEasy");
            Set(Cap, "ApplicationDescription", "7-Zip 엔진을 사용하는 한글 압축 프로그램");
            Set(Cap, "ApplicationIcon", icon);
            Set(Registered, "ZipEasy", Cap);
            Set(Application, "FriendlyAppName", "ZipEasy");
            Set(Application + @"\DefaultIcon", "", icon);
            Set(Application + @"\shell\open\command", "", command);
            foreach (string ext in AppInfo.Extensions)
            {
                string id = "ZipEasy.Archive" + ext;
                string label = "ZipEasy " + ext.TrimStart('.').ToUpperInvariant() + " 압축파일";
                Set(Classes + "\\" + id, "", label);
                Set(Classes + "\\" + id, "FriendlyTypeName", label);
                Set(Classes + "\\" + id, "AllowSilentDefaultTakeOver", "");
                Set(Classes + "\\" + id + @"\DefaultIcon", "", "\"" + Path.Combine(root, "Icons", IconKind(ext) + ".ico") + "\",0");
                Set(Classes + "\\" + id + @"\shell\open\command", "", command);
                Set(Classes + "\\" + ext + @"\OpenWithProgids", id, "");
                Set(Cap + @"\FileAssociations", ext, id);
                Set(Application + @"\SupportedTypes", ext, "");
            }
        }

        static string IconKind(string ext)
        {
            switch (ext)
            {
                case ".zip": case ".z01": return "ZIP";
                case ".rar": case ".r00": return "RAR";
                case ".7z": case ".001": return "7Z";
                case ".tar": case ".gz": case ".bz2": case ".xz": case ".zst": case ".tgz": case ".tbz2": case ".txz": return "TAR";
                default: return "ARC";
            }
        }

        /// <summary>우클릭 메뉴(Windows 11 "더 많은 옵션 표시"의 클래식 메뉴). 항목은 0.3.0과 같습니다.</summary>
        public static void RegisterMenu(string exe)
        {
            string icon = "\"" + exe + "\",0";
            // model: Single = 한 개 선택일 때만 표시(압축 풀기), Player = 여러 개 선택해도 표시(압축하기, Collector가 한 창으로 묶음)
            Action<string, string, string, string, string> verb = (parent, id, label, action, model) =>
            {
                string key = parent + "\\" + id;
                Set(key, "", label);
                Set(key, "Icon", icon);
                Set(key, "MultiSelectModel", model);
                Set(key + @"\command", "", "\"" + exe + "\" -Open \"%1\" -Action " + action);
            };
            foreach (string ext in AppInfo.Extensions)
            {
                string shell = MenuBase + "\\" + ext + @"\shell";
                DelKey(shell + @"\ZipEasy.SmartExtract");
                DelKey(shell + @"\ZipEasy");
                string key = shell + @"\ZipEasy";
                Set(key, "MUIVerb", "ZipEasy");
                Set(key, "SubCommands", "");
                Set(key, "Icon", icon);
                verb(key + @"\shell", "01Open", "압축파일 열기", "list", "Single");
                verb(key + @"\shell", "02Smart", "알아서 풀기", "smart", "Single");
                verb(key + @"\shell", "03Here", "여기에 풀기", "here", "Single");
                verb(key + @"\shell", "04Named", "이름 폴더에 풀기", "extract", "Single");
                verb(key + @"\shell", "05Test", "압축파일 검사", "test", "Single");
            }
            foreach (string type in new[] { "*", "Directory" })
            {
                string key = @"Software\Classes\" + type + @"\shell\ZipEasy.Compress";
                DelKey(key);
                Set(key, "MUIVerb", "ZipEasy 압축하기");
                Set(key, "SubCommands", "");
                Set(key, "Icon", icon);
                Set(key, "MultiSelectModel", "Player");
                verb(key + @"\shell", "01Options", "압축 옵션 선택", "compress", "Player");
                verb(key + @"\shell", "02ZIP", "ZIP 형식으로 압축", "zip", "Player");
                verb(key + @"\shell", "03Seven", "7Z 형식으로 압축", "7z", "Player");
            }
        }

        public static void RegisterUninstall(string exe, string root)
        {
            Set(UninstallKey, "DisplayName", "ZipEasy");
            Set(UninstallKey, "DisplayVersion", AppInfo.Version);
            Set(UninstallKey, "Publisher", "ZipEasy");
            Set(UninstallKey, "InstallLocation", root);
            Set(UninstallKey, "DisplayIcon", exe);
            Set(UninstallKey, "UninstallString", "\"" + exe + "\" --uninstall");
            SetDword(UninstallKey, "NoModify", 1);
            SetDword(UninstallKey, "NoRepair", 1);
            try
            {
                long bytes = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
                SetDword(UninstallKey, "EstimatedSize", (int)Math.Min(int.MaxValue, bytes / 1024));
            }
            catch { }
        }

        public static void RemoveMenu()
        {
            foreach (string ext in AppInfo.Extensions)
            {
                string shell = MenuBase + "\\" + ext + @"\shell";
                DelKey(shell + @"\ZipEasy.SmartExtract");
                DelKey(shell + @"\ZipEasy");
            }
            foreach (string type in new[] { "*", "Directory" }) DelKey(@"Software\Classes\" + type + @"\shell\ZipEasy.Compress");
        }

        /// <summary>ZipEasy가 만든 후보 등록만 지웁니다. 보호된 UserChoice는 절대 건드리지 않습니다.</summary>
        public static void RemoveApplication()
        {
            foreach (string ext in AppInfo.Extensions)
            {
                string id = "ZipEasy.Archive" + ext;
                DelValue(Classes + "\\" + ext + @"\OpenWithProgids", id);
                using (var k = CU.OpenSubKey(Classes + "\\" + ext, true))
                {
                    if (k != null)
                    {
                        var v = k.GetValue("") as string;
                        if (v == id || v == @"Applications\ZipEasy.exe") k.DeleteValue("", false);
                    }
                }
                DelKey(Classes + "\\" + id);
            }
            DelValue(Registered, "ZipEasy");
            DelKey(Cap);
            DelKey(Application);
            using (var parent = CU.OpenSubKey(@"Software\ZipEasy"))
            {
                bool empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
                parent?.Dispose();
                if (empty) DelKey(@"Software\ZipEasy");
            }
        }

        public static void RemoveUninstallEntry()
        {
            DelKey(UninstallKey);
        }
    }

    /// <summary>실행 중인 ZipEasy(새 EXE, 0.3.0 이전 PowerShell 창/작업 포함) 확인.</summary>
    static class Running
    {
        public static string Find(int excludePid)
        {
            string exe = AppInfo.InstalledExe;
            string ps1 = Path.Combine(AppInfo.InstallDir, "ZipEasy.ps1"), worker = Path.Combine(AppInfo.InstallDir, "Worker.ps1");
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='powershell.exe' OR Name='ZipEasy.exe'"))
                {
                    foreach (ManagementObject p in searcher.Get())
                    {
                        int pid = Convert.ToInt32(p["ProcessId"]);
                        if (pid == excludePid || pid == Process.GetCurrentProcess().Id) continue;
                        string path = p["ExecutablePath"] as string, cmd = p["CommandLine"] as string ?? "";
                        if (path != null && string.Equals(path, exe, StringComparison.OrdinalIgnoreCase)) return "ZipEasy 창이 실행 중입니다.";
                        if (cmd.IndexOf(ps1, StringComparison.OrdinalIgnoreCase) >= 0 || cmd.IndexOf(worker, StringComparison.OrdinalIgnoreCase) >= 0)
                            return "이전 버전 ZipEasy 창 또는 압축 작업이 실행 중입니다.";
                    }
                }
            }
            catch
            {
                foreach (var p in Process.GetProcessesByName("ZipEasy"))
                {
                    try
                    {
                        if (p.Id != excludePid && p.Id != Process.GetCurrentProcess().Id && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase))
                            return "ZipEasy 창이 실행 중입니다.";
                    }
                    catch { }
                }
            }
            return null;
        }
    }

    sealed class InstallResult
    {
        public bool FirstInstall;
        public string Warning;
    }

    /// <summary>설치·업데이트. 다운로드한 ZipEasy.exe 하나로 고정 경로에 설치합니다.</summary>
    static class Installer
    {
        /// <summary>0.3.0까지 설치 폴더에 있던 PowerShell/CMD 부속 파일. 단일 EXE 전환 후 더 이상 쓰지 않으므로 설치 성공 후 정리합니다.</summary>
        public static readonly string[] LegacyFiles =
        {
            "ZipEasy.ps1", "Worker.ps1", "Setup-Engine.ps1", "ZipEasy.ico", "Launcher.cs", "DefaultApp.ps1", "Set-Default.cmd", "Remove-Default.cmd",
            "Run.cmd", "Menu.ps1", "Register-Menu.cmd", "Remove-Menu.cmd", "사용안내.txt", "검증결과.txt", "Install-Update.ps1", "Install-Update.cmd",
            "Version.txt", "Register-Installed.ps1", "Uninstall.ps1", "Associations.ps1", "Volumes.ps1", "Build-App.ps1"
        };

        public static InstallResult Install(Action<string> log, bool desktopShortcut = false)
        {
            string root = AppInfo.InstallDir, exe = AppInfo.InstalledExe;
            var result = new InstallResult();
            using (var mutex = new Mutex(false, @"Local\ZipEasy.InstallUpdate"))
            {
                bool locked = false;
                try { locked = mutex.WaitOne(0); } catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new InvalidOperationException("다른 ZipEasy 설치·업데이트·제거 작업이 진행 중입니다.");
                try
                {
                    string running = Running.Find(0);
                    if (running != null) throw new InvalidOperationException(running + " 종료한 뒤 다시 실행하세요.");
                    if (Directory.Exists(root) && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("설치 폴더가 연결(링크) 폴더입니다. 안전을 위해 중단합니다: " + root);

                    result.FirstInstall = !Registration.IsRegistered(exe);
                    log(result.FirstInstall ? "최초 설치 또는 등록 복구를 진행합니다." : "업데이트를 진행합니다. 기본 앱 설정과 settings.json은 그대로 유지합니다.");
                    Directory.CreateDirectory(root);

                    // 1) 덮어쓸 파일 백업
                    var targets = new List<string> { "ZipEasy.exe" };
                    targets.AddRange(Payload.EngineFiles.Select(f => Path.Combine("engine", f)));
                    targets.AddRange(Payload.IconFiles.Select(f => Path.Combine("Icons", f)));
                    string backup = Path.Combine(Path.GetTempPath(), "ZipEasy-update-" + Guid.NewGuid().ToString("N"));
                    var created = new List<string>();
                    foreach (var t in targets)
                    {
                        string src = Path.Combine(root, t);
                        if (File.Exists(src))
                        {
                            string b = Path.Combine(backup, t);
                            Directory.CreateDirectory(Path.GetDirectoryName(b));
                            File.Copy(src, b, true);
                        }
                        else created.Add(t);
                    }

                    try
                    {
                        // 2) 프로그램, 엔진, 아이콘 기록
                        log("프로그램 복사: " + exe);
                        // 바이트로 복사합니다. File.Copy는 인터넷 다운로드 표시(Zone.Identifier)까지 복사해
                        // 압축파일을 열 때마다 보안 경고가 뜰 수 있으므로 설치본에는 그 표시를 남기지 않습니다.
                        string temp = exe + ".new";
                        File.WriteAllBytes(temp, File.ReadAllBytes(AppInfo.SelfPath));
                        if (File.Exists(exe)) File.Delete(exe); // File.Replace는 기존 파일의 부가 스트림을 남기므로 삭제 후 이동(백업 있음)
                        File.Move(temp, exe);
                        if (Payload.FileHash(exe) != Payload.FileHash(AppInfo.SelfPath)) throw new IOException("프로그램 복사 검사 실패");

                        log("7-Zip " + AppInfo.EngineVersion + " 공식 엔진 준비");
                        Payload.ExtractEngine(root);
                        Payload.ExtractIcons(root);

                        // 3) 설치된 엔진으로 실제 압축·검사·해제 확인
                        log("엔진 검사: ZIP/7Z 압축 → 목록 → 검사 → 해제 비교");
                        string previous = Core.Engine;
                        Core.Engine = Path.Combine(root, "engine", "7z.exe");
                        try { Core.SelfTest(); } finally { Core.Engine = previous; }
                    }
                    catch
                    {
                        log("오류가 발생해 이전 파일로 되돌립니다.");
                        Restore(root, backup, targets, created, log);
                        throw;
                    }
                    finally
                    {
                        try { if (Directory.Exists(backup)) Directory.Delete(backup, true); } catch { }
                    }

                    // 4) 레지스트리 등록
                    try
                    {
                        log("기본 앱 후보, 우클릭 메뉴, 설치된 앱 목록 등록");
                        Registration.RegisterApplication(exe, root);
                        Registration.RegisterMenu(exe);
                        Registration.RegisterUninstall(exe, root);
                        Native.NotifyAssociationsChanged();
                    }
                    catch (Exception ex)
                    {
                        result.Warning = "프로그램 파일은 설치됐지만 등록 중 오류가 있었습니다: " + ex.Message + "\r\n설치 파일을 다시 실행하면 등록을 복구합니다.";
                        log(result.Warning);
                        return result;
                    }

                    // 5) 시작 메뉴 바로가기(항상), 바탕화면 바로가기(선택)
                    Shortcuts.EnsureStartMenu(exe, log);
                    if (desktopShortcut)
                    {
                        try { Shortcuts.Create(Shortcuts.DesktopPath, exe); log("바탕화면 바로가기 생성"); }
                        catch (Exception ex) { log("바탕화면 바로가기를 만들지 못했습니다(사용에는 지장 없음): " + ex.Message); }
                    }

                    // 6) 쓰지 않게 된 0.3.0 부속 파일 정리(알려진 이름만, 링크는 건드리지 않음)
                    foreach (var f in LegacyFiles)
                    {
                        string p = Path.Combine(root, f);
                        try
                        {
                            if (File.Exists(p) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                            {
                                File.Delete(p);
                                log("이전 부속 파일 정리: " + f);
                            }
                        }
                        catch { log("이전 부속 파일을 지우지 못했습니다(사용에는 지장 없음): " + f); }
                    }
                    log("완료");
                    return result;
                }
                finally
                {
                    if (locked) mutex.ReleaseMutex();
                }
            }
        }

        static void Restore(string root, string backup, List<string> targets, List<string> created, Action<string> log)
        {
            foreach (var t in targets)
            {
                string target = Path.Combine(root, t), b = Path.Combine(backup, t);
                try
                {
                    if (File.Exists(b)) File.Copy(b, target, true);
                    else if (created.Contains(t) && File.Exists(target)) File.Delete(target);
                }
                catch (Exception ex) { log("복원 오류: " + t + " / " + ex.Message); }
            }
        }
    }

    /// <summary>제거. 0.3.0 Uninstall.ps1과 같은 순서와 보존 원칙을 따릅니다.</summary>
    static class Uninstaller
    {
        static readonly List<string> residual = new List<string>();

        public static int Run(int waitPid)
        {
            string root = AppInfo.InstallDir;
            Mutex mutex = null;
            bool locked = false;
            try
            {
                if (waitPid > 0)
                {
                    try
                    {
                        var parent = Process.GetProcessById(waitPid);
                        if (!parent.WaitForExit(20000)) throw new InvalidOperationException("ZipEasy가 종료되지 않았습니다. 종료 후 다시 제거하세요.");
                    }
                    catch (ArgumentException) { }
                }
                mutex = new Mutex(false, @"Local\ZipEasy.InstallUpdate");
                try { locked = mutex.WaitOne(0); } catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new InvalidOperationException("다른 설치/업데이트/제거 작업이 진행 중입니다.");
                if (!SafeDir(root)) throw new IOException("설치 폴더가 없거나 연결된 폴더입니다. 자동 삭제를 중단합니다.");
                string running = Running.Find(0);
                if (running != null) throw new InvalidOperationException("ZipEasy 창과 압축 작업을 완전히 종료한 뒤 다시 제거하세요.");

                if (MessageBox.Show("ZipEasy와 전용 엔진, 설정 및 프로그램 등록을 제거합니다. 다운로드한 압축파일과 직접 해제한 파일은 삭제하지 않습니다. 계속할까요?",
                        "ZipEasy 제거", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 0;

                var active = new List<string>();
                var unknown = new List<string>();
                foreach (var ext in AppInfo.Extensions)
                {
                    string name;
                    var state = Native.GetState(ext, AppInfo.InstalledExe, out name);
                    if (state == Native.AssocState.Connected) active.Add(ext);
                    else if (state == Native.AssocState.Unknown) unknown.Add(ext);
                }
                if (active.Count > 0 || unknown.Count > 0)
                {
                    var choice = MessageBox.Show("ZipEasy가 연결된 형식: " + string.Join(", ", active) + "\r\n확인하지 못한 형식: " + string.Join(", ", unknown) +
                        "\r\n\r\n제거 후 Windows에서 새 기본 앱을 선택해야 할 수 있습니다. 보호된 기본 앱 설정은 강제로 수정하지 않습니다.\r\n예: 제거 계속 / 아니요: Windows 기본 앱 설정 열기 / 취소: 제거 중단",
                        "기본 앱 연결 확인", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                    if (choice == DialogResult.No) { Process.Start("ms-settings:defaultapps"); return 0; }
                    if (choice != DialogResult.Yes) return 0;
                }

                string tempRoot = Path.GetTempPath();
                var previews = SafeList(() => new DirectoryInfo(tempRoot).GetDirectories("ZipEasy-preview-*")
                    .Where(d => System.Text.RegularExpressions.Regex.IsMatch(d.Name, "^ZipEasy-preview-[0-9a-f]{32}$") && (d.Attributes & FileAttributes.ReparsePoint) == 0).ToList());
                bool deletePreviews = previews.Count > 0 && MessageBox.Show("미리보기 임시 폴더도 삭제할까요? 임시로 열어 수정한 파일이 있다면 먼저 다른 위치에 저장하세요. 아니요를 선택하면 보존합니다.",
                    "미리보기 파일", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

                Registration.RemoveMenu();
                foreach (var lnk in new[] { Shortcuts.StartMenuPath, Shortcuts.DesktopPath })
                    if (!Shortcuts.RemoveIfOurs(lnk, AppInfo.InstalledExe)) residual.Add(lnk);
                Registration.RemoveApplication();
                Native.NotifyAssociationsChanged();

                // 프로그램 소유 파일만 정확한 이름으로 삭제(폴더 전체 재귀 삭제 안 함)
                foreach (var f in Installer.LegacyFiles.Concat(new[] { "settings.json", "settings.json.tmp", "ZipEasy.exe.old", "ZipEasy.exe.download", "ZipEasy.exe.new" })) RemoveFile(Path.Combine(root, f));
                foreach (var dir in new[] { "Icons", "engine" })
                {
                    string target = Path.Combine(root, dir);
                    if (!SafeDir(target)) { if (Directory.Exists(target)) residual.Add(target); continue; }
                    var allowed = dir == "Icons" ? Payload.IconFiles : Payload.EngineFiles;
                    foreach (var name in allowed) RemoveFile(Path.Combine(target, name));
                    RemoveEmptyDir(target);
                }
                RemoveFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZipEasy-engine-msi.log"));

                string[] jobFiles = { "request.json", "log.txt", "status.txt", "engine.txt", "error.txt", "empty.txt", "selection.txt", "destination.txt" };
                foreach (var d in SafeList(() => new DirectoryInfo(tempRoot).GetDirectories("ZipEasy-*")
                    .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "^ZipEasy-[0-9a-f]{32}$")).ToList()))
                {
                    if (!SafeDir(d.FullName)) continue;
                    foreach (var n in jobFiles) RemoveFile(Path.Combine(d.FullName, n));
                    RemoveEmptyDir(d.FullName);
                }
                if (deletePreviews)
                    foreach (var d in previews)
                        if (!Core.DeleteOwnStage(d.FullName)) residual.Add(d.FullName);

                if (residual.Count > 0) throw new IOException("일부 파일을 제거하지 못했습니다. 앱을 닫고 다시 시도하세요. 경로: " + string.Join("; ", residual));

                // 실행 중인 자기 자신은 종료 후 지워지도록 예약합니다. 폴더는 비어 있을 때만 지웁니다.
                bool self = AppInfo.RunningFromInstallDir;
                if (!self) RemoveFile(AppInfo.InstalledExe);
                Registration.RemoveUninstallEntry();
                if (self) ScheduleSelfDelete(AppInfo.InstalledExe, root);
                else RemoveEmptyDir(root);

                string message = "ZipEasy 제거 완료. 다운로드한 압축파일과 해제한 파일은 보존했습니다.";
                bool unknownLeft = Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any(p => !string.Equals(p, AppInfo.InstalledExe, StringComparison.OrdinalIgnoreCase));
                if (unknownLeft) message += "\r\n설치 폴더의 알 수 없는 파일은 안전을 위해 보존했습니다: " + root;
                if (previews.Count > 0 && !deletePreviews) message += "\r\n미리보기 임시 폴더도 보존했습니다.";
                if (active.Count > 0 || unknown.Count > 0) message += "\r\n압축파일을 열 때 필요한 경우 Windows에서 새 기본 앱을 선택하세요.";
                MessageBox.Show(message, "ZipEasy");
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ZipEasy 제거 오류");
                return 1;
            }
            finally
            {
                if (locked) mutex.ReleaseMutex();
                mutex?.Dispose();
            }
        }

        static List<DirectoryInfo> SafeList(Func<List<DirectoryInfo>> f)
        {
            try { return f(); } catch { return new List<DirectoryInfo>(); }
        }

        static bool SafeDir(string path)
        {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }

        static void RemoveFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) { residual.Add(path); return; }
                File.Delete(path);
            }
            catch { residual.Add(path); }
        }

        static void RemoveEmptyDir(string path)
        {
            try
            {
                if (SafeDir(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
            catch { residual.Add(path); }
        }

        /// <summary>현재 프로세스가 끝난 뒤 cmd가 EXE를 지우고, 비어 있으면 폴더도 지웁니다(rmdir은 빈 폴더만 지움).</summary>
        static void ScheduleSelfDelete(string exe, string dir)
        {
            string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            string script = "/d /c for /l %i in (1,1,15) do (ping -n 2 127.0.0.1 >nul & del /f /q \"" + exe + "\" 2>nul & if not exist \"" + exe + "\" (rmdir \"" + dir + "\" 2>nul & exit /b 0))";
            Process.Start(new ProcessStartInfo(cmd, script) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
    }
}

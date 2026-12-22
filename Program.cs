using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ZipEasy
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool selfTest = args.Length >= 2 && args[0] == "--self-test";
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // 개발·검증용: ZipEasy.exe --self-test <보고서 경로> [엔진 경로]
                if (selfTest)
                {
                    if (args.Length >= 3) Core.Engine = args[2];
                    else
                    {
                        string temp = Path.Combine(Path.GetTempPath(), "ZipEasy-selftest-engine-" + Guid.NewGuid().ToString("N"));
                        Payload.ExtractEngine(temp);
                        Core.Engine = Path.Combine(temp, "engine", "7z.exe");
                    }
                    Core.SelfTest();
                    Core.ExtendedSelfTest();
                    Shortcuts.SelfTest(AppInfo.SelfPath);
                    using (var form = new MainForm(new string[0])) { var handle = form.Handle; }
                    File.WriteAllText(args[1], "PASS", Encoding.UTF8);
                    return 0;
                }

                // 개발·검증용: 최대화한 채 닫고 다시 열었을 때 창 상태와 원래 크기가 유지되는지 (--window-test <결과 파일>)
                if (args.Length >= 2 && args[0] == "--window-test")
                {
                    Payload.ExtractEngine(Core.Root);
                    System.Drawing.Size before, after;
                    bool maximized;
                    using (var f = new MainForm(new string[0]))
                    {
                        f.Show(); Application.DoEvents();
                        before = f.Size;
                        f.WindowState = FormWindowState.Maximized; Application.DoEvents();
                        f.Close(); Application.DoEvents();
                    }
                    using (var f = new MainForm(new string[0]))
                    {
                        f.Show(); Application.DoEvents();
                        maximized = f.WindowState == FormWindowState.Maximized;
                        f.WindowState = FormWindowState.Normal; Application.DoEvents();
                        after = f.Size;
                    }
                    File.WriteAllText(args[1], (maximized && before == after ? "PASS" : "FAIL") + " 최대화 유지=" + maximized + " 이전=" + before + " 이후=" + after, Encoding.UTF8);
                    return 0;
                }

                // 개발·검증용: 여러 실행분이 경로를 한 곳으로 모으는지 확인 (ZipEasy.exe --collect-test <동작> <경로> <결과 파일>)
                if (args.Length >= 4 && args[0] == "--collect-test")
                {
                    var r = Collector.Gather(args[1], args[2]);
                    File.WriteAllLines(args[3], r == null ? new[] { "SENT" } : r.ToArray(), Encoding.UTF8);
                    return 0;
                }

                // 제거: Windows 설정/Geek Uninstaller의 UninstallString 또는 환경설정의 제거 버튼
                if (args.Length >= 1 && args[0] == "--uninstall")
                {
                    int pid = 0;
                    if (args.Length >= 3 && args[1] == "--wait") int.TryParse(args[2], out pid);
                    return Uninstaller.Run(pid);
                }

                // 설치 폴더 밖(다운로드 폴더 등)에서 실행하면 설치·업데이트 창
                if (!AppInfo.RunningFromInstallDir)
                {
                    Application.Run(new SetupForm());
                    return 0;
                }

                // 업데이트 직후: ZipEasy.exe --updated <이전 프로세스 번호>
                int updatedFrom = 0;
                if (args.Length >= 2 && args[0] == "--updated")
                {
                    int.TryParse(args[1], out updatedFrom);
                    args = new string[0];
                }
                else Updater.CleanupLeftovers();

                // 탐색기에서 여러 항목을 골라 [ZipEasy 압축하기]: 먼저 뜬 실행분이 경로를 모아 압축 창 하나로 묶음
                List<string> gathered = null;
                string openPath = null, action = null;
                for (int i = 0; i + 1 < args.Length; i++)
                {
                    if (args[i] == "-Open") openPath = args[i + 1];
                    else if (args[i] == "-Action") action = args[i + 1];
                }
                if (openPath != null && (action == "compress" || action == "zip" || action == "7z"))
                {
                    gathered = Collector.Gather(action, openPath);
                    if (gathered == null) return 0; // 경로를 다른 ZipEasy 창에 넘김
                }

                // 설치된 프로그램: 엔진이 없거나 손상됐으면 내장 엔진으로 복구 후 실행
                try { Payload.EnsureEngine(Core.Root); } catch { }
                Application.Run(new MainForm(args) { UpdatedFrom = updatedFrom, ExtraPaths = gathered });
                return 0;
            }
            catch (Exception e)
            {
                if (selfTest) { try { File.WriteAllText(args[1], e.ToString(), Encoding.UTF8); } catch { } }
                else MessageBox.Show(e.Message, "ZipEasy");
                return 1;
            }
        }
    }
}

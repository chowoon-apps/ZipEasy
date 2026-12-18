using System;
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
                    Shortcuts.SelfTest(AppInfo.SelfPath);
                    using (var form = new MainForm(new string[0])) { var handle = form.Handle; }
                    File.WriteAllText(args[1], "PASS", Encoding.UTF8);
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

                // 설치된 프로그램: 엔진이 없거나 손상됐으면 내장 엔진으로 복구 후 실행
                try { Payload.EnsureEngine(Core.Root); } catch { }
                Application.Run(new MainForm(args) { UpdatedFrom = updatedFrom });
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

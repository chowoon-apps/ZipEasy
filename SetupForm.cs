using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ZipEasy
{
    /// <summary>다운로드한 ZipEasy.exe를 설치 폴더 밖에서 실행했을 때 나오는 설치·업데이트 창.</summary>
    sealed class SetupForm : Form
    {
        readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        readonly Button main = new Button { AutoSize = true, Height = 32, MinimumSize = new Size(120, 32) };
        readonly Button close = new Button { Text = "닫기", AutoSize = true, Height = 32, MinimumSize = new Size(90, 32) };
        readonly CheckBox desktop = new CheckBox { Text = "바탕화면에 바로가기 만들기", AutoSize = true, Margin = new Padding(0, 8, 12, 0) };
        bool done, busy;

        public SetupForm()
        {
            Text = "ZipEasy " + AppInfo.Version + " 설치";
            Size = new Size(620, 430);
            MinimumSize = new Size(520, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("맑은 고딕", 9);
            try { Icon = Icon.ExtractAssociatedIcon(AppInfo.SelfPath); } catch { }

            string installed = AppInfo.InstalledVersion();
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

            var info = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                Text = "설치 위치: " + AppInfo.InstallDir +
                       "\r\n설치된 버전: " + (installed ?? "없음") + "   →   이번 버전: " + AppInfo.Version +
                       "\r\n포함된 압축 엔진: 7-Zip " + AppInfo.EngineVersion + " 공식 x64 (별도 다운로드 없음)" +
                       "\r\n시작 메뉴에 ZipEasy 바로가기가 만들어집니다." +
                       "\r\n\r\n관리자 권한이 필요 없으며, settings.json과 Windows 기본 앱 선택은 유지됩니다." +
                       "\r\n설치 후 이 파일(다운로드한 ZipEasy.exe)은 삭제해도 됩니다."
            };
            layout.Controls.Add(info, 0, 0);
            layout.Controls.Add(log, 0, 1);

            main.Text = installed == null ? "설치" : (installed == AppInfo.Version ? "다시 설치 (복구)" : "업데이트");
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
            buttons.Controls.Add(close);
            buttons.Controls.Add(main);
            buttons.Controls.Add(desktop);
            desktop.Checked = File.Exists(Shortcuts.DesktopPath);
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
            AcceptButton = main;

            Version iv;
            if (installed != null && System.Version.TryParse(installed, out iv) && iv > new Version(AppInfo.Version))
                Append("주의: 설치된 버전(" + installed + ")이 더 높습니다. 계속하면 이전 버전으로 바뀝니다.");
            if (installed != null && installed.StartsWith("0.3")) Append("0.3.0의 PowerShell 부속 파일은 설치 성공 후 자동으로 정리됩니다. 설정과 기본 앱 연결은 유지됩니다.");

            main.Click += async (s, e) => await OnMain();
            close.Click += (s, e) => Close();
            FormClosing += (s, e) => { if (busy) e.Cancel = true; };
        }

        void Append(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)(() => Append(text))); return; }
            log.AppendText(text + Environment.NewLine);
        }

        async Task OnMain()
        {
            if (done)
            {
                try { Process.Start(new ProcessStartInfo(AppInfo.InstalledExe) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(ex.Message, "ZipEasy"); }
                Close();
                return;
            }
            busy = true;
            main.Enabled = close.Enabled = desktop.Enabled = false;
            bool wantDesktop = desktop.Checked;
            try
            {
                var result = await Task.Run(() => Installer.Install(Append, wantDesktop));
                done = true;
                main.Text = "ZipEasy 실행";
                if (result.Warning != null)
                {
                    MessageBox.Show(result.Warning, "ZipEasy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else if (result.FirstInstall)
                {
                    Append("");
                    Append("설치 완료. 열리는 Windows 기본 앱 화면에서 ZIP, RAR, 7Z 등 원하는 형식을 ZipEasy로 선택하세요(최초 1회).");
                    try { Process.Start("ms-settings:defaultapps?registeredAppUser=ZipEasy"); }
                    catch { try { Process.Start("ms-settings:defaultapps"); } catch { } }
                }
                else
                {
                    Append("");
                    Append("업데이트 완료. 기본 앱 설정을 다시 바꿀 필요가 없습니다.");
                }
            }
            catch (Exception ex)
            {
                Append("오류: " + ex.Message);
                MessageBox.Show(ex.Message, "ZipEasy 설치 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                main.Enabled = close.Enabled = true;
                desktop.Enabled = !done;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ZipEasy
{
    /// <summary>메인 창. 화면 구성과 동작 흐름은 0.3.0과 같고, 작업 취소와 속도 표시가 추가됐습니다.</summary>
    sealed class MainForm : Form
    {
        // ── 상태 ──
        readonly List<string> inputs = new List<string>();
        readonly List<Group> groups = new List<Group>();
        List<Entry> entries = new List<Entry>();
        string active = "", folder = "", action = "list";
        bool busy;
        readonly Prefs prefs = new Prefs(System.IO.Path.Combine(Core.Root, "settings.json"));
        readonly List<string> recent = new List<string>();
        string codepage = "자동", format = "zip";
        int level = 5, conflict = 0;
        bool dark;
        Stopwatch watch;
        CancellationTokenSource cts;
        /// <summary>업데이트로 시작된 경우 이전 프로세스 번호(0이면 일반 실행).</summary>
        public int UpdatedFrom;
        /// <summary>탐색기에서 여러 항목을 골라 압축할 때 함께 넘어온 경로들.</summary>
        public List<string> ExtraPaths;
        bool skipSave;
        readonly JobProgress job = new JobProgress();
        readonly System.Windows.Forms.Timer progressTimer = new System.Windows.Forms.Timer { Interval = 300 };

        // ── 컨트롤 ──
        readonly ListView queue = new ListView(), view = new ListView();
        readonly TextBox dest = new TextBox(), pass = new TextBox(), search = new TextBox(), log = new TextBox();
        readonly CheckBox openFolder = new CheckBox { Text = "작업 후 폴더 열기", AutoSize = true };
        readonly CheckBox auto = new CheckBox { Text = "성공 시 창 닫기", AutoSize = true };
        readonly Label state = new Label { AutoSize = true };
        readonly Label pathLabel = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
        readonly Label volumeLabel = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
        readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Fill };
        readonly SplitContainer split = new SplitContainer { Orientation = Orientation.Horizontal, Dock = DockStyle.Fill, Size = Ui.Size(800, 400), SplitterDistance = Ui.S(115), Panel1MinSize = Ui.S(64), Panel2MinSize = Ui.S(120) };
        readonly TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, Padding = Ui.Pad(10) };
        readonly List<Control> locked = new List<Control>();
        readonly Button cancelButton = new Button { Text = "작업 취소", AutoSize = true, Height = Ui.S(30), Margin = Ui.Pad(14, 2, 2, 2), Enabled = false };

        public MainForm(string[] args)
        {
            Text = "ZipEasy " + AppInfo.Version + " | 압축 관리자";
            Size = Ui.Size(1010, 790);
            MinimumSize = Ui.Size(760, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("맑은 고딕", 9);
            try { Icon = Icon.ExtractAssociatedIcon(AppInfo.SelfPath); } catch { }
            LoadPrefs();
            bar.Maximum = 1000;
            progressTimer.Tick += (s, e) => DrawProgress();
            Disposed += (s, e) => progressTimer.Dispose();

            Controls.Add(layout);
            foreach (var h in new[] { 40, 23, -1, 34, 32, 42, 24, 20, 0 })
                layout.RowStyles.Add(h < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, Ui.S(h)));

            // 1행: 도구 모음
            var toolbar = Flow();
            AddButton(toolbar, "파일 추가", () => ChooseFiles());
            AddButton(toolbar, "폴더 추가", () => ChooseFolder());
            AddButton(toolbar, "새 압축", () => Compress(null));
            AddButton(toolbar, "검사", () => Work("test", null));
            AddButton(toolbar, "최근 파일", () => RecentMenu(toolbar));
            AddButton(toolbar, "환경설정", () => Settings());
            AddButton(toolbar, "업데이트 확인", () => CheckUpdate());
            AddButton(toolbar, "상세 로그", () => ToggleLog());
            layout.Controls.Add(toolbar, 0, 0);
            layout.Controls.Add(volumeLabel, 0, 1);

            // 3행: 상단 구성 파일 목록 + 하단 내부 목록
            InitList(queue, new[] { "압축 구성 파일 / 추가 항목", "크기", "상태" }, new[] { 470, 110, 180 });
            InitList(view, new[] { "이름", "종류", "크기", "압축 크기", "수정 날짜" }, new[] { 330, 80, 100, 100, 145 });
            queue.MultiSelect = true;
            view.MultiSelect = true;
            split.Panel1.Controls.Add(queue);
            var lower = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            lower.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(35)));
            lower.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var nav = Flow();
            AddButton(nav, "상위 폴더", () => Up());
            AddButton(nav, "선택 풀기", () => Selected(false));
            AddButton(nav, "선택 제거", () => RemoveGroup());
            AddButton(nav, "전체 비우기", () => Clear());
            nav.Controls.Add(new Label { Text = "검색", AutoSize = true, Margin = Ui.Pad(5, 8, 2, 0) });
            search.Width = Ui.S(130);
            nav.Controls.Add(search);
            nav.Controls.Add(pathLabel);
            pathLabel.Width = Ui.S(180);
            pathLabel.Height = Ui.S(25);
            pathLabel.Dock = DockStyle.None;
            lower.Controls.Add(nav, 0, 0);
            lower.Controls.Add(view, 0, 1);
            split.Panel2.Controls.Add(lower);
            layout.Controls.Add(split, 0, 2);

            // 4행: 저장 위치
            var save = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
            save.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(75)));
            save.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            save.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(100)));
            save.Controls.Add(new Label { Text = "저장 위치", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            dest.Dock = DockStyle.Fill;
            save.Controls.Add(dest, 1, 0);
            var browse = new Button { Text = "찾아보기", Dock = DockStyle.Fill };
            browse.Click += (s, e) => { using (var f = new FolderBrowserDialog()) if (f.ShowDialog() == DialogResult.OK) dest.Text = f.SelectedPath; };
            save.Controls.Add(browse, 2, 0);
            locked.Add(browse);
            layout.Controls.Add(save, 0, 3);

            // 5행: 암호와 옵션
            var options = Flow();
            options.Controls.Add(new Label { Text = "암호 (필요 시)", AutoSize = true, Margin = Ui.Pad(0, 6, 5, 0) });
            pass.UseSystemPasswordChar = true;
            pass.Width = Ui.S(150);
            options.Controls.Add(pass);
            options.Controls.Add(openFolder);
            options.Controls.Add(auto);
            layout.Controls.Add(options, 0, 4);

            // 6행: 해제 버튼 + 작업 취소
            var buttons = Flow();
            AddButton(buttons, "알아서 풀기", () => Work("smart", null));
            AddButton(buttons, "여기에 풀기", () => Work("here", null));
            AddButton(buttons, "이름 폴더에 풀기", () => Work("extract", null));
            AddButton(buttons, "압축 정보", () => Info());
            cancelButton.Click += (s, e) =>
            {
                if (busy && cts != null && !cts.IsCancellationRequested)
                {
                    cts.Cancel();
                    state.Text = "취소하는 중...";
                    cancelButton.Enabled = false;
                }
            };
            buttons.Controls.Add(cancelButton);
            layout.Controls.Add(buttons, 0, 5);

            // 7~9행: 상태, 진행 막대, 상세 로그
            layout.Controls.Add(state, 0, 6);
            layout.Controls.Add(bar, 0, 7);
            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Both;
            log.Dock = DockStyle.Fill;
            layout.Controls.Add(log, 0, 8);
            state.Text = "준비 완료";

            // 이벤트
            locked.AddRange(new Control[] { queue, view, search, dest, pass, openFolder, auto });
            search.TextChanged += (s, e) => RenderEntries();
            queue.DoubleClick += (s, e) =>
            {
                if (queue.SelectedItems.Count > 0)
                {
                    var g = queue.SelectedItems[0].Tag as Group;
                    if (g != null && File.Exists(g.First)) _ = OpenArchive(g.First);
                }
            };
            view.DoubleClick += (s, e) =>
            {
                if (view.SelectedItems.Count == 1)
                {
                    var en = view.SelectedItems[0].Tag as Entry;
                    if (en != null)
                    {
                        if (en.Folder) { folder = en.Path; search.Clear(); RenderEntries(); }
                        else Selected(true);
                    }
                }
            };
            view.ColumnClick += (s, e) => Sort(view, e.Column);
            queue.ColumnClick += (s, e) => Sort(queue, e.Column);
            AllowDrop = true;
            queue.AllowDrop = true;
            view.AllowDrop = true;
            foreach (Control c in new Control[] { this, queue, view })
            {
                c.DragEnter += (s, e) => { if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
                c.DragDrop += (s, e) => { if (!busy) AddPaths((string[])e.Data.GetData(DataFormats.FileDrop), true); };
            }
            FormClosing += (s, e) =>
            {
                if (busy)
                {
                    e.Cancel = true;
                    MessageBox.Show("압축 작업이 끝난 후 닫아 주세요.\r\n중단하려면 [작업 취소] 버튼을 누르세요.");
                }
                else if (!skipSave) SavePrefs();
            };
            ApplyTheme(this);
            Shown += async (s, e) =>
            {
                if (UpdatedFrom > 0)
                {
                    Updater.SignalReady(UpdatedFrom);
                    state.Text = "ZipEasy " + AppInfo.Version + "(으)로 업데이트 완료";
                    int oldPid = UpdatedFrom;
                    var finishing = Task.Run(() => Updater.FinishAfterUpdate(oldPid, Append));
                }
                try { split.SplitterDistance = Math.Max(Ui.S(64), Math.Min(prefs.GetInt("queueHeight", Ui.S(115)), split.Height - Ui.S(125))); } catch { }
                if (!File.Exists(Core.Engine) || !File.Exists(System.IO.Path.Combine(Core.Root, "engine", "7z.dll")))
                {
                    MessageBox.Show("압축 엔진이 없습니다. 다운로드한 ZipEasy.exe를 다시 실행해 [다시 설치 (복구)]를 선택하세요.");
                    return;
                }
                string p = null;
                for (int i = 0; i < args.Length; i++)
                {
                    if ((args[i] == "-Open" || args[i] == "--open") && i + 1 < args.Length) p = args[++i];
                    else if ((args[i] == "-Action" || args[i] == "--action") && i + 1 < args.Length) action = args[++i];
                    else if (File.Exists(args[i]) || Directory.Exists(args[i])) p = args[i];
                }
                if (p != null)
                {
                    AddPaths(new[] { p }, false);
                    if (ExtraPaths != null && ExtraPaths.Count > 1) AddPaths(ExtraPaths, false);
                    if (action == "compress" || action == "zip" || action == "7z") Compress(action == "compress" ? null : action);
                    else if (action == "list") await OpenArchive(groups.Count > 0 ? groups[0].First : p);
                    else Work(action, null);
                }
            };
        }

        // ───────────────────────── 화면 도우미 ─────────────────────────
        FlowLayoutPanel Flow()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Margin = Ui.Pad(0) };
        }

        void AddButton(Control parent, string text, Action call)
        {
            var b = new Button { Text = text, AutoSize = true, Height = Ui.S(30), Margin = Ui.Pad(2) };
            b.Click += (s, e) => { try { call(); } catch (Exception ex) { Error(ex); } };
            parent.Controls.Add(b);
            locked.Add(b);
        }

        void InitList(ListView lv, string[] headers, int[] widths)
        {
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.ShowItemToolTips = true;
            for (int i = 0; i < headers.Length; i++) lv.Columns.Add(headers[i], Ui.S(widths[i]));
        }

        void Sort(ListView lv, int col)
        {
            var old = lv.ListViewItemSorter as RowSort;
            lv.ListViewItemSorter = new RowSort(col, old != null && old.Column == col && !old.Descending);
            lv.Sort();
        }

        sealed class RowSort : System.Collections.IComparer
        {
            public int Column;
            public bool Descending;
            public RowSort(int col, bool desc) { Column = col; Descending = desc; }
            public int Compare(object a, object b)
            {
                var x = (ListViewItem)a; var y = (ListViewItem)b;
                var ex = x.Tag as Entry; var ey = y.Tag as Entry;
                int n;
                if (ex != null && ey != null && (Column == 2 || Column == 3))
                    n = (Column == 2 ? ex.Size : ex.Packed).CompareTo(Column == 2 ? ey.Size : ey.Packed);
                else
                    n = StringComparer.CurrentCultureIgnoreCase.Compare(x.SubItems[Column].Text, y.SubItems[Column].Text);
                return Descending ? -n : n;
            }
        }

        // ───────────────────────── 목록 ─────────────────────────
        void ChooseFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Filter = "모든 파일|*.*" })
                if (d.ShowDialog() == DialogResult.OK) AddPaths(d.FileNames, true);
        }

        void ChooseFolder()
        {
            using (var d = new FolderBrowserDialog())
                if (d.ShowDialog() == DialogResult.OK) AddPaths(new[] { d.SelectedPath }, false);
        }

        void AddPaths(IEnumerable<string> paths, bool open)
        {
            foreach (string p in paths)
                if ((File.Exists(p) || Directory.Exists(p)) && !inputs.Contains(p, StringComparer.OrdinalIgnoreCase)) inputs.Add(p);
            RefreshQueue();
            if (open && groups.Count == 1 && File.Exists(groups[0].First) &&
                Regex.IsMatch(groups[0].First, @"(?i)\.(zip|rar|7z|tar|gz|bz2|xz|zst|tgz|tbz2|txz|001|iso|cab|wim|arj|lzh)$"))
                _ = OpenArchive(groups[0].First);
        }

        void RefreshQueue()
        {
            groups.Clear();
            queue.Items.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in inputs)
            {
                try
                {
                    var g = Core.Discover(p);
                    if (!seen.Add(g.First)) continue;
                    groups.Add(g);
                    foreach (var part in g.Parts)
                    {
                        var row = new ListViewItem(System.IO.Path.GetFileName(part.Path)) { Tag = g, ToolTipText = part.Path };
                        row.SubItems.Add(Directory.Exists(part.Path) ? "폴더" : Core.Size(part.Bytes));
                        row.SubItems.Add("발견됨");
                        queue.Items.Add(row);
                    }
                    foreach (string warning in g.Warnings)
                    {
                        var row = new ListViewItem(warning) { Tag = g, ForeColor = Color.Firebrick };
                        row.SubItems.Add("");
                        row.SubItems.Add("확인 필요");
                        queue.Items.Add(row);
                    }
                }
                catch (Exception ex)
                {
                    var row = new ListViewItem(p);
                    row.SubItems.Add("");
                    row.SubItems.Add(ex.Message);
                    queue.Items.Add(row);
                }
            }
            if (groups.Count > 0 && groups.All(g => g.Kind.Length == 0 && !IsArchiveName(g.First)))
            {
                // 일반 파일·폴더만 있음 → 압축할 항목 안내
                bool hasFolder = groups.Any(g => Directory.Exists(g.First));
                volumeLabel.Text = "압축할 항목 " + groups.Count + "개 · " + Core.Size(groups.Sum(g => g.Bytes)) + (hasFolder ? " (폴더 안 크기는 압축할 때 계산)" : "") + " · [새 압축]으로 압축";
            }
            else
                volumeLabel.Text = groups.Count + "묶음 · 발견 " + groups.Sum(g => g.Parts.Count) + "개 · " + Core.Size(groups.Sum(g => g.Bytes)) + " · 분할 완전성은 검사로 확인";
        }

        static bool IsArchiveName(string path)
        {
            return Regex.IsMatch(path ?? "", @"(?i)\.(zip|rar|7z|tar|gz|bz2|xz|zst|tgz|tbz2|txz|001|iso|cab|wim|arj|lzh|r00|z01)$");
        }

        void RemoveGroup()
        {
            var selected = queue.SelectedItems.Cast<ListViewItem>().Select(r => r.Tag as Group).Where(g => g != null).ToList();
            inputs.RemoveAll(p => selected.Any(g => g.Parts.Any(v => string.Equals(v.Path, p, StringComparison.OrdinalIgnoreCase)) || string.Equals(g.First, p, StringComparison.OrdinalIgnoreCase)));
            if (selected.Any(g => g.First == active)) { entries.Clear(); active = ""; folder = ""; RenderEntries(); }
            RefreshQueue();
        }

        void Clear()
        {
            inputs.Clear();
            entries.Clear();
            active = "";
            folder = "";
            RefreshQueue();
            RenderEntries();
        }

        string[] Common(string p, string password, string cp)
        {
            var a = new List<string> { "-sccUTF-8" };
            a.Add("-p" + password); // 비어 있어도 넘겨야 7-Zip이 입력을 기다리지 않고 "Wrong password"로 끝냅니다
            if (Regex.IsMatch(p, @"(?i)\.zip(?:\.001)?$") && Regex.IsMatch(cp, @"^(65001|949|932|936|950)$")) a.Add("-mcp=" + cp);
            return a.ToArray();
        }

        // ───────────────────────── 작업 상태와 진행률 ─────────────────────────
        void SetBusy(bool b)
        {
            busy = b;
            foreach (Control c in locked) c.Enabled = !b;
            cancelButton.Enabled = b;
            if (b)
            {
                cts = new CancellationTokenSource();
                bar.Style = ProgressBarStyle.Marquee;
                watch = Stopwatch.StartNew();
                progressTimer.Start();
                log.Clear();
            }
            else
            {
                progressTimer.Stop();
                job.Stop();
                bar.Style = ProgressBarStyle.Continuous;
                if (cts != null) { cts.Dispose(); cts = null; }
            }
        }

        /// <summary>작업 중 0.3초마다 막대와 안내 문구를 새로 그립니다(엔진 신호가 뜸해도 시간이 멈춰 보이지 않음).</summary>
        void DrawProgress()
        {
            if (!busy || !job.Active || cts == null || cts.IsCancellationRequested) return;
            double f = job.Fraction(Core.EngineReadBytes());
            // 1%가 되기 전에는 빈 막대 대신 움직이는 막대를 유지합니다.
            if (f >= 0.01)
            {
                if (bar.Style != ProgressBarStyle.Continuous) bar.Style = ProgressBarStyle.Continuous;
                bar.Value = (int)(f * bar.Maximum);
            }
            state.Text = job.Text(f, watch.Elapsed);
        }

        void Append(string text)
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)(() => log.AppendText(text + Environment.NewLine))); } catch { }
        }

        void Error(Exception ex)
        {
            state.Text = "실패 - 상세 로그 확인";
            bar.Value = 0;
            log.AppendText(ex.Message + Environment.NewLine);
            layout.RowStyles[8].Height = Ui.S(120);
            MessageBox.Show(ex.Message, "ZipEasy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void Canceled()
        {
            state.Text = "취소됨 - 임시 결과 처리 내용은 상세 로그 참고";
            bar.Value = 0;
        }

        void ToggleLog()
        {
            layout.RowStyles[8].Height = layout.RowStyles[8].Height == 0 ? Ui.S(120) : 0;
        }

        // ───────────────────────── 내부 목록 ─────────────────────────
        async Task OpenArchive(string p)
        {
            if (busy) return;
            bool canceled = false;
            try
            {
                var g = Core.Discover(p);
                p = g.First;
                if (g.Warnings.Count > 0) throw new IOException(string.Join("\r\n", g.Warnings));
                string pw = pass.Text, cp = codepage;
                entries.Clear(); active = ""; folder = ""; RenderEntries();
                SetBusy(true);
                state.Text = "내부 목록 확인 중";
                var token = cts.Token;
                List<Entry> data = null;
                for (int attempt = 0; data == null; attempt++)
                {
                    try
                    {
                        string pwNow = pw;
                        data = await Task.Run(() => Core.Parse(Core.Run(new[] { "l", "-slt" }.Concat(Common(p, pwNow, cp)).Concat(new[] { "--", p }), System.IO.Path.GetDirectoryName(p), null, Append, token).Output, false, p));
                    }
                    catch (IOException ex) when (Core.IsPasswordError(ex) && attempt < 5)
                    {
                        // 목록까지 암호로 잠긴 7z(헤더 암호화): 암호를 받아 다시 엽니다.
                        string asked = AskPassword(p, pw.Length > 0);
                        if (asked == null) throw new IOException("목록까지 암호로 잠긴 압축파일입니다. 암호 입력을 취소했습니다.");
                        pw = asked;
                    }
                }
                entries = data;
                active = p;
                folder = "";
                recent.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
                recent.Insert(0, p);
                if (recent.Count > 12) recent.RemoveRange(12, recent.Count - 12);
                RenderEntries();
                bar.Value = bar.Maximum;
                state.Text = "내부 목록 준비 완료";
            }
            catch (OperationCanceledException) { canceled = true; }
            catch (Exception ex) { Error(ex); }
            finally
            {
                SetBusy(false);
                if (canceled) Canceled();
            }
        }

        void Up()
        {
            if (folder.Length == 0) return;
            int i = folder.LastIndexOf('\\');
            folder = i < 0 ? "" : folder.Substring(0, i);
            search.Clear();
            RenderEntries();
        }

        void RenderEntries()
        {
            view.BeginUpdate();
            view.Items.Clear();
            pathLabel.Text = System.IO.Path.GetFileName(active) + " / " + folder;
            string prefix = folder.Length == 0 ? "" : folder + "\\";
            var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (!e.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || e.Path.Length <= prefix.Length) continue;
                string rest = e.Path.Substring(prefix.Length);
                int ix = rest.IndexOf('\\');
                if (ix >= 0)
                {
                    string f = prefix + rest.Substring(0, ix);
                    if (!map.ContainsKey(f)) map[f] = new Entry { Path = f, Folder = true };
                }
                else map[e.Path] = e;
            }
            foreach (var e in map.Values.OrderByDescending(x => x.Folder).ThenBy(x => x.Path, StringComparer.CurrentCultureIgnoreCase))
            {
                string n = System.IO.Path.GetFileName(e.Path);
                if (search.Text.Length > 0 && n.IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                var r = new ListViewItem((e.Folder ? "📁 " : "") + n) { Tag = e };
                r.SubItems.Add(e.Folder ? "폴더" : System.IO.Path.GetExtension(n));
                r.SubItems.Add(e.Folder ? "—" : Core.Size(e.Size));
                r.SubItems.Add(e.Folder ? "—" : Core.Size(e.Packed));
                r.SubItems.Add(e.Date == null ? "" : e.Date.Split('.')[0]);
                view.Items.Add(r);
            }
            view.EndUpdate();
        }

        void Info()
        {
            if (active.Length == 0) { MessageBox.Show("압축파일을 먼저 여세요."); return; }
            MessageBox.Show(active + "\r\n파일 " + entries.Count(x => !x.Folder) + "개 · 원본 " + Core.Size(entries.Where(x => !x.Folder).Sum(x => x.Size)), "압축 정보");
        }

        void Selected(bool preview)
        {
            if (active.Length == 0 || view.SelectedItems.Count == 0) return;
            var items = view.SelectedItems.Cast<ListViewItem>().Select(r => (Entry)r.Tag).ToArray();
            if (preview)
            {
                if (items.Length != 1 || items[0].Folder) return;
                string ext = System.IO.Path.GetExtension(items[0].Path).ToLowerInvariant();
                if (!new[] { ".txt", ".log", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".pdf" }.Contains(ext))
                {
                    MessageBox.Show("안전을 위해 이미지, 텍스트, PDF만 내부 열기를 지원합니다.");
                    return;
                }
                Work("preview", items.Select(x => x.Path).ToArray());
            }
            else Work("selected", items.Select(x => x.Path).ToArray());
        }

        // ───────────────────────── 압축 해제 / 검사 ─────────────────────────
        async void Work(string mode, string[] selected)
        {
            if (busy) return;
            if (groups.Count == 0) { MessageBox.Show("파일을 추가하세요."); return; }
            if (!new[] { "smart", "here", "extract", "test", "selected", "preview" }.Contains(mode)) return;
            var targets = mode == "selected" || mode == "preview" ? new[] { active } : groups.Select(g => g.First).ToArray();
            string destination = dest.Text.Trim(), pw = pass.Text, cp = codepage;
            int policy = conflict;
            bool preview = mode == "preview", canceled = false, tarKept = false;
            string last = null;
            var failures = new List<string>();
            SetBusy(true);
            state.Text = mode == "test" ? "검사 준비 중..." : "압축 풀기 준비 중...";
            var token = cts.Token;
            try
            {
                last = await Task.Run(() =>
                {
                    string result = null;
                    var sizes = targets.Select(t => { try { return Core.Discover(t).Bytes; } catch { return 0L; } }).ToArray();
                    job.Start(mode == "test" ? "검사하는 중" : "압축 푸는 중", targets.Length, sizes.Sum());
                    int number = 0;
                    foreach (string target in targets)
                    {
                        if (token.IsCancellationRequested) { canceled = true; break; }
                        job.NextItem(System.IO.Path.GetFileName(target), sizes[number++]);
                        string stage = null, previewDir = null;
                        int attempt = 0;
                        while (true)
                        {
                        stage = null; previewDir = null;
                        try
                        {
                            var g = Core.Discover(target);
                            if (g.Warnings.Count > 0) throw new IOException(string.Join("\r\n", g.Warnings));
                            string parent = System.IO.Path.GetDirectoryName(g.First);
                            var common = Common(g.First, pw, cp);
                            if (mode == "test")
                            {
                                job.Step(0, 1, g.Bytes);
                                Core.Run(new[] { "t", "-bsp1" }.Concat(common).Concat(new[] { "--", g.First }), parent, job.Percent, Append, token);
                                Append("검사 성공: " + g.First);
                                break;
                            }
                            var listing = Core.Run(new[] { "l", "-slt" }.Concat(common).Concat(new[] { "--", g.First }), parent, null, Append, token);
                            var parsed = Core.Parse(listing.Output, true, g.First);
                            if (pw.Length == 0 && parsed.Any(x => x.Encrypted))
                            {
                                // 목록은 보이지만 파일에 암호가 걸린 경우: 풀기 전에 미리 묻습니다.
                                string asked = AskPassword(g.First, false);
                                if (asked == null) throw new IOException("암호가 걸린 압축파일입니다. 암호 입력을 취소했습니다.");
                                pw = asked;
                                common = Common(g.First, pw, cp);
                            }
                            string output = preview
                                ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZipEasy-preview-" + Guid.NewGuid().ToString("N"))
                                : (destination.Length > 0 ? destination : parent);
                            if (preview) { Directory.CreateDirectory(output); previewDir = output; }
                            if (!Directory.Exists(output)) throw new IOException("저장 폴더가 없습니다: " + output);
                            stage = System.IO.Path.Combine(output, ".zipeasy-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(stage);
                            var a = new List<string> { "x", "-y", "-aoa", "-bsp1", "-o" + stage };
                            a.AddRange(common);
                            string selection = null;
                            try
                            {
                                // 이름 없는 형식(.xz 등)은 항목이 하나뿐이고 이름이 추정값이므로 골라 풀지 않고 전체를 풉니다.
                                if (selected != null && !parsed.Any(x => x.Unnamed))
                                {
                                    if (selected.Any(x => !Core.Safe(x))) throw new IOException("안전하지 않은 선택 항목");
                                    selection = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZipEasy-selection-" + Guid.NewGuid().ToString("N") + ".txt");
                                    File.WriteAllLines(selection, selected, new UTF8Encoding(false));
                                    a.AddRange(new[] { "-spd", "-scsUTF-8", "-i@" + selection });
                                }
                                a.AddRange(new[] { "--", g.First });
                                job.Step(0, selected == null && Core.IsCompressedTar(g.First) ? 0.5 : 1, g.Bytes);
                                Core.Run(a, parent, job.Percent, Append, token);
                            }
                            finally
                            {
                                if (selection != null) try { File.Delete(selection); } catch { }
                            }
                            Core.NoReparse(stage);
                            if (selected == null && Core.IsCompressedTar(g.First))
                            {
                                // .tar.gz 등: 안쪽 .tar까지 이어서 풉니다. 풀 수 없으면 .tar를 그대로 남깁니다.
                                string kept;
                                stage = Core.UnpackInnerTar(stage, b => job.Step(0.5, 1, b), job.Percent, Append, token, out kept);
                                if (kept != null)
                                {
                                    tarKept = true;
                                    Append("안쪽 .tar는 풀지 않고 파일로 남겼습니다: " + g.First + "\r\n이유: " + kept);
                                }
                            }
                            var items = Directory.GetFileSystemEntries(stage);
                            if (items.Length == 0) throw new IOException("해제된 항목이 없습니다.");
                            if (mode == "here" || mode == "selected" || preview)
                            {
                                foreach (string item in items)
                                {
                                    string name = System.IO.Path.GetFileName(item), outFile = System.IO.Path.Combine(output, name);
                                    if (File.Exists(outFile) || Directory.Exists(outFile))
                                    {
                                        if (policy == 1) { Append("건너뜀: " + outFile); continue; }
                                        outFile = Core.Unique(output, name, File.Exists(item));
                                    }
                                    if (Directory.Exists(item)) Directory.Move(item, outFile); else File.Move(item, outFile);
                                }
                                if (Directory.GetFileSystemEntries(stage).Length == 0) Directory.Delete(stage);
                                else Append("건너뛴 파일 임시 보관: " + stage);
                                stage = null;
                                result = output;
                            }
                            else if (mode == "smart" && items.Length == 1 && Directory.Exists(items[0]))
                            {
                                result = Core.Unique(output, System.IO.Path.GetFileName(items[0]));
                                Directory.Move(items[0], result);
                                Directory.Delete(stage);
                                stage = null;
                            }
                            else
                            {
                                result = Core.Unique(output, Core.Base(g.First));
                                Directory.Move(stage, result);
                                stage = null;
                            }
                            Append("해제 완료: " + result);
                            break;
                        }
                        catch (OperationCanceledException)
                        {
                            canceled = true;
                            if (stage != null)
                            {
                                if (Core.DeleteOwnStage(stage)) Append("취소: 미완성 임시 결과를 정리했습니다.");
                                else Append("취소: 임시 결과를 정리하지 못해 보존합니다: " + stage);
                            }
                            if (previewDir != null) try { Directory.Delete(previewDir); } catch { }
                            Append("사용자가 작업을 취소했습니다: " + target);
                            break;
                        }
                        catch (Exception ex)
                        {
                            if (Core.IsPasswordError(ex) && attempt < 5 && !token.IsCancellationRequested)
                            {
                                // 암호가 없거나 틀림: 미완성 임시 결과를 정리하고 다시 묻습니다.
                                if (stage != null && !Core.DeleteOwnStage(stage)) Append("임시 결과를 정리하지 못했습니다: " + stage);
                                if (previewDir != null) try { Directory.Delete(previewDir); } catch { }
                                string asked = AskPassword(target, pw.Length > 0);
                                if (asked != null)
                                {
                                    pw = asked;
                                    attempt++;
                                    Append("새 암호로 다시 시도합니다: " + target);
                                    continue;
                                }
                                failures.Add(target + ": 암호 입력을 취소했습니다.");
                                break;
                            }
                            failures.Add(target + ": " + (Core.IsPasswordError(ex) ? "암호가 맞지 않습니다." : ex.Message));
                            if (stage != null) Append("검토용 임시 결과: " + stage);
                            break;
                        }
                        }
                        if (canceled) break;
                    }
                    return result;
                });
                if (failures.Count > 0) throw new IOException(string.Join("\r\n", failures));
                if (!canceled)
                {
                    bar.Value = bar.Maximum;
                    state.Text = tarKept ? "완료 - 일부는 .tar 파일로 남겼습니다 (이유는 상세 로그)" : "완료";
                }
            }
            catch (Exception ex) { Error(ex); return; }
            finally
            {
                SetBusy(false);
                if (canceled && failures.Count == 0) Canceled();
            }
            if (canceled) return;
            if (preview && last != null)
            {
                string f = System.IO.Path.Combine(last, selected[0]);
                if (File.Exists(f)) try { Process.Start(f); } catch (Exception ex) { Error(ex); }
            }
            else if (mode != "test")
            {
                if (openFolder.Checked && last != null) try { Process.Start("explorer.exe", Core.Q(last)); } catch (Exception ex) { Error(ex); }
                if (auto.Checked && !tarKept) Close();
            }
        }

        /// <summary>
        /// 암호 입력 창. 작업 스레드에서 불러도 화면 스레드에서 띄웁니다. 취소하면 null.
        /// 입력한 암호는 화면의 [암호] 칸에도 넣어 다음 작업에 다시 쓰이게 합니다(저장 파일에는 기록하지 않음).
        /// </summary>
        string AskPassword(string archive, bool wrong)
        {
            if (InvokeRequired) return (string)Invoke((Func<string>)(() => AskPassword(archive, wrong)));
            using (var dlg = new Form { Text = "암호 입력", Size = Ui.Size(440, 210), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false })
            {
                var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = Ui.Pad(12) };
                panel.Controls.Add(new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(Ui.S(400), 0),
                    Text = (wrong ? "암호가 맞지 않습니다. 다시 입력하세요." : "암호가 걸린 압축파일입니다. 암호를 입력하세요.") + "\r\n" + System.IO.Path.GetFileName(archive),
                    ForeColor = wrong ? Color.Firebrick : SystemColors.ControlText
                }, 0, 0);
                var box = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill, Margin = Ui.Pad(0, 8, 0, 4) };
                panel.Controls.Add(box, 0, 1);
                var show = new CheckBox { Text = "암호 보기", AutoSize = true };
                show.CheckedChanged += (s, e) => box.UseSystemPasswordChar = !show.Checked;
                panel.Controls.Add(show, 0, 2);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
                var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, AutoSize = true };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                panel.Controls.Add(buttons, 0, 3);
                dlg.Controls.Add(panel);
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                dlg.Shown += (s, e) => box.Focus();
                // 암호를 입력하는 동안은 남은 시간 계산에서 뺍니다.
                if (watch != null) watch.Stop();
                DialogResult answer;
                try { answer = dlg.ShowDialog(this); } finally { if (watch != null && busy) watch.Start(); }
                if (answer != DialogResult.OK || box.Text.Length == 0) return null;
                pass.Text = box.Text;
                return box.Text;
            }
        }

        // ───────────────────────── 압축 생성 ─────────────────────────
        async void Compress(string quick)
        {
            if (busy || inputs.Count == 0) { if (!busy) MessageBox.Show("압축할 파일이나 폴더를 추가하세요."); return; }
            var files = inputs.ToArray();
            string parent = System.IO.Path.GetDirectoryName(files[0]);
            if (files.Any(f => !string.Equals(System.IO.Path.GetDirectoryName(f), parent, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show("같은 상위 폴더의 항목을 선택하세요.");
                return;
            }
            // 기본 이름: 한 개면 그 이름(폴더는 이름 전체), 여러 개면 들어 있는 폴더 이름 (반디집과 같은 방식)
            string fmt = quick ?? format, name;
            if (files.Length == 1) name = Directory.Exists(files[0]) ? System.IO.Path.GetFileName(files[0].TrimEnd('\\')) : System.IO.Path.GetFileNameWithoutExtension(files[0]);
            else name = System.IO.Path.GetFileName(parent.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name) || !Core.Safe(name)) name = "압축파일";
            long knownBytes = files.Where(File.Exists).Sum(f => new FileInfo(f).Length);
            int folderCount = files.Count(Directory.Exists);
            string summary = files.Length + "개 항목" + (folderCount > 0 ? " (폴더 " + folderCount + "개 포함)" : "") + " · " + Core.Size(knownBytes) + (folderCount > 0 ? " + 폴더 내용" : "");
            string output = dest.Text.Trim().Length > 0 ? dest.Text.Trim() : parent, pw = "", volume = "";
            int lv = level;
            using (var dlg = new Form { Text = "압축 옵션", Size = Ui.Size(480, 310), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false })
            {
                var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = Ui.Pad(12) };
                for (int r = 0; r < 8; r++) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(115)));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var nm = new TextBox { Text = name, Dock = DockStyle.Fill };
                var fo = Combo(new[] { "zip", "7z", "tar" }, fmt);
                var le = Combo(new[] { "0", "1", "3", "5", "7", "9" }, lv.ToString());
                var ou = new TextBox { Text = output, Dock = DockStyle.Fill };
                var pa = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
                var vo = new TextBox { Dock = DockStyle.Fill };
                var info = new Label { Text = "압축할 것: " + summary, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = Ui.Pad(0, 0, 0, 8) };
                panel.Controls.Add(info, 0, 0);
                panel.SetColumnSpan(info, 2);
                Field(panel, 1, "파일 이름", nm);
                Field(panel, 2, "형식", fo);
                Field(panel, 3, "압축 수준", le);
                Field(panel, 4, "저장 폴더", ou);
                Field(panel, 5, "암호 (선택)", pa);
                Field(panel, 6, "분할 (예: 500m)", vo);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = Ui.Pad(0, 10, 0, 0) };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = Ui.Size(80, 30) };
                var ok = new Button { Text = "압축 시작", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = Ui.Size(100, 30) };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                panel.Controls.Add(buttons, 0, 7);
                panel.SetColumnSpan(buttons, 2);
                dlg.Controls.Add(panel);
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel; // Esc로 닫기
                dlg.Shown += (s, e) => { nm.Focus(); nm.SelectAll(); };
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                name = nm.Text.Trim();
                fmt = fo.Text;
                lv = int.Parse(le.Text);
                output = ou.Text.Trim();
                pw = pa.Text;
                volume = vo.Text.Trim();
            }

            if (!Core.Safe(name) || name.Contains("\\") || name.Contains("/") || !Directory.Exists(output) ||
                (volume.Length > 0 && !Regex.IsMatch(volume, @"^[1-9][0-9]{0,5}[mMgG]$")) || (fmt == "tar" && (pw.Length > 0 || volume.Length > 0)))
            {
                MessageBox.Show("파일 이름, 저장 폴더, 분할 크기 또는 TAR 옵션을 확인하세요.");
                return;
            }
            output = System.IO.Path.GetFullPath(output);
            if (files.Any(f => Directory.Exists(f) && (string.Equals(f, output, StringComparison.OrdinalIgnoreCase) || output.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))))
            {
                MessageBox.Show("압축 대상 폴더 내부에는 결과를 저장할 수 없습니다.");
                return;
            }

            bool canceled = false;
            string made = null;
            SetBusy(true);
            state.Text = "압축할 파일 크기를 확인하는 중...";
            var token = cts.Token;
            try
            {
                await Task.Run(() =>
                {
                    string stage = System.IO.Path.Combine(output, ".zipeasy-" + Guid.NewGuid().ToString("N") + "." + fmt);
                    var a = new List<string> { "a", "-t" + fmt, "-bsp1", "-sccUTF-8", "-spd", "-y" };
                    if (fmt != "tar") a.Add("-mx=" + lv);
                    if (pw.Length > 0) { a.Add("-p" + pw); a.Add(fmt == "zip" ? "-mem=AES256" : "-mhe=on"); }
                    if (volume.Length > 0) a.Add("-v" + volume);
                    a.AddRange(new[] { "--", stage });
                    a.AddRange(files.Select(f => ".\\" + System.IO.Path.GetFileName(f)));
                    try
                    {
                        long inputBytes = InputBytes(files, token);
                        job.Start("압축하는 중", 1, inputBytes);
                        job.NextItem(name + "." + fmt, inputBytes);
                        job.Step(0, 1, inputBytes);
                        Core.Run(a, parent, job.Percent, Append, token);
                        string final = System.IO.Path.Combine(output, name + "." + fmt);
                        int i = 2;
                        while (File.Exists(final) || Directory.Exists(final) || Directory.EnumerateFiles(output, System.IO.Path.GetFileName(final) + ".*").Any())
                            final = System.IO.Path.Combine(output, name + " (" + (i++) + ")." + fmt);
                        if (volume.Length == 0) { File.Move(stage, final); made = final; }
                        else
                        {
                            var parts = Directory.EnumerateFiles(output, System.IO.Path.GetFileName(stage) + ".*").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
                            if (parts.Length == 0) throw new IOException("분할 결과 없음");
                            foreach (var part in parts) File.Move(part, final + part.Substring(stage.Length));
                            made = final + parts[0].Substring(stage.Length);
                        }
                        Append("저장: " + final);
                    }
                    catch (OperationCanceledException)
                    {
                        canceled = true;
                        RemoveStageArchive(stage);
                        Append("사용자가 압축을 취소했습니다.");
                    }
                    catch
                    {
                        Append("압축 임시 결과: " + stage);
                        throw;
                    }
                });
                if (!canceled)
                {
                    state.Text = "완료";
                    bar.Value = bar.Maximum;
                }
            }
            catch (Exception ex) { Error(ex); return; }
            finally
            {
                SetBusy(false);
                if (canceled) Canceled();
            }
            if (canceled) return;
            // 만든 파일을 탐색기에서 선택한 채로 보여 줌 ("작업 후 폴더 열기" 설정)
            if (openFolder.Checked && made != null && File.Exists(made))
                try { Process.Start("explorer.exe", "/select," + Core.Q(made)); } catch (Exception ex) { Append("폴더를 열지 못했습니다: " + ex.Message); }
            if (auto.Checked) Close();
        }

        /// <summary>압축 대상 전체 크기(속도 계산용). 실패하면 0을 돌려 속도만 표시하지 않습니다.</summary>
        static long InputBytes(string[] files, CancellationToken token)
        {
            long total = 0;
            try
            {
                foreach (var f in files)
                {
                    token.ThrowIfCancellationRequested();
                    if (File.Exists(f)) total += new FileInfo(f).Length;
                    else if (Directory.Exists(f))
                        foreach (var x in new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            token.ThrowIfCancellationRequested();
                            total += x.Length;
                        }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { return 0; }
            return total;
        }

        /// <summary>취소된 압축의 미완성 임시 결과(.zipeasy-GUID.형식 및 .001 등 분할 파트)만 지웁니다.</summary>
        void RemoveStageArchive(string stage)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(stage), name = System.IO.Path.GetFileName(stage);
                var victims = Directory.EnumerateFiles(dir, name + "*")
                    .Where(p => string.Equals(p, stage, StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(System.IO.Path.GetFileName(p), "^" + Regex.Escape(name) + @"\.\d{3,}$"))
                    .ToList();
                foreach (var v in victims)
                {
                    if ((File.GetAttributes(v) & FileAttributes.ReparsePoint) != 0) { Append("링크라서 보존: " + v); continue; }
                    File.Delete(v);
                }
                if (victims.Count > 0) Append("미완성 임시 압축파일을 정리했습니다.");
            }
            catch (Exception ex) { Append("임시 압축파일 정리 실패(직접 확인 필요): " + stage + " / " + ex.Message); }
        }

        ComboBox Combo(string[] items, string value)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            c.Items.AddRange(items);
            c.SelectedIndex = Math.Max(0, Array.IndexOf(items, value));
            return c;
        }

        void Field(TableLayoutPanel p, int r, string title, Control c)
        {
            p.Controls.Add(new Label { Text = title, Anchor = AnchorStyles.Left, AutoSize = true }, 0, r);
            p.Controls.Add(c, 1, r);
        }

        void RecentMenu(Control anchor)
        {
            var menu = new ContextMenuStrip();
            foreach (string f in recent.Where(File.Exists))
            {
                string x = f;
                menu.Items.Add(System.IO.Path.GetFileName(x), null, (s, e) => { Clear(); AddPaths(new[] { x }, true); });
            }
            if (menu.Items.Count == 0) menu.Items.Add("최근 파일 없음").Enabled = false;
            menu.Closed += (s, e) => menu.Dispose();
            menu.Show(anchor, 0, anchor.Height);
        }

        // ───────────────────────── 환경설정 ─────────────────────────
        void Settings()
        {
            using (var f = new Form { Text = "ZipEasy 환경설정", Size = Ui.Size(650, 480), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false })
            {
                var tabs = new TabControl { Dock = DockStyle.Fill };

                var gen = new TabPage("일반 / 압축 해제");
                var panel = new TableLayoutPanel { Dock = DockStyle.Top, Height = Ui.S(215), ColumnCount = 2, RowCount = 5, Padding = Ui.Pad(12) };
                bool desktopBefore = DesktopShortcutIsOurs();
                var ds = new CheckBox { Checked = desktopBefore, Text = "바탕화면 바로가기", AutoSize = true, Enabled = AppInfo.RunningFromInstallDir };
                var d = new CheckBox { Checked = dark, Text = "다크 모드", AutoSize = true };
                var o = new CheckBox { Checked = openFolder.Checked, Text = "작업 후 폴더 열기 (압축 해제·압축)", AutoSize = true };
                var a = new CheckBox { Checked = auto.Checked, Text = "성공 시 창 닫기", AutoSize = true };
                var co = Combo(new[] { "이름 변경", "건너뛰기" }, conflict == 1 ? "건너뛰기" : "이름 변경");
                panel.Controls.Add(d, 1, 0);
                panel.Controls.Add(o, 1, 1);
                panel.Controls.Add(a, 1, 2);
                Field(panel, 3, "중복 파일", co);
                panel.Controls.Add(ds, 1, 4);
                gen.Controls.Add(panel);
                tabs.TabPages.Add(gen);

                var comp = new TabPage("압축");
                var pp = new TableLayoutPanel { Dock = DockStyle.Top, Height = Ui.S(100), ColumnCount = 2, RowCount = 2, Padding = Ui.Pad(12) };
                var fo = Combo(new[] { "zip", "7z", "tar" }, format);
                var le = Combo(new[] { "0", "1", "3", "5", "7", "9" }, level.ToString());
                Field(pp, 0, "기본 형식", fo);
                Field(pp, 1, "압축 수준", le);
                comp.Controls.Add(pp);
                tabs.TabPages.Add(comp);

                var advanced = new TabPage("고급");
                var cp = Combo(new[] { "자동", "65001", "949", "932", "936", "950" }, codepage);
                var ap = new TableLayoutPanel { Dock = DockStyle.Top, Height = Ui.S(50), ColumnCount = 2, RowCount = 1, Padding = Ui.Pad(12) };
                Field(ap, 0, "ZIP 파일명 코드페이지", cp);
                advanced.Controls.Add(ap);
                tabs.TabPages.Add(advanced);

                // 파일 연결: Windows가 실제로 쓰는 기본 앱을 조회해 표시
                var assoc = new TabPage("파일 연결");
                var lv = new ListView { Dock = DockStyle.Fill };
                InitList(lv, new[] { "확장자", "현재 기본 앱" }, new[] { 100, 370 });
                var tools = Flow();
                tools.Dock = DockStyle.Bottom;
                tools.Height = Ui.S(38);
                var unlinked = new CheckBox { Text = "미연결만", AutoSize = true };
                string exePath = AppInfo.InstalledExe;
                Action refresh = () =>
                {
                    lv.Items.Clear();
                    foreach (string ext in AppInfo.Extensions)
                    {
                        string name;
                        var st = Native.GetState(ext, exePath, out name);
                        bool connected = st == Native.AssocState.Connected;
                        if (unlinked.Checked && connected) continue;
                        var r = new ListViewItem(ext);
                        r.SubItems.Add(st == Native.AssocState.Unknown && !name.EndsWith("(확인 필요)") ? "확인 필요" : name);
                        if (connected) r.ForeColor = Color.SeaGreen;
                        lv.Items.Add(r);
                    }
                };
                var btn = new Button { Text = "기본 앱 설정", AutoSize = true };
                btn.Click += (s, e) =>
                {
                    try { Process.Start("ms-settings:defaultapps?registeredAppUser=ZipEasy"); }
                    catch { try { Process.Start("ms-settings:defaultapps"); } catch { } }
                };
                var refb = new Button { Text = "새로고침", AutoSize = true };
                refb.Click += (s, e) => refresh();
                tools.Controls.Add(btn);
                tools.Controls.Add(refb);
                tools.Controls.Add(unlinked);
                unlinked.CheckedChanged += (s, e) => refresh();
                f.Activated += (s, e) => refresh();
                assoc.Controls.Add(lv);
                assoc.Controls.Add(tools);
                tabs.TabPages.Add(assoc);
                refresh();

                var about = new TabPage("정보");
                var ab = Flow();
                ab.FlowDirection = FlowDirection.TopDown;
                ab.Controls.Add(new Label
                {
                    Text = "ZipEasy " + AppInfo.Version + " (단일 실행 파일, C# WinForms)\r\n설치 위치: " + Core.Root +
                           "\r\n압축 엔진: 7-Zip " + EngineVersionText() + " 공식 x64 (" + Core.Engine + ")" +
                           "\r\n7-Zip: Copyright (C) Igor Pavlov. GNU LGPL + unRAR 제한. 라이선스: engine\\License.txt",
                    AutoSize = true
                });
                bool update = false;
                var updateButton = new Button { Text = "업데이트 확인", AutoSize = true };
                updateButton.Click += (s, e) => { update = true; f.DialogResult = DialogResult.Cancel; };
                ab.Controls.Add(updateButton);
                var uninstall = new Button { Text = "ZipEasy 제거", AutoSize = true };
                bool remove = false;
                uninstall.Click += (s, e) =>
                {
                    if (MessageBox.Show("ZipEasy 제거를 시작하시겠습니까?", "제거", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    {
                        remove = true;
                        f.DialogResult = DialogResult.Cancel;
                    }
                };
                ab.Controls.Add(uninstall);
                about.Controls.Add(ab);
                tabs.TabPages.Add(about);

                var bottom = Flow();
                bottom.Dock = DockStyle.Bottom;
                bottom.Height = Ui.S(40);
                var apply = new Button { Text = "적용", DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
                bottom.Controls.Add(apply);
                bottom.Controls.Add(cancel);
                f.Controls.Add(tabs);
                f.Controls.Add(bottom);
                f.AcceptButton = apply;
                f.CancelButton = cancel;

                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    dark = d.Checked;
                    openFolder.Checked = o.Checked;
                    auto.Checked = a.Checked;
                    conflict = co.SelectedIndex;
                    if (ds.Enabled && ds.Checked != desktopBefore)
                    {
                        try
                        {
                            if (ds.Checked) Shortcuts.Create(Shortcuts.DesktopPath, AppInfo.InstalledExe);
                            else Shortcuts.RemoveIfOurs(Shortcuts.DesktopPath, AppInfo.InstalledExe);
                        }
                        catch (Exception ex) { MessageBox.Show("바탕화면 바로가기를 바꾸지 못했습니다: " + ex.Message, "ZipEasy"); }
                    }
                    format = fo.Text;
                    level = int.Parse(le.Text);
                    codepage = cp.Text;
                    ApplyTheme(this);
                    SavePrefs();
                }
                if (update && !remove) BeginInvoke((Action)CheckUpdate);
                if (remove)
                {
                    SavePrefs();
                    Process.Start(new ProcessStartInfo(AppInfo.SelfPath, "--uninstall --wait " + Process.GetCurrentProcess().Id) { UseShellExecute = false });
                    Close();
                }
            }
        }

        // ───────────────────────── 업데이트 ─────────────────────────
        /// <summary>[업데이트 확인]: GitHub 최신 릴리스 확인 → 확인 창 → 다운로드·검증 → 교체 후 새 버전 실행.</summary>
        async void CheckUpdate()
        {
            if (busy) return;
            if (!AppInfo.RunningFromInstallDir)
            {
                MessageBox.Show("설치된 ZipEasy에서만 업데이트할 수 있습니다.", "ZipEasy");
                return;
            }
            UpdateInfo info;
            SetBusy(true);
            state.Text = "업데이트 확인 중...";
            try { info = await Task.Run(() => Updater.CheckLatest()); }
            catch (Exception ex)
            {
                SetBusy(false);
                state.Text = "업데이트 확인 실패";
                MessageBox.Show(ex.Message, "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(false);

            if (!Updater.IsNewer(info))
            {
                state.Text = "최신 버전입니다 (" + AppInfo.Version + ")";
                MessageBox.Show("현재 최신 버전을 사용 중입니다.\r\n현재 버전: " + AppInfo.Version + (info != null ? "\r\n배포된 최신 버전: " + info.Tag.TrimStart('v', 'V') : ""), "업데이트 확인");
                return;
            }

            string other = Running.Find(Process.GetCurrentProcess().Id);
            if (other != null)
            {
                MessageBox.Show("다른 ZipEasy 창이 열려 있습니다. 다른 창을 모두 닫은 뒤 다시 [업데이트 확인]을 눌러 주세요.", "업데이트");
                return;
            }

            string notes = (info.Notes ?? "").Trim();
            notes = Regex.Replace(notes, @"(?im)^.*SHA256.*$", "").Trim();
            if (notes.Length > 1200) notes = notes.Substring(0, 1200) + " ...";
            if (MessageBox.Show("새 버전이 있습니다.\r\n\r\n현재 " + AppInfo.Version + "  →  새 버전 " + info.Tag.TrimStart('v', 'V') +
                    " (" + Core.Size(info.Size) + ")" + (notes.Length > 0 ? "\r\n\r\n변경 내용:\r\n" + notes : "") +
                    "\r\n\r\n지금 업데이트할까요? 받은 파일을 검사한 뒤 ZipEasy가 다시 시작됩니다.\r\n설정과 기본 앱 연결은 그대로 유지됩니다.",
                    "ZipEasy 업데이트", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                state.Text = "업데이트를 미뤘습니다";
                return;
            }

            SetBusy(true);
            state.Text = "업데이트 내려받는 중...";
            var token = cts.Token;
            string downloaded = Updater.DownloadPath;
            job.Start("업데이트 내려받는 중", 1, info.Size);
            job.NextItem("", info.Size);
            try
            {
                await Task.Run(() => Updater.Download(info, downloaded, job.Percent, token));
                job.Stop();
                state.Text = "검사 완료 · 새 버전을 시작하는 중...";
                SavePrefs();
                await Task.Run(() => Updater.ApplyAndLaunch(downloaded));
            }
            catch (OperationCanceledException)
            {
                SetBusy(false);
                Canceled();
                return;
            }
            catch (Exception ex)
            {
                SetBusy(false);
                Error(new IOException("업데이트 실패: " + ex.Message + "\r\n현재 버전은 그대로 사용할 수 있습니다.", ex));
                return;
            }
            // 새 버전이 정상 시작됨 → 이 창은 설정을 다시 저장하지 않고 닫습니다.
            skipSave = true;
            SetBusy(false);
            Close();
        }

        static bool DesktopShortcutIsOurs()
        {
            try
            {
                return File.Exists(Shortcuts.DesktopPath) &&
                       string.Equals(Path.GetFullPath(Shortcuts.ReadTarget(Shortcuts.DesktopPath)), Path.GetFullPath(AppInfo.InstalledExe), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static string EngineVersionText()
        {
            try { return FileVersionInfo.GetVersionInfo(Core.Engine).ProductVersion ?? "?"; } catch { return "?"; }
        }

        // ───────────────────────── 설정 저장 / 테마 ─────────────────────────
        void LoadPrefs()
        {
            prefs.Load();
            auto.Checked = prefs.GetBool("auto", false);
            openFolder.Checked = prefs.GetBool("openFolder", true);
            dark = prefs.GetBool("dark", false);
            conflict = prefs.GetInt("conflict", 0);
            codepage = prefs.GetStr("codepage", "자동");
            format = prefs.GetStr("format", "zip");
            level = prefs.GetInt("level", 5);
            Size = new Size(Math.Max(Ui.S(760), Math.Min(Ui.S(2500), prefs.GetInt("width", Ui.S(1010)))), Math.Max(Ui.S(600), Math.Min(Ui.S(1800), prefs.GetInt("height", Ui.S(790)))));
            foreach (var x in prefs.GetList("recent")) if (File.Exists(x)) recent.Add(x);
            try
            {
                // 작은 화면에서는 창이 화면 밖으로 넘어가지 않게 작업 영역 안으로 줄입니다.
                var area = Screen.PrimaryScreen.WorkingArea;
                if (Width > area.Width || Height > area.Height)
                {
                    MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
                    Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                }
            }
            catch { }
            if (prefs.GetBool("maximized", false)) WindowState = FormWindowState.Maximized;
        }

        void SavePrefs()
        {
            prefs.Set("auto", auto.Checked);
            prefs.Set("openFolder", openFolder.Checked);
            prefs.Set("dark", dark);
            prefs.Set("conflict", conflict);
            prefs.Set("codepage", codepage);
            prefs.Set("format", format);
            prefs.Set("level", level);
            // 최대화·최소화 상태로 닫아도 원래 창 크기를 저장하고, 최대화 여부는 따로 기억합니다.
            var normal = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            if (normal.Width >= Ui.S(300) && normal.Height >= Ui.S(200))
            {
                prefs.Set("width", normal.Width);
                prefs.Set("height", normal.Height);
            }
            if (WindowState != FormWindowState.Minimized)
            {
                prefs.Set("maximized", WindowState == FormWindowState.Maximized);
                prefs.Set("queueHeight", split.SplitterDistance);
            }
            prefs.Set("recent", recent.ToArray());
            prefs.Save();
        }

        void ApplyTheme(Control c)
        {
            c.BackColor = dark ? Color.FromArgb(38, 40, 44) : SystemColors.Control;
            c.ForeColor = dark ? Color.Gainsboro : SystemColors.ControlText;
            if (c is TextBox || c is ListView || c is ComboBox) c.BackColor = dark ? Color.FromArgb(48, 50, 54) : SystemColors.Window;
            foreach (Control child in c.Controls) ApplyTheme(child);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ZipEasy
{
    /// <summary>압축파일 내부 항목 하나.</summary>
    sealed class Entry
    {
        public string Path, Date;
        public bool Folder, Encrypted;
        public long Size, Packed;
    }

    /// <summary>분할 압축의 파트 하나.</summary>
    sealed class Part
    {
        public string Path;
        public long Number, Bytes;
    }

    /// <summary>한 번에 처리되는 압축 묶음(단일 파일 또는 분할 세트).</summary>
    sealed class Group
    {
        public string First, Kind;
        public List<Part> Parts = new List<Part>();
        public List<string> Warnings = new List<string>();
        public long Bytes { get { return Parts.Sum(p => p.Bytes); } }
    }

    sealed class Result
    {
        public int Code;
        public string Output;
    }

    /// <summary>7-Zip 엔진 호출, 분할 탐지, 경로 안전 검사 등 화면과 무관한 핵심 기능.</summary>
    static class Core
    {
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public static string Engine = System.IO.Path.Combine(Root, "engine", "7z.exe");

        /// <summary>Windows 명령줄 규칙에 맞게 인수 하나를 따옴표로 감쌉니다.</summary>
        public static string Q(string s)
        {
            return "\"" + Regex.Replace(Regex.Replace(s ?? "", @"(\\*)""", "$1$1\\\""), @"(\\+)$", "$1$1") + "\"";
        }

        public static string Size(long n)
        {
            if (n >= 1073741824L) return (n / 1073741824.0).ToString("N2") + " GiB";
            if (n >= 1048576) return (n / 1048576.0).ToString("N2") + " MiB";
            if (n >= 1024) return (n / 1024.0).ToString("N2") + " KiB";
            return n.ToString("N0") + " B";
        }

        // ───────────────────────── 분할 파일 탐지 (0.3.0과 동일한 동작) ─────────────────────────
        public static Group Discover(string path)
        {
            path = System.IO.Path.GetFullPath(path);
            var g = new Group { First = path, Kind = "" };
            if (Directory.Exists(path))
            {
                g.Parts.Add(new Part { Path = path });
                return g;
            }

            var name = System.IO.Path.GetFileName(path);
            var dir = System.IO.Path.GetDirectoryName(path);
            string pattern = null, main = null;
            long start = 1;
            bool zip = false;

            var m = Regex.Match(name, @"^(.*\.part)(\d+)\.rar$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                g.Kind = "RAR";
                pattern = "^" + Regex.Escape(m.Groups[1].Value) + @"(\d+)\.rar$";
            }
            else if ((m = Regex.Match(name, @"^(.*\.(?:7z|zip|rar))\.\d{3,}$", RegexOptions.IgnoreCase)).Success)
            {
                g.Kind = "숫자 분할";
                pattern = "^" + Regex.Escape(m.Groups[1].Value) + @"\.(\d{3,})$";
            }
            else if ((m = Regex.Match(name, @"^(.+)\.\d{3}$")).Success && File.Exists(System.IO.Path.Combine(dir, m.Groups[1].Value + ".001")))
            {
                // movie.001, a.tar.gz.001 같은 일반 분할. 이름이 우연히 숫자로 끝나는 일반 파일을
                // 분할로 오해하지 않도록 같은 폴더에 .001이 있을 때만 묶습니다.
                g.Kind = "숫자 분할";
                pattern = "^" + Regex.Escape(m.Groups[1].Value) + @"\.(\d{3})$";
            }
            else if ((m = Regex.Match(name, @"^(.*)\.(rar|r\d{2}|zip|z\d{2})$", RegexOptions.IgnoreCase)).Success ||
                     ((m = Regex.Match(name, @"^(.*)\.([s-y]\d{2})$", RegexOptions.IgnoreCase)).Success && File.Exists(System.IO.Path.Combine(dir, m.Groups[1].Value + ".rar"))))
            {
                zip = m.Groups[2].Value.StartsWith("z", StringComparison.OrdinalIgnoreCase);
                string b = m.Groups[1].Value;
                g.Kind = zip ? "ZIP 분할" : "RAR 구형";
                pattern = "^" + Regex.Escape(b) + (zip ? @"\.z(\d{2})$" : @"\.([r-y]\d{2})$");
                main = System.IO.Path.Combine(dir, b + (zip ? ".zip" : ".rar"));
                start = zip ? 1 : 0;
            }

            if (pattern != null)
            {
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    var match = Regex.Match(System.IO.Path.GetFileName(f), pattern, RegexOptions.IgnoreCase);
                    if (!match.Success) continue;
                    string num = match.Groups[1].Value;
                    long n, offset = 0;
                    if (char.IsLetter(num[0]))
                    {
                        // 구형 RAR: .r00~.r99 다음은 .s00, .t00 … 순서
                        offset = (char.ToLowerInvariant(num[0]) - 'r') * 100;
                        num = num.Substring(1);
                    }
                    if (long.TryParse(num, out n) && (n += offset) >= 0)
                        g.Parts.Add(new Part { Path = f, Number = n, Bytes = new FileInfo(f).Length });
                }
                g.Parts = g.Parts.OrderBy(p => p.Number).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
            }

            if (pattern == null || (main != null && g.Parts.Count == 0 && string.Equals(main, path, StringComparison.OrdinalIgnoreCase)))
            {
                g.Kind = "";
                g.Parts.Clear();
                g.Parts.Add(new Part { Path = path, Bytes = new FileInfo(path).Length });
                return g;
            }

            long expected = start;
            foreach (var p in g.Parts)
            {
                if (p.Number < expected) g.Warnings.Add("중복 또는 잘못된 번호: " + p.Number);
                else if (p.Number > expected) g.Warnings.Add("누락 번호: " + expected + " ~ " + (p.Number - 1));
                if (p.Number >= expected && p.Number < long.MaxValue) expected = p.Number + 1;
            }

            if (main != null)
            {
                g.First = main;
                if (File.Exists(main))
                {
                    var p = new Part { Path = main, Number = -1, Bytes = new FileInfo(main).Length };
                    if (zip) g.Parts.Add(p); else g.Parts.Insert(0, p);
                }
                else g.Warnings.Add("본체 누락: " + System.IO.Path.GetFileName(main));
            }
            else
            {
                var p = g.Parts.FirstOrDefault(x => x.Number == 1);
                if (p != null) g.First = p.Path; else g.Warnings.Add("첫 번째 분할 파일 누락");
            }
            return g;
        }

        public static string Base(string path)
        {
            string s = Regex.Replace(System.IO.Path.GetFileName(path),
                @"(?i)\.part\d+\.rar$|\.(7z|zip|rar)\.\d+$|\.tar\.(gz|bz2|xz|zst)(\.\d{3})?$|\.(7z|zip|rar|tar|gz|bz2|xz|zst|cab|iso|wim|arj|lzh|tgz|tbz2|txz|001)$", "");
            return s.Length == 0 ? "압축 해제" : s;
        }

        /// <summary>압축 내부 경로가 안전한 상대 경로인지 검사합니다.</summary>
        public static bool Safe(string path)
        {
            if (string.IsNullOrEmpty(path) || path.StartsWith("\\") || path.StartsWith("/") || Regex.IsMatch(path, @"[\x00-\x1f:<>""|?*]"))
                return false;
            return path.Split('\\', '/').All(p =>
                p.Length > 0 && p != "." && p != ".." && !p.EndsWith(".") && !p.EndsWith(" ") &&
                !Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase));
        }

        /// <summary>7z l -slt 출력 해석.</summary>
        public static List<Entry> Parse(string raw, bool validate)
        {
            var sep = Regex.Match(raw, @"(?m)^-{10,}[ \t]*\r?$");
            if (!sep.Success) throw new InvalidDataException("압축 내부 목록을 읽을 수 없습니다.");
            var list = new List<Entry>();
            Entry e = null;
            foreach (string line in Regex.Split(raw.Substring(sep.Index + sep.Length), @"\r?\n"))
            {
                if (line.StartsWith("Path = ", StringComparison.Ordinal))
                {
                    if (e != null) list.Add(e);
                    e = new Entry { Path = line.Substring(7).Replace('/', '\\') };
                    if (validate && !Safe(e.Path)) throw new InvalidDataException("안전하지 않은 내부 경로: " + e.Path);
                }
                else if (e != null)
                {
                    long n;
                    if (line.StartsWith("Size = ") && long.TryParse(line.Substring(7), out n)) e.Size = n;
                    else if (line.StartsWith("Packed Size = ") && long.TryParse(line.Substring(14), out n)) e.Packed = n;
                    else if (line.StartsWith("Modified = ")) e.Date = line.Substring(11);
                    else if (line == "Encrypted = +") e.Encrypted = true;
                    else if (line == "Folder = +" || (line.StartsWith("Attributes = ") && line.Substring(13).StartsWith("D"))) e.Folder = true;

                    if (validate && Regex.IsMatch(line, @"^(Symbolic Link|Hard Link) = .+|^Attributes = .*\bl[rwx-]{9}\b", RegexOptions.IgnoreCase))
                        throw new InvalidDataException("링크가 포함된 압축파일은 자동 해제하지 않습니다.");
                }
            }
            if (e != null) list.Add(e);
            if (list.Count == 0) throw new InvalidDataException("압축 내부에 항목이 없습니다.");
            return list;
        }

        // ───────────────────────── 7-Zip 실행 ─────────────────────────
        static readonly Regex ProgressRx = new Regex(@"^\s*(\d{1,3})%", RegexOptions.Compiled);

        /// <summary>
        /// 7-Zip을 실행합니다. 7-Zip은 진행률을 줄바꿈 없이 백스페이스(\b)로 덮어쓰므로
        /// 표준 출력을 한 글자씩 읽어 진행률을 즉시 해석합니다. 취소하면 엔진 프로세스를 종료합니다.
        /// </summary>
        public static Result Run(IEnumerable<string> args, string cwd, Action<int> progress, Action<string> log, CancellationToken cancel = default(CancellationToken))
        {
            cancel.ThrowIfCancellationRequested();
            var psi = new ProcessStartInfo(Engine, string.Join(" ", args.Select(Q)))
            {
                WorkingDirectory = cwd,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            var output = new StringBuilder();
            var err = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                if (!p.Start()) throw new IOException("7-Zip 시작 실패");
                p.StandardInput.Close();
                p.BeginErrorReadLine();

                bool killed = false;
                using (cancel.Register(() =>
                {
                    killed = true;
                    try { if (!p.HasExited) p.Kill(); } catch { }
                }))
                {
                    ReadOutput(p.StandardOutput, output, progress);
                    p.WaitForExit();
                }

                if (killed || cancel.IsCancellationRequested) throw new OperationCanceledException("사용자가 작업을 취소했습니다.");

                string o = output.ToString(), r;
                lock (err) r = err.ToString();
                if (log != null && r.Length > 0) log(r);
                if (p.ExitCode != 0)
                    throw new IOException("7-Zip 종료 코드 " + p.ExitCode + "\r\n" + r + "\r\n" + o.Substring(Math.Max(0, o.Length - 2500)));
                return new Result { Code = p.ExitCode, Output = o };
            }
        }

        /// <summary>표준 출력을 글자 단위로 읽고, 백스페이스로 덮어쓰는 진행률 조각은 로그에서 빼고 진행률로만 보고합니다.</summary>
        static void ReadOutput(StreamReader reader, StringBuilder output, Action<int> progress)
        {
            var token = new StringBuilder();
            var buffer = new char[8192];
            int read;
            Action<bool> flush = endOfLine =>
            {
                if (token.Length == 0) return;
                string t = token.ToString();
                token.Clear();
                if (progress != null)
                {
                    var m = ProgressRx.Match(t);
                    int n;
                    if (m.Success && int.TryParse(m.Groups[1].Value, out n) && n <= 100)
                    {
                        progress(n);
                        return;
                    }
                    if (!endOfLine && t.Trim().Length == 0) return; // 진행률을 지우는 공백 조각
                }
                output.Append(t);
            };
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    char c = buffer[i];
                    if (c == '\b') { flush(false); continue; }
                    token.Append(c);
                    if (c == '\n') flush(true);
                }
            }
            flush(true);
        }

        static readonly Regex DoubleExt = new Regex(@"\.tar\.(gz|bz2|xz|zst)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// 겹치지 않는 이름을 만듭니다. 파일은 확장자 앞에 번호를 넣고(a.zip → a (2).zip, a.tar.gz → a (2).tar.gz),
        /// 폴더는 뒤에 붙입니다(사진 → 사진 (2)). 0.4.3까지는 파일도 a.zip (2)처럼 붙어 확장자가 깨졌습니다.
        /// </summary>
        public static string Unique(string dir, string name, bool isFile = false)
        {
            string f = System.IO.Path.Combine(dir, name);
            if (!File.Exists(f) && !Directory.Exists(f)) return f;
            string stem = name, ext = "";
            if (isFile)
            {
                var m = DoubleExt.Match(name);
                ext = m.Success ? m.Value : System.IO.Path.GetExtension(name);
                if (ext.Length > 0 && ext.Length < name.Length) stem = name.Substring(0, name.Length - ext.Length);
                else ext = "";
            }
            for (int i = 2; ; i++)
            {
                f = System.IO.Path.Combine(dir, stem + " (" + i + ")" + ext);
                if (!File.Exists(f) && !Directory.Exists(f)) return f;
            }
        }

        /// <summary>7-Zip 오류가 암호 문제(암호 없음·틀림)인지 판단합니다. ZIP·7z 모두 "Wrong password" 문구를 냅니다.</summary>
        public static bool IsPasswordError(Exception ex)
        {
            return ex != null && Regex.IsMatch(ex.Message, @"Wrong password|encrypted archive", RegexOptions.IgnoreCase);
        }

        public static void NoReparse(string dir)
        {
            foreach (string p in Directory.EnumerateFileSystemEntries(dir))
            {
                var a = File.GetAttributes(p);
                if ((a & FileAttributes.ReparsePoint) != 0) throw new IOException("링크 또는 재분석 지점 발견: " + p);
                if ((a & FileAttributes.Directory) != 0) NoReparse(p);
            }
        }

        /// <summary>
        /// 이 프로그램이 직접 만든 임시 폴더(.zipeasy-GUID)만 지웁니다. 링크가 하나라도 있으면 지우지 않고 보존합니다.
        /// </summary>
        public static bool DeleteOwnStage(string stage)
        {
            try
            {
                if (string.IsNullOrEmpty(stage) || !Directory.Exists(stage)) return true;
                if (!Regex.IsMatch(System.IO.Path.GetFileName(stage), @"^(\.zipeasy-|ZipEasy-preview-)[0-9a-f]{32}$")) return false;
                if ((File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0) return false;
                NoReparse(stage);
                Directory.Delete(stage, true);
                return true;
            }
            catch { return false; }
        }

        // ───────────────────────── 자체 검사 (개발/설치 검증용) ─────────────────────────
        /// <summary>개발용 확장 검사(--self-test에서만 실행, 설치할 때는 실행하지 않음): 일반 분할과 암호 오류 감지.</summary>
        public static void ExtendedSelfTest()
        {
            string d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZipEasy-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                var data = new byte[300000];
                new Random(7).NextBytes(data);
                File.WriteAllBytes(System.IO.Path.Combine(d, "자료.bin"), data);

                // 1) 일반 이름 분할(movie.001 …): 두 번째 파트를 골라도 첫 파트부터 풀리는지
                string whole = System.IO.Path.Combine(d, "whole.7z");
                Run(new[] { "a", "-t7z", "-mx=1", "-y", "-sccUTF-8", "--", whole, "자료.bin" }, d, null, null);
                var bytes = File.ReadAllBytes(whole);
                const int chunk = 100000;
                int count = 0;
                for (int pos = 0; pos < bytes.Length; pos += chunk)
                    File.WriteAllBytes(System.IO.Path.Combine(d, "movie." + (++count).ToString("000")), bytes.Skip(pos).Take(chunk).ToArray());
                var g = Discover(System.IO.Path.Combine(d, "movie.002"));
                if (g.Parts.Count != count || !g.First.EndsWith("movie.001") || g.Warnings.Count != 0) throw new Exception("일반 분할 인식 실패");
                string o = System.IO.Path.Combine(d, "out-split");
                Run(new[] { "x", "-y", "-sccUTF-8", "-p", "-o" + o, "--", g.First }, d, null, null);
                if (!File.ReadAllBytes(System.IO.Path.Combine(o, "자료.bin")).SequenceEqual(data)) throw new Exception("일반 분할 해제 결과 불일치");

                // 2) 암호: 없음/틀림은 암호 오류로 감지하고, 맞으면 풀리는지 (ZIP, 7z, 목록까지 잠긴 7z)
                foreach (var kind in new[] { "zip", "7z", "7z-mhe" })
                {
                    string fmt = kind.StartsWith("zip") ? "zip" : "7z", arc = System.IO.Path.Combine(d, "pw-" + kind + "." + fmt);
                    var a = new List<string> { "a", "-t" + fmt, "-psecret", "-y", "-sccUTF-8" };
                    if (fmt == "zip") a.Add("-mem=AES256");
                    if (kind == "7z-mhe") a.Add("-mhe=on");
                    a.AddRange(new[] { "--", arc, "자료.bin" });
                    Run(a, d, null, null);
                    foreach (var bad in new[] { "", "wrong" })
                    {
                        Exception err = null;
                        try { Run(new[] { "x", "-y", "-sccUTF-8", "-p" + bad, "-o" + System.IO.Path.Combine(d, "bad"), "--", arc }, d, null, null); }
                        catch (IOException ex) { err = ex; }
                        if (!IsPasswordError(err)) throw new Exception("암호 오류 감지 실패: " + kind + " / '" + bad + "' / " + (err == null ? "오류 없음" : err.Message));
                    }
                    string good = System.IO.Path.Combine(d, "good-" + kind);
                    Run(new[] { "x", "-y", "-sccUTF-8", "-psecret", "-o" + good, "--", arc }, d, null, null);
                    if (!File.ReadAllBytes(System.IO.Path.Combine(good, "자료.bin")).SequenceEqual(data)) throw new Exception("암호 해제 결과 불일치: " + kind);
                }
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        public static void SelfTest()
        {
            if (Q("a b") != "\"a b\"" || Safe("..\\bad") || Safe("C:\\bad") || !Safe("폴더\\파일.txt"))
                throw new Exception("경로/인수 검사 실패");
            if (Parse("head\r\n----------\r\nPath = a.txt\r\nSize = 12\r\n", true)[0].Size != 12)
                throw new Exception("목록 검사 실패");

            string d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZipEasy-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                for (int i = 1; i <= 5; i++) File.WriteAllText(System.IO.Path.Combine(d, "a.part" + i + ".rar"), "x");
                var g = Discover(System.IO.Path.Combine(d, "a.part4.rar"));
                if (g.Parts.Count != 5 || !g.First.EndsWith("part1.rar") || g.Warnings.Count != 0) throw new Exception("분할 검사 실패");
                File.Delete(System.IO.Path.Combine(d, "a.part3.rar"));
                if (Discover(g.First).Warnings.Count == 0) throw new Exception("누락 검사 실패");

                if (!File.Exists(Engine)) throw new Exception("자체 검사에 필요한 7-Zip 엔진 없음");
                string info = Run(new[] { "i" }, d, null, null).Output;
                if (!Regex.IsMatch(info, @"(?im)\bRar5?\b") || !Regex.IsMatch(info, @"(?im)\b7z\b")) throw new Exception("엔진 형식 지원 검사 실패 (RAR/7z)");

                string source = System.IO.Path.Combine(d, "sample.txt");
                File.WriteAllText(source, "ZipEasy smoke test", Encoding.UTF8);
                foreach (string fmt in new[] { "zip", "7z" })
                {
                    string arc = System.IO.Path.Combine(d, "sample." + fmt);
                    int lastProgress = -1;
                    Run(new[] { "a", "-t" + fmt, "-mx=5", "-bsp1", "-y", "-sccUTF-8", "--", arc, "sample.txt" }, d, p => lastProgress = p, null);
                    var listing = Run(new[] { "l", "-slt", "-sccUTF-8", "--", arc }, d, null, null);
                    if (!Parse(listing.Output, true).Any(x => x.Path == "sample.txt")) throw new Exception("엔진 목록 검사 실패");
                    Run(new[] { "t", "-sccUTF-8", "--", arc }, d, null, null);
                    string output = System.IO.Path.Combine(d, "out-" + fmt);
                    Run(new[] { "x", "-y", "-sccUTF-8", "-o" + output, "--", arc }, d, null, null);
                    if (File.ReadAllText(System.IO.Path.Combine(output, "sample.txt"), Encoding.UTF8) != "ZipEasy smoke test")
                        throw new Exception("엔진 압축 해제 검사 실패");
                }
            }
            finally
            {
                try { Directory.Delete(d, true); } catch { }
            }
        }
    }
}

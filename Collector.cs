using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace ZipEasy
{
    /// <summary>
    /// 탐색기에서 여러 파일을 골라 [ZipEasy 압축하기]를 누르면 Windows는 선택한 항목마다 ZipEasy를 하나씩 실행합니다.
    /// 가장 먼저 시작한 ZipEasy가 "수집 담당"이 되어 나머지 실행분이 보내는 경로를 잠깐 모은 뒤, 압축 창 하나로 묶습니다.
    /// 나머지 실행분은 경로만 넘기고 바로 끝납니다. 같은 Windows 사용자·같은 로그인 세션 안에서만 주고받습니다.
    /// </summary>
    static class Collector
    {
        const int FirstWaitMs = 1200;  // 첫 경로를 기다리는 시간(다른 실행분이 뜨는 시간)
        const int QuietWaitMs = 800;   // 마지막 경로 이후 더 오는지 기다리는 시간
        const int MaxTotalMs = 20000;  // 아무리 많아도 이 시간 안에 압축 창을 띄움
        const int MaxItems = 5000;

        static string Key(string action)
        {
            return "ZipEasy.Collect." + action + "." + Process.GetCurrentProcess().SessionId;
        }

        /// <summary>
        /// 모은 경로 목록을 돌려줍니다. null이면 이 실행분은 경로를 다른 ZipEasy에 넘겼으므로 바로 종료하면 됩니다.
        /// </summary>
        public static List<string> Gather(string action, string path)
        {
            string key = Key(action);
            bool first;
            using (var mutex = new Mutex(true, @"Local\" + key, out first))
            {
                if (!first)
                {
                    if (Send(key, path)) return null;
                    return new List<string> { path }; // 넘기지 못하면 혼자 처리(창이 하나 더 뜰 뿐 동작에는 문제 없음)
                }
                try { return Listen(key, path); }
                finally { try { mutex.ReleaseMutex(); } catch { } }
            }
        }

        static bool Send(string key, string path)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 3000)
            {
                try
                {
                    using (var client = new NamedPipeClientStream(".", key, PipeDirection.Out))
                    {
                        client.Connect(500);
                        var bytes = Encoding.UTF8.GetBytes(path + "\n");
                        client.Write(bytes, 0, bytes.Length);
                        client.Flush();
                        client.WaitForPipeDrain();
                        return true;
                    }
                }
                catch (TimeoutException) { }
                catch (IOException) { Thread.Sleep(100); }
            }
            return false;
        }

        static List<string> Listen(string key, string path)
        {
            var list = new List<string> { path };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path };
            var total = Stopwatch.StartNew();
            int wait = FirstWaitMs;
            while (total.ElapsedMilliseconds < MaxTotalMs && list.Count < MaxItems)
            {
                using (var server = new NamedPipeServerStream(key, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                {
                    var pending = server.BeginWaitForConnection(null, null);
                    if (!pending.AsyncWaitHandle.WaitOne(wait)) break; // 조용해짐 → 수집 끝
                    try
                    {
                        server.EndWaitForConnection(pending);
                        using (var reader = new StreamReader(server, Encoding.UTF8))
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                line = line.Trim();
                                if (line.Length > 0 && (File.Exists(line) || Directory.Exists(line)) && seen.Add(line)) list.Add(line);
                            }
                        }
                    }
                    catch (IOException) { }
                }
                wait = QuietWaitMs;
            }
            return list;
        }
    }
}

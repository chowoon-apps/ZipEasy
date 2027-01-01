using System;

namespace ZipEasy
{
    /// <summary>
    /// 작업 전체의 진행 상황. 여러 묶음을 처리해도 막대가 0%로 돌아가지 않도록 전체 용량을 기준으로 계산합니다.
    /// 7-Zip은 1% 단위로만 알려 주므로, 엔진이 읽은 용량으로 그 사이(0.1% 단위)를 채웁니다. 화면과 작업 스레드에서 함께 씁니다.
    /// </summary>
    sealed class JobProgress
    {
        readonly object gate = new object();
        string verb = "", name = "";
        int index, count, percent;
        long total, done, itemBytes, stepBytes;
        double from, to, shown;
        bool active;

        public bool Active { get { lock (gate) return active; } }

        public void Start(string verb, int count, long total)
        {
            lock (gate)
            {
                this.verb = verb; this.count = Math.Max(1, count); this.total = total;
                name = ""; index = 0; percent = 0; done = itemBytes = stepBytes = 0; from = 0; to = 1; shown = 0;
                active = true;
            }
        }

        public void Stop() { lock (gate) active = false; }

        /// <summary>다음 묶음으로 넘어갑니다. 앞 묶음은 성공·실패와 관계없이 처리한 것으로 셉니다.</summary>
        public void NextItem(string name, long bytes)
        {
            lock (gate)
            {
                done += itemBytes; itemBytes = Math.Max(0, bytes);
                index++; this.name = name ?? "";
                from = 0; to = 1; percent = 0; stepBytes = 0;
            }
        }

        /// <summary>묶음 안의 단계(.tar.gz는 2단계). bytes는 이 단계에서 엔진이 읽을 용량.</summary>
        public void Step(double from, double to, long bytes)
        {
            lock (gate) { this.from = from; this.to = to; stepBytes = bytes; percent = 0; }
        }

        public void Percent(int p)
        {
            lock (gate) if (p > percent) percent = Math.Min(100, p);
        }

        /// <summary>전체 진행률(0~1). 뒤로 가지 않습니다. readBytes는 엔진이 지금까지 읽은 용량(모르면 0).</summary>
        public double Fraction(long readBytes)
        {
            lock (gate)
            {
                double p = percent;
                if (readBytes > 0 && stepBytes > 0) p = Math.Max(p, Math.Min(percent + 0.9, readBytes * 100.0 / stepBytes));
                double item = from + (to - from) * Math.Min(100, p) / 100.0;
                double f = total > 0 ? (done + itemBytes * item) / total : (Math.Max(0, index - 1) + item) / count;
                shown = Math.Max(shown, Math.Max(0, Math.Min(1, f)));
                return shown;
            }
        }

        /// <summary>화면 안내 문구. 예: 압축 푸는 중 · 전체 34.2% · 1.20 GiB / 3.50 GiB · 약 3분 20초 남음 · 2/3번째 영화B.part1.rar</summary>
        public string Text(double fraction, TimeSpan worked)
        {
            lock (gate)
            {
                string s = verb + " · " + (count > 1 ? "전체 " : "") + (Math.Floor(fraction * 1000) / 10).ToString("0.0") + "%";
                if (total > 0) s += " · " + Core.Size((long)(total * fraction)) + " / " + Core.Size(total);
                if (fraction >= 0.999) s += " · 마무리 중";
                else if (fraction >= 0.01 && worked.TotalSeconds >= 3)
                    s += " · 약 " + Time(worked.TotalSeconds * (1 - fraction) / fraction) + " 남음";
                else s += " · " + Time(worked.TotalSeconds) + " 지남";
                if (count > 1 && index > 0) s += " · " + index + "/" + count + "번째";
                if (name.Length > 0) s += (count > 1 ? " " : " · ") + name;
                return s;
            }
        }

        public static string Time(double seconds)
        {
            long s = (long)Math.Max(0, Math.Min(seconds, 359999));
            if (s >= 3600) return s / 3600 + "시간 " + s % 3600 / 60 + "분";
            if (s >= 60) return s / 60 + "분 " + s % 60 + "초";
            return s + "초";
        }
    }
}

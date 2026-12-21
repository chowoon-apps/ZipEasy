using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZipEasy
{
    /// <summary>
    /// 고해상도 화면 대응. 프로그램은 매니페스트로 "시스템 DPI 인식"을 선언하므로 Windows가 화면을 흐릿하게 늘리지 않습니다.
    /// 글꼴(pt 단위)은 Windows가 자동으로 키우고, 코드에 적은 픽셀 값(버튼 높이, 열 너비 등)은 여기서 같은 배율로 키웁니다.
    /// 예: 배율 150%(144 DPI)면 30px → 45px.
    /// </summary>
    static class Ui
    {
        public static readonly float Scale = DetectScale();

        static float DetectScale()
        {
            try
            {
                // 화면 확인용 시험 값(개발용). 일반 사용에서는 설정하지 않습니다.
                float forced;
                var env = Environment.GetEnvironmentVariable("ZIPEASY_UI_SCALE");
                if (env != null && float.TryParse(env, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out forced) && forced >= 1 && forced <= 4)
                    return forced;
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                    return Math.Max(1f, Math.Min(4f, g.DpiX / 96f));
            }
            catch { return 1f; }
        }

        public static int S(int px)
        {
            return (int)Math.Round(px * Scale);
        }

        public static Size Size(int w, int h)
        {
            return new Size(S(w), S(h));
        }

        public static Padding Pad(int all)
        {
            return new Padding(S(all));
        }

        public static Padding Pad(int left, int top, int right, int bottom)
        {
            return new Padding(S(left), S(top), S(right), S(bottom));
        }
    }
}

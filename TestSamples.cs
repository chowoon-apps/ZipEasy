namespace ZipEasy
{
    /// <summary>자체 검사용 작은 견본(리눅스 tar로 제작, 내용은 시험용 텍스트).</summary>
    static class TestSamples
    {
        public static string Get(string name)
        {
            switch (name)
            {
                case "dot.tar.gz": return "H4sIAAAAAAAAA+3TPQ6CMBjG8c6eghOUUvpxHjedSBATR2O8AgkDB/FMKncQGRg6QBwKUf+/5W2gw0seHpmK6FTPWzvMXjiHc2bzTDulvdP9c+8zKxIbfzUhjodqWyaJKIuimro39/5LybSrm2d7jfkbfJx/ppXR5L+EMf/HpZHVKconvgN2xkzk74P8c+eMSFSMZUJ/nn9Xt/fbebP2GliJTLexaj+a738e9F855+n/EnZ7ug8AAAAAAAAAAAAAv+AF/PgicAAoAAA=";
                case "zst.tar.zst": return "KLUv/QRYDQUAAsYVHrAnHQ0MIw7Iik9rBAh2Hw+JOixo2ntvKbMOCY5oCoJA+o2Ow4wCIsEoja/4o6e0GqEBFoPiCfPALBalOawNQZLeJUdjg6prpo1urqdXIlJY20rdtntYGgD9u2sALLj/L1Q8BlQC3Q2QJcACoIHSL6aZzFUA2FZqwIBqoLsgHAUmwwZUeoCIQCoQE9MAFUPhAAh/ALLBCgCOlcv4BIYWn7A2";
                default: return "H4sIAAAAAAAAA+3WPw6CMBgF8M6eoiewf2j7nYdNopGEYuJojFcgYfAgnknlDiKDMR0gDIUo77eUBBI+ePQFL1h0skXWdmsrXLtjZROlndTkNJNKSq0Zt/FHY+zgy7TgnBV5XvZdN3T+R3nRVPXzeon5GYzPXytDyH8Kn/wf53pdHqM84jtgZ0xP/hTknxApxmWMYUILz7+prvfbaTX3GDATL3bZfhv3Ht0OJxrR/8o5ybhOYzXSl4Xvfy/iv+Th/k/C/z8ig/6fwiZD9wMAAAAAAAAAAAAAAAD8ixeAU6nbACgAAA=="; // link.tar.gz: 심볼릭 링크 포함
            }
        }
    }
}

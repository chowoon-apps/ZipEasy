using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ZipEasy
{
    /// <summary>
    /// settings.json 읽기/쓰기. 키 이름과 형식은 0.3.0과 같습니다.
    /// 알 수 없는 키는 그대로 보존하며, 저장은 임시 파일에 쓴 뒤 교체해 중간에 끊겨도 기존 설정이 깨지지 않게 합니다.
    /// </summary>
    sealed class Prefs
    {
        readonly string path;
        Dictionary<string, object> data = new Dictionary<string, object>();

        public Prefs(string path)
        {
            this.path = path;
        }

        public void Load()
        {
            try
            {
                if (File.Exists(path))
                {
                    var loaded = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    if (loaded != null) data = loaded;
                }
            }
            catch { }
        }

        public int GetInt(string key, int def)
        {
            object o; int n;
            return data.TryGetValue(key, out o) && o != null && int.TryParse(o.ToString(), out n) ? n : def;
        }

        public bool GetBool(string key, bool def)
        {
            object o; bool b;
            return data.TryGetValue(key, out o) && o != null && bool.TryParse(o.ToString(), out b) ? b : def;
        }

        public string GetStr(string key, string def)
        {
            object o;
            return data.TryGetValue(key, out o) && o != null ? o.ToString() : def;
        }

        public IEnumerable<string> GetList(string key)
        {
            object r;
            if (data.TryGetValue(key, out r) && r is System.Collections.IEnumerable && !(r is string))
                foreach (object x in (System.Collections.IEnumerable)r)
                    if (x != null) yield return x.ToString();
        }

        public void Set(string key, object value)
        {
            data[key] = value;
        }

        public void Save()
        {
            string temp = path + ".tmp", json;
            try { json = new JavaScriptSerializer().Serialize(data); } catch { return; }
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                // 교체 저장이 막히는 환경(백신 등)에서는 0.3.0처럼 직접 저장합니다.
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                try { File.WriteAllText(path, json, new UTF8Encoding(false)); } catch { }
            }
        }
    }
}

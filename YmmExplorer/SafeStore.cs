using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace YmmExplorer;

/// <summary>
/// 設定・登録内容(JSON)の安全な読み書き。
/// ・書く時は、ほかの YMM4 などが後から書いた内容を消さないように、自分が変えた所だけを、今のファイルに重ねる
/// ・途中で失敗してもファイルが壊れないように、別名で書いてから入れ替える(1つ前の内容は .bak に残る)
/// ・壊れていたら .bak から戻す。壊れたファイルも消さずに残す
/// ・更新した時と、1日1回、自動でバックアップを取る(%AppData%\YmmExplorer_backup\auto)
/// </summary>
public static class SafeStore
{
    static readonly object gate = new();
    /// <summary>前回 読み書きした時の、自分の内容(これとの違いが「自分が変えた所」)</summary>
    static readonly Dictionary<string, string> bases = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> backedUp = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>読み込みで問題があった時の知らせ(画面に出す用)。無ければ空</summary>
    public static string LastWarning { get; private set; } = "";

    static JsonSerializerOptions Options(JsonSerializerOptions? opt) => opt ?? new JsonSerializerOptions { WriteIndented = true };

    /// <summary>読み込む。ファイルが無い時は fresh()。parse を渡すと、独自の読み方をする(古い形式など)</summary>
    public static T Load<T>(string path, Func<T> fresh, JsonSerializerOptions? options = null, Func<string, T?>? parse = null) where T : class
    {
        var opt = Options(options);
        parse ??= s => JsonSerializer.Deserialize<T>(s, opt);
        lock (gate)
        {
            AutoBackup(Path.GetDirectoryName(path)!);
            T? value = null;
            if (File.Exists(path))
            {
                var text = ReadRetry(path);
                if (text == null) Warn(path, "読み込めませんでした(使用中)。ファイルの内容はそのまま残します");
                else
                {
                    value = TryParse(text, parse);
                    if (value == null)
                    {
                        KeepBroken(path);
                        var bak = ReadRetry(path + ".bak");
                        value = bak == null ? null : TryParse(bak, parse);
                        Warn(path, value != null ? "壊れていたので、1つ前の内容から戻しました" : "壊れていて読み込めませんでした(壊れたファイルは同じ場所に残してあります)");
                    }
                }
            }
            value ??= fresh();
            bases[path] = JsonSerializer.Serialize(value, opt);
            return value;
        }
    }

    static T? TryParse<T>(string text, Func<string, T?> parse) where T : class
    {
        try { return parse(text); } catch { return null; }
    }

    /// <summary>保存する。失敗したら、少し待ってやり直す(それでもだめなら記録を残して false)</summary>
    public static bool Save<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        var opt = Options(options);
        lock (gate)
        {
            Exception? last = null;
            for (int i = 0; i < 8; i++)
            {
                if (i > 0) Thread.Sleep(30 * i);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var mine = JsonSerializer.Serialize(value, opt);
                    using (Lock(path))
                    {
                        var write = mine;
                        bool broken = false;
                        if (File.Exists(path))
                        {
                            var disk = File.ReadAllText(path);
                            bases.TryGetValue(path, out var b);
                            // 自分が前に見た内容から、ファイルが変わっていたら(ほかの YMM4 など)、自分の変更だけを重ねる
                            if (disk != b)
                            {
                                JsonNode? theirs = null;
                                try { theirs = JsonNode.Parse(disk); } catch { broken = true; }
                                if (broken) KeepBroken(path);
                                else if (theirs is JsonObject)
                                    write = Merge(b == null ? null : JsonNode.Parse(b), JsonNode.Parse(mine), theirs)!.ToJsonString(opt);
                            }
                            if (disk == write) { bases[path] = mine; return true; }
                        }
                        Write(path, write, !broken);
                    }
                    bases[path] = mine;
                    return true;
                }
                catch (Exception ex) { last = ex; }
            }
            Log(path, "保存できませんでした: " + last?.Message);
            return false;
        }
    }

    static void Write(string path, string text, bool keepBak)
    {
        var tmp = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (!File.Exists(path)) File.Move(tmp, path);
            else if (keepBak) File.Replace(tmp, path, path + ".bak", true);
            else File.Move(tmp, path, true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    // ---- 3つを見比べて重ねる(b = 前に見た内容、mine = 自分の今、theirs = ファイルの今)
    static JsonNode? Merge(JsonNode? b, JsonNode? mine, JsonNode? theirs)
    {
        if (JsonNode.DeepEquals(b, mine)) return theirs?.DeepClone();      // 自分は変えていない
        if (JsonNode.DeepEquals(b, theirs)) return mine?.DeepClone();      // 向こうは変えていない
        if (mine is JsonObject mo && theirs is JsonObject to)
        {
            var bo = b as JsonObject;
            var r = new JsonObject();
            foreach (var k in mo.Select(x => x.Key).Concat(to.Select(x => x.Key)).Distinct().ToList())
            {
                bool inB = bo != null && bo.ContainsKey(k), inM = mo.ContainsKey(k), inT = to.ContainsKey(k);
                var bv = inB ? bo![k] : null;
                if (inM && inT) r[k] = Merge(bv, mo[k], to[k]);
                else if (inM) { if (!inB || !JsonNode.DeepEquals(bv, mo[k])) r[k] = mo[k]?.DeepClone(); }   // 向こうで消えた
                else if (!inB || !JsonNode.DeepEquals(bv, to[k])) r[k] = to[k]?.DeepClone();                // 自分が消した
            }
            return r;
        }
        if (mine is JsonArray ma && theirs is JsonArray ta)
        {
            var bd = Keyed(b as JsonArray ?? new JsonArray());
            var md = Keyed(ma);
            var td = Keyed(ta);
            if (bd != null && md != null && td != null)
            {
                var r = new JsonArray();
                foreach (var (k, v) in md)
                {
                    bool inB = bd.TryGetValue(k, out var bv);
                    if (td.TryGetValue(k, out var tv)) r.Add(Merge(bv, v, tv));
                    else if (!inB || !JsonNode.DeepEquals(bv, v)) r.Add(v.DeepClone());
                }
                foreach (var (k, v) in td)
                    if (!md.ContainsKey(k) && (!bd.TryGetValue(k, out var bv) || !JsonNode.DeepEquals(bv, v))) r.Add(v.DeepClone());
                return r;
            }
        }
        return mine?.DeepClone();
    }

    /// <summary>並びの1つずつを、Id・Path・文字そのもので見分ける。見分けられない並びは null</summary>
    static Dictionary<string, JsonNode>? Keyed(JsonArray a)
    {
        var d = new Dictionary<string, JsonNode>();
        foreach (var n in a)
        {
            string? k = n switch
            {
                JsonObject o => Str(o["Id"]) ?? Str(o["Path"]),
                JsonValue v => Str(v),
                _ => null,
            };
            if (string.IsNullOrEmpty(k) || !d.TryAdd(k, n!)) return null;
        }
        return d;
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // ---- ほかの YMM4 と同時に書かないための鍵
    sealed class Held : IDisposable
    {
        readonly Mutex m;
        public Held(string name)
        {
            m = new Mutex(false, name);
            bool own;
            try { own = m.WaitOne(3000); } catch (AbandonedMutexException) { own = true; }
            if (!own) { m.Dispose(); throw new IOException("ほかの YMM4 が保存中です"); }
        }
        public void Dispose()
        {
            try { m.ReleaseMutex(); } catch { }
            m.Dispose();
        }
    }

    static IDisposable Lock(string path)
    {
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..24];
        return new Held("YmmExplorerStore_" + id);
    }

    static string? ReadRetry(string path)
    {
        for (int i = 0; i < 8; i++)
        {
            try { return File.ReadAllText(path); }
            catch (FileNotFoundException) { return null; }
            catch { Thread.Sleep(30 * (i + 1)); }
        }
        return null;
    }

    static void KeepBroken(string path)
    {
        try { File.Copy(path, path + ".broken_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), true); } catch { }
    }

    static void Warn(string path, string msg)
    {
        LastWarning = $"⚠ {Path.GetFileName(path)}: {msg}";
        Log(path, msg);
    }

    static void Log(string path, string msg)
    {
        try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(path)!, "save-error.log"), $"{DateTime.Now:yyyy/MM/dd HH:mm:ss} {Path.GetFileName(path)}: {msg}{Environment.NewLine}"); } catch { }
    }

    // ---- 自動バックアップ
    static void AutoBackup(string dir)
    {
        if (!backedUp.Add(dir) || !Directory.Exists(dir)) return;
        try
        {
            var files = Directory.GetFiles(dir, "*.json");
            if (files.Length == 0) return;
            var root = AutoRoot(dir);
            var ver = typeof(SafeStore).Assembly.GetName().Version?.ToString(3) ?? "";
            CopyAll(files, root, "update_" + ver);
            CopyAll(files, root, "day_" + DateTime.Now.ToString("yyyyMMdd"));
            Trim(root, "update_*", 5);
            Trim(root, "day_*", 7);
        }
        catch { }
    }

    /// <summary>自動バックアップの場所(データのフォルダーのとなり)</summary>
    public static string AutoRoot(string dir) => Path.Combine(dir.TrimEnd(Path.DirectorySeparatorChar, '/') + "_backup", "auto");

    static void CopyAll(string[] files, string root, string name)
    {
        var to = Path.Combine(root, name);
        if (Directory.Exists(to)) return;
        var tmp = Path.Combine(root, "tmp_" + Environment.ProcessId + "_" + name);
        Directory.CreateDirectory(tmp);
        foreach (var f in files) try { File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)), true); } catch { }
        try { Directory.Move(tmp, to); } catch { Directory.Delete(tmp, true); }
    }

    static void Trim(string root, string pattern, int keep)
    {
        foreach (var d in new DirectoryInfo(root).GetDirectories(pattern).OrderByDescending(x => x.CreationTimeUtc).Skip(keep))
            try { d.Delete(true); } catch { }
    }
}

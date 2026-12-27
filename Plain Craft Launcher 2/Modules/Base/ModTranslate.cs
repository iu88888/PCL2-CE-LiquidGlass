using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCL;

/// <summary>
///     一条待/已翻译的模组文本。
/// </summary>
public class TranslationEntry
{
    public string ModFile = "";
    public string Namespace = "";
    public string Key = "";
    public string Original = "";
    public string Translated = "";
    public string Source = "";
}

/// <summary>
///     模组自动汉化核心逻辑：扫描缺失中文的模组文本、用本地汉化资源包与在线翻译补齐、导出并启用汉化资源包。
/// </summary>
public static class ModTranslate
{
    private static readonly HttpClient Http = CreateHttpClient(20);
    private static readonly HttpClient HttpGoogle = CreateHttpClient(8);
    private static readonly HttpClient HttpMyMemory = CreateHttpClient(12);
    private static readonly SemaphoreSlim MyMemorySem = new(3);
    private static readonly object CacheLock = new();
    private static Dictionary<string, string>? _cache;

    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public static string WorkFolder => Path.Combine(ModBase.exePath, "PCL", "ModTranslate");
    private static string CacheFile => Path.Combine(WorkFolder, "cache.json");

    private static HttpClient CreateHttpClient(int timeoutSeconds)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        return client;
    }

    #region 实例与扫描

    /// <summary>
    ///     获取启动器管理的 Minecraft 版本目录。
    /// </summary>
    public static string GetVersionsPath()
    {
        try
        {
            var mcFolder = ModFolder.mcFolderSelected;
            if (!string.IsNullOrEmpty(mcFolder))
                return Path.Combine(mcFolder, "versions");
            var fallback = Path.Combine(ModBase.exePath, ".minecraft", "versions");
            return fallback;
        }
        catch
        {
            return Path.Combine(ModBase.exePath, ".minecraft", "versions");
        }
    }

    /// <summary>
    ///     列出所有包含 mods 目录的实例。
    /// </summary>
    public static List<(string Name, string Dir)> ListInstances()
    {
        var list = new List<(string Name, string Dir)>();
        try
        {
            var versionsPath = GetVersionsPath();
            if (!Directory.Exists(versionsPath))
                return list;
            foreach (var dir in Directory.GetDirectories(versionsPath))
            {
                var mods = Path.Combine(dir, "mods");
                if (Directory.Exists(mods))
                    list.Add((Path.GetFileName(dir), dir));
            }
            // 版本隔离关闭时，mods 可能在 .minecraft 根目录
            var rootMods = Path.Combine(Path.GetDirectoryName(versionsPath) ?? "", "mods");
            if (list.Count == 0 && Directory.Exists(rootMods))
                list.Add(("(未开启版本隔离)", Path.GetDirectoryName(versionsPath) ?? ""));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "列出实例失败");
        }

        return list;
    }

    /// <summary>
    ///     扫描实例 mods 目录，收集所有缺少 zh_cn 翻译的文本条目。
    /// </summary>
    public static (List<TranslationEntry> Entries, Dictionary<string, int> ModMissing, int ModCount) Scan(string instanceDir)
    {
        var entries = new List<TranslationEntry>();
        var modMissing = new Dictionary<string, int>();
        var modsDir = Path.Combine(instanceDir, "mods");
        if (!Directory.Exists(modsDir))
            return (entries, modMissing, 0);

        var jars = Directory.GetFiles(modsDir, "*.jar").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var jar in jars)
        {
            var fileName = Path.GetFileName(jar);
            try
            {
                using var zip = ZipFile.OpenRead(jar);
                // namespace -> zh_cn 字典
                var zhByNs = new Dictionary<string, Dictionary<string, string>>();
                var langEntries = zip.Entries.Where(e =>
                    e.FullName.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) &&
                    e.FullName.EndsWith("/lang/en_us.json", StringComparison.OrdinalIgnoreCase)).ToList();
                if (langEntries.Count == 0)
                    continue;

                foreach (var langEntry in langEntries)
                {
                    var parts = langEntry.FullName.Split('/');
                    if (parts.Length < 4)
                        continue;
                    var ns = parts[1];
                    var zhName = langEntry.FullName[..^"en_us.json".Length] + "zh_cn.json";
                    if (!zhByNs.TryGetValue(ns, out var zhDict))
                    {
                        zhDict = new Dictionary<string, string>(StringComparer.Ordinal);
                        zhByNs[ns] = zhDict;
                        var zhEntry = zip.GetEntry(zhName);
                        if (zhEntry is not null)
                        {
                            try
                            {
                                using var s = zhEntry.Open();
                                using var doc = JsonDocument.Parse(s);
                                foreach (var prop in doc.RootElement.EnumerateObject())
                                    if (prop.Value.ValueKind == JsonValueKind.String)
                                        zhDict[prop.Name] = prop.Value.GetString() ?? "";
                            }
                            catch
                            {
                                // 忽略损坏的 zh_cn.json
                            }
                        }
                    }

                    try
                    {
                        using var s = langEntry.Open();
                        using var doc = JsonDocument.Parse(s);
                        var count = 0;
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (prop.Value.ValueKind != JsonValueKind.String)
                                continue;
                            if (zhDict.ContainsKey(prop.Name))
                                continue;
                            var original = prop.Value.GetString() ?? "";
                            if (string.IsNullOrWhiteSpace(original))
                                continue;
                            entries.Add(new TranslationEntry
                            {
                                ModFile = fileName,
                                Namespace = ns,
                                Key = prop.Name,
                                Original = original
                            });
                            count++;
                        }

                        if (count > 0)
                            modMissing[fileName] = modMissing.TryGetValue(fileName, out var old) ? old + count : count;
                    }
                    catch
                    {
                        // 忽略无法解析的 en_us.json
                    }
                }
            }
            catch
            {
                // 忽略损坏的 jar
            }
        }

        ModBase.Log($"[ModTranslate] 扫描完成：{jars.Count} 个模组，{modMissing.Count} 个缺少中文，共 {entries.Count} 条文本");
        return (entries, modMissing, jars.Count);
    }

    #endregion

    #region 本地汉化资源包

    /// <summary>
    ///     读取实例 resourcepacks 下现有汉化资源包（如 CFPA 汉化包）的翻译，补齐对应条目。
    /// </summary>
    public static int ApplyLocalPacks(List<TranslationEntry> entries, string instanceDir)
    {
        var pool = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var rpDir = Path.Combine(instanceDir, "resourcepacks");
        if (Directory.Exists(rpDir))
        {
            foreach (var zipPath in Directory.GetFiles(rpDir, "*.zip"))
            {
                try
                {
                    using var zip = ZipFile.OpenRead(zipPath);
                    foreach (var e in zip.Entries)
                    {
                        if (!e.FullName.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                            !e.FullName.EndsWith("/lang/zh_cn.json", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var parts = e.FullName.Split('/');
                        if (parts.Length < 4)
                            continue;
                        var ns = parts[1];
                        if (!pool.TryGetValue(ns, out var dict))
                        {
                            dict = new Dictionary<string, string>(StringComparer.Ordinal);
                            pool[ns] = dict;
                        }

                        try
                        {
                            using var s = e.Open();
                            using var doc = JsonDocument.Parse(s);
                            foreach (var prop in doc.RootElement.EnumerateObject())
                                if (prop.Value.ValueKind == JsonValueKind.String)
                                    dict[prop.Name] = prop.Value.GetString() ?? "";
                        }
                        catch
                        {
                            // 忽略损坏的汉化包内容
                        }
                    }
                }
                catch
                {
                    // 忽略损坏的资源包
                }
            }
        }

        var count = 0;
        foreach (var entry in entries)
        {
            if (!string.IsNullOrEmpty(entry.Translated))
                continue;
            if (pool.TryGetValue(entry.Namespace, out var dict) && dict.TryGetValue(entry.Key, out var zh) &&
                !string.IsNullOrWhiteSpace(zh))
            {
                entry.Translated = zh;
                entry.Source = "本地汉化包";
                count++;
            }
        }

        return count;
    }

    #endregion

    #region 在线翻译

    private static Dictionary<string, string> LoadCache()
    {
        lock (CacheLock)
        {
            if (_cache is not null)
                return _cache;
            try
            {
                if (File.Exists(CacheFile))
                {
                    var json = File.ReadAllText(CacheFile, Encoding.UTF8);
                    _cache = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
                    return _cache;
                }
            }
            catch
            {
                // 缓存损坏时重建
            }

            _cache = new Dictionary<string, string>();
            return _cache;
        }
    }

    public static void SaveCache()
    {
        lock (CacheLock)
        {
            try
            {
                Directory.CreateDirectory(WorkFolder);
                if (_cache is not null)
                    File.WriteAllText(CacheFile, JsonSerializer.Serialize(_cache, JsonOpt), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[ModTranslate] 保存翻译缓存失败");
            }
        }
    }

    /// <summary>
    ///     用缓存与在线机器翻译补齐剩余条目。
    /// </summary>
    /// <param name="entries">待翻译条目</param>
    /// <param name="progress">进度回调 (已处理, 总数, 信息)</param>
    public static async Task<(int Translated, int Failed)> TranslateOnlineAsync(
        List<TranslationEntry> entries, Action<int, int, string>? progress = null)
    {
        var cache = LoadCache();
        var pending = entries.Where(e => string.IsNullOrEmpty(e.Translated)).ToList();
        // 先查缓存
        var need = new List<TranslationEntry>();
        foreach (var e in pending)
        {
            if (cache.TryGetValue(e.Original, out var cached) && !string.IsNullOrWhiteSpace(cached))
            {
                e.Translated = cached;
                e.Source = "缓存";
            }
            else
            {
                need.Add(e);
            }
        }

        progress?.Invoke(0, need.Count, $"缓存命中 {pending.Count - need.Count} 条，待在线翻译 {need.Count} 条");
        if (need.Count == 0)
            return (0, 0);

        // 去重后按原文分组
        var groups = need.GroupBy(e => e.Original).Select(g => g.Key).ToList();
        var translatedMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var done = 0;
        var failed = 0;

        // Google 批量接口（dict-chrome-ex），每批控制 URL 长度
        for (var i = 0; i < groups.Count;)
        {
            var batch = new List<string>();
            var len = 0;
            while (i < groups.Count && batch.Count < 24 && len < 2500)
            {
                var text = groups[i];
                if (batch.Count > 0 && len + text.Length > 2500)
                    break;
                batch.Add(text);
                len += text.Length;
                i++;
            }

            Dictionary<string, string>? res = null;
            try
            {
                res = await GoogleTranslateBatchAsync(batch).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[ModTranslate] Google 批量翻译失败，稍后重试");
            }

            if (res is null)
            {
                // Google 失败：并行用 MyMemory 逐条兜底（限制并发 3，避免被限速）
                var fallback = await Task.WhenAll(batch.Select(async text =>
                {
                    await MyMemorySem.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        return (Text: text, Zh: await MyMemoryTranslateAsync(text).ConfigureAwait(false));
                    }
                    finally
                    {
                        MyMemorySem.Release();
                    }
                })).ConfigureAwait(false);
                foreach (var (text, zh) in fallback)
                {
                    if (!string.IsNullOrWhiteSpace(zh))
                        translatedMap[text] = zh!;
                    else
                        failed++;
                    done++;
                }
            }
            else
            {
                foreach (var text in batch)
                    if (res.TryGetValue(text, out var zh) && !string.IsNullOrWhiteSpace(zh))
                        translatedMap[text] = zh;
                    else
                        failed++;
                done += batch.Count;
            }

            // 每批完成后立即落盘缓存，中途关闭也不丢进度
            lock (CacheLock)
            {
                foreach (var kv in translatedMap)
                    cache[kv.Key] = kv.Value;
            }

            SaveCache();
            progress?.Invoke(done, groups.Count, $"在线翻译中 {done}/{groups.Count}");
            await Task.Delay(150).ConfigureAwait(false);
        }

        // 写回条目与缓存
        var applied = 0;
        foreach (var e in need)
        {
            if (!string.IsNullOrEmpty(e.Translated))
                continue;
            if (translatedMap.TryGetValue(e.Original, out var zh))
            {
                e.Translated = zh;
                e.Source = "在线翻译";
                applied++;
            }
        }

        lock (CacheLock)
        {
            foreach (var kv in translatedMap)
                cache[kv.Key] = kv.Value;
        }

        SaveCache();
        ModBase.Log($"[ModTranslate] 在线翻译完成：成功 {translatedMap.Count} 条原文，失败 {failed} 条");
        return (applied, failed);
    }

    private static async Task<Dictionary<string, string>?> GoogleTranslateBatchAsync(List<string> texts)
    {
        var query = string.Join("&", texts.Select(t => "q=" + Uri.EscapeDataString(t)));
        var url = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=en&tl=zh-CN&" + query;
        using var resp = await HttpGoogle.GetAsync(url).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return null;
        var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        body = body.Trim();
        if (body.Length == 0)
            return null;
        using var doc = JsonDocument.Parse(body);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            if (root.GetArrayLength() == texts.Count)
            {
                for (var i = 0; i < texts.Count; i++)
                {
                    var el = root[i];
                    var zh = ElementToString(el);
                    if (!string.IsNullOrEmpty(zh))
                        result[texts[i]] = zh;
                }
            }
            else if (texts.Count == 1)
            {
                var zh = ElementToString(root);
                if (!string.IsNullOrEmpty(zh))
                    result[texts[0]] = zh;
            }
        }
        else if (root.ValueKind == JsonValueKind.String && texts.Count == 1)
        {
            result[texts[0]] = root.GetString() ?? "";
        }

        return result;
    }

    private static string? ElementToString(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                return el.GetString();
            case JsonValueKind.Array:
                var parts = new StringBuilder();
                foreach (var item in el.EnumerateArray())
                {
                    var s = ElementToString(item);
                    if (!string.IsNullOrEmpty(s))
                        parts.Append(s);
                }

                return parts.ToString();
            default:
                return null;
        }
    }

    private static async Task<string?> MyMemoryTranslateAsync(string text)
    {
        try
        {
            // MyMemory 单次上限约 500 字节
            var q = text.Length > 450 ? text[..450] : text;
            var url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(q) + "&langpair=en|zh-CN";
            using var resp = await HttpMyMemory.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("responseData", out var data) &&
                data.TryGetProperty("translatedText", out var t))
                return t.GetString();
        }
        catch
        {
            // 忽略单条失败
        }

        return null;
    }

    #endregion

    #region 导出汉化资源包

    /// <summary>
    ///     导出汉化资源包到实例 resourcepacks 目录，并可选地写入 options.txt 自动启用。
    /// </summary>
    /// <returns>结果消息</returns>
    public static string Export(List<TranslationEntry> entries, string instanceDir, string instanceName, bool enableInOptions)
    {
        var translated = entries.Where(e => !string.IsNullOrEmpty(e.Translated)).ToList();
        if (translated.Count == 0)
            return "";

        var rpDir = Path.Combine(instanceDir, "resourcepacks");
        Directory.CreateDirectory(rpDir);
        var safeName = string.Concat(instanceName.Split(Path.GetInvalidFileNameChars()));
        var zipName = $"PCL自动汉化-{safeName}.zip";
        var zipPath = Path.Combine(rpDir, zipName);

        // 根据模组命名空间汇总
        var byNs = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var e in translated)
        {
            if (!byNs.TryGetValue(e.Namespace, out var dict))
            {
                dict = new Dictionary<string, string>(StringComparer.Ordinal);
                byNs[e.Namespace] = dict;
            }

            dict[e.Key] = e.Translated;
        }

        var packFormat = DetectPackFormat(instanceDir, instanceName);
        var mcmeta = new Dictionary<string, object>
        {
            ["pack"] = new Dictionary<string, object>
            {
                ["pack_format"] = packFormat,
                ["description"] = $"PCL CE 自动汉化 - {instanceName}",
                ["supported_formats"] = new Dictionary<string, object>
                {
                    ["min_inclusive"] = 1,
                    ["max_inclusive"] = 999
                }
            }
        };

        if (File.Exists(zipPath))
            File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            WriteEntry(zip, "pack.mcmeta", JsonSerializer.Serialize(mcmeta, JsonOpt));
            foreach (var (ns, dict) in byNs)
            {
                var json = JsonSerializer.Serialize(dict, JsonOpt);
                WriteEntry(zip, $"assets/{ns}/lang/zh_cn.json", json);
            }
        }

        var msg = $"已导出汉化资源包：resourcepacks\\{zipName}（{translated.Count} 条，{byNs.Count} 个命名空间）";
        if (enableInOptions)
        {
            var optMsg = EnableInOptions(instanceDir, zipName);
            if (!string.IsNullOrEmpty(optMsg))
                msg += "\n" + optMsg;
        }

        return msg;
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = new UTF8Encoding(false).GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    ///     从实例的 version.json 读取资源包格式版本（pack_format）。
    /// </summary>
    private static int DetectPackFormat(string instanceDir, string instanceName)
    {
        try
        {
            var jarPath = Path.Combine(instanceDir, instanceName + ".jar");
            if (File.Exists(jarPath))
            {
                using var zip = ZipFile.OpenRead(jarPath);
                var vj = zip.GetEntry("version.json");
                if (vj is not null)
                {
                    using var s = vj.Open();
                    using var doc = JsonDocument.Parse(s);
                    if (doc.RootElement.TryGetProperty("pack_version", out var pv) &&
                        pv.TryGetProperty("resource", out var res) && res.TryGetInt32(out var fmt))
                        return fmt;
                }
            }
        }
        catch
        {
            // 忽略读取失败
        }

        // 从版本名推断
        var m = Regex.Match(instanceName + " " + Path.GetFileName(instanceDir), @"1\.(\d+)(?:\.(\d+))?");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var minor))
        {
            var patch = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            return minor switch
            {
                16 => patch >= 2 ? 8 : 7,
                17 => 8,
                18 => 8,
                19 => patch switch { <= 1 => 9, 2 => 9, 3 => 12, _ => 13 },
                20 => patch == 0 ? 15 : 15,
                21 => patch switch { 0 or 1 => 34, 2 or 3 => 42, 4 => 46, 5 => 55, _ => 64 },
                _ => 15
            };
        }

        return 15;
    }

    private static string EnableInOptions(string instanceDir, string zipName)
    {
        try
        {
            var optPath = Path.Combine(instanceDir, "options.txt");
            if (!File.Exists(optPath))
                return "未找到 options.txt：启动一次游戏后再导出即可自动启用，或在游戏内 选项 → 资源包 手动启用。";
            var lines = File.ReadAllLines(optPath, Encoding.UTF8).ToList();
            var packId = "file/" + zipName;
            var changed = false;
            var found = false;
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].StartsWith("resourcePacks:", StringComparison.Ordinal))
                {
                    found = true;
                    var value = lines[i]["resourcePacks:".Length..];
                    List<string> packs;
                    try
                    {
                        packs = JsonSerializer.Deserialize<List<string>>(value) ?? new List<string>();
                    }
                    catch
                    {
                        packs = new List<string>();
                    }

                    if (!packs.Contains(packId))
                    {
                        packs.Insert(Math.Min(1, packs.Count), packId);
                        lines[i] = "resourcePacks:" + JsonSerializer.Serialize(packs, JsonOpt).Replace("\r", "").Replace("\n", "");
                        changed = true;
                    }

                    break;
                }
            }

            if (!found)
                return "options.txt 中没有 resourcePacks 配置：请在游戏内 选项 → 资源包 手动启用。";

            if (!changed)
                return "options.txt 已包含该汉化包，无需重复写入。";

            var bak = optPath + ".pcl-bak";
            if (!File.Exists(bak))
                File.Copy(optPath, bak);
            File.WriteAllLines(optPath, lines, new UTF8Encoding(false));
            return "已写入 options.txt 并备份为 options.txt.pcl-bak，重启游戏后自动启用汉化。";
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[ModTranslate] 写入 options.txt 失败");
            return "写入 options.txt 失败（可手动在游戏内启用资源包）：" + ex.Message;
        }
    }

    #endregion
}
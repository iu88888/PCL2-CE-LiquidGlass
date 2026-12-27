using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PCL;

/// <summary>
///     PCL CE 插件接口。插件 DLL 需实现此接口并提供无参构造函数，放入 PCL\Plugins 目录即可被加载。
/// </summary>
public interface IPclPlugin
{
    /// <summary>插件显示名称。</summary>
    string Name { get; }

    /// <summary>插件版本号。</summary>
    string Version { get; }

    /// <summary>插件作者。</summary>
    string Author { get; }

    /// <summary>插件描述。</summary>
    string Description { get; }

    /// <summary>插件被启用时调用（启动器启动完成后触发）。</summary>
    void OnLoad();

    /// <summary>插件被禁用或重新加载时调用。</summary>
    void OnUnload();
}

/// <summary>
///     已发现插件的信息。
/// </summary>
public class PluginInfo
{
    public string FileName = "";
    public string FilePath = "";
    public string Name = "";
    public string Version = "";
    public string Author = "";
    public string Description = "";
    public bool Enabled;
    public bool Loaded;
    public string Error = "";
    public IPclPlugin? Instance;
    internal PluginLoadContext? Context;
}

/// <summary>
///     插件加载上下文：隔离插件依赖，同时把 PCL 主程序集交还给默认上下文以保证接口类型一致。
/// </summary>
internal class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _pluginDir;

    public PluginLoadContext(string pluginPath, string pluginDir) : base("PCLPlugin:" + Path.GetFileName(pluginPath), true)
    {
        _resolver = new AssemblyDependencyResolver(pluginPath);
        _pluginDir = pluginDir;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // PCL 主程序集及系统程序集使用默认上下文
        var mainName = typeof(ModPlugin).Assembly.GetName().Name;
        if (string.Equals(assemblyName.Name, mainName, StringComparison.OrdinalIgnoreCase))
            return null;
        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path is not null && File.Exists(path))
            return LoadFromAssemblyPath(path);
        var local = Path.Combine(_pluginDir, assemblyName.Name + ".dll");
        return File.Exists(local) ? LoadFromAssemblyPath(local) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is not null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}

/// <summary>
///     插件管理器：加载 PCL\Plugins 下的插件 DLL，支持启用/禁用、导入、重载。
/// </summary>
public static class ModPlugin
{
    public static readonly List<PluginInfo> Plugins = new();
    private static readonly object SyncLock = new();

    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public static string PluginFolder => Path.Combine(ModBase.exePath, "PCL", "Plugins");
    private static string ConfigFile => Path.Combine(PluginFolder, "plugins.json");

    #region 配置读写

    private static HashSet<string> ReadEnabledSet()
    {
        try
        {
            if (File.Exists(ConfigFile))
            {
                var json = File.ReadAllText(ConfigFile, Encoding.UTF8);
                var data = JsonSerializer.Deserialize<Dictionary<string, bool>>(json);
                if (data is not null)
                    return new HashSet<string>(data.Where(kv => kv.Value).Select(kv => kv.Key),
                        StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // 忽略损坏配置
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static void WriteEnabledSet()
    {
        try
        {
            Directory.CreateDirectory(PluginFolder);
            var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in Plugins)
                if (!string.IsNullOrEmpty(plugin.FileName))
                    dict[plugin.FileName] = plugin.Enabled;
            File.WriteAllText(ConfigFile, JsonSerializer.Serialize(dict, JsonOpt), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Plugin] 保存插件配置失败");
        }
    }

    #endregion

    #region 加载与卸载

    /// <summary>
    ///     加载 PCL\Plugins 目录下的全部插件。首次使用时默认启用新插件。
    /// </summary>
    public static void LoadAll()
    {
        lock (SyncLock)
        {
            try
            {
                Directory.CreateDirectory(PluginFolder);
                var configExists = File.Exists(ConfigFile);
                var enabledSet = ReadEnabledSet();
                foreach (var dll in Directory.GetFiles(PluginFolder, "*.dll"))
                {
                    var fileName = Path.GetFileName(dll);
                    // 首次发现（配置中不存在）的插件默认启用；配置里明确禁用的保持禁用
                    var isNew = !configExists || !ReadAllKeys().Contains(fileName);
                    var enabled = isNew || enabledSet.Contains(fileName);
                    var info = Discover(dll, fileName, enabled);
                    Plugins.Add(info);
                }

                WriteEnabledSet();
                foreach (var p in Plugins)
                    if (p.Enabled)
                        LoadPlugin(p);
                ModBase.Log($"[Plugin] 插件加载完成：共 {Plugins.Count} 个，已启用 {Plugins.Count(p => p.Loaded)} 个");
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Plugin] 加载插件失败");
            }
        }
    }

    private static HashSet<string> ReadAllKeys()
    {
        try
        {
            if (File.Exists(ConfigFile))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(ConfigFile, Encoding.UTF8));
                if (data is not null)
                    return new HashSet<string>(data.Keys, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // 忽略
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     卸载已加载的全部插件并重新扫描目录。
    /// </summary>
    public static void ReloadAll()
    {
        lock (SyncLock)
        {
            foreach (var p in Plugins)
                UnloadPlugin(p);
            Plugins.Clear();
            LoadAll();
        }
    }

    private static PluginInfo Discover(string dllPath, string fileName, bool enabled)
    {
        var info = new PluginInfo
        {
            FileName = fileName,
            FilePath = dllPath,
            Name = Path.GetFileNameWithoutExtension(fileName),
            Enabled = enabled
        };
        try
        {
            var ctx = new PluginLoadContext(dllPath, PluginFolder);
            var asm = ctx.LoadFromAssemblyPath(dllPath);
            var type = asm.GetTypes().FirstOrDefault(t =>
                !t.IsAbstract && typeof(IPclPlugin).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
            if (type is null)
            {
                info.Error = "未找到实现 IPclPlugin 接口的公共类";
                ctx.Unload();
                return info;
            }

            var instance = (IPclPlugin?)Activator.CreateInstance(type);
            if (instance is null)
            {
                info.Error = "插件实例创建失败";
                ctx.Unload();
                return info;
            }

            info.Instance = instance;
            info.Context = ctx;
            info.Name = SafeGet(() => instance.Name, info.Name);
            info.Version = SafeGet(() => instance.Version, "1.0.0");
            info.Author = SafeGet(() => instance.Author, "未知");
            info.Description = SafeGet(() => instance.Description, "");
        }
        catch (Exception ex)
        {
            info.Error = "加载失败：" + ex.Message;
            ModBase.Log(ex, $"[Plugin] 解析插件 {fileName} 失败");
        }

        return info;
    }

    private static string SafeGet(Func<string> getter, string fallback)
    {
        try
        {
            var v = getter();
            return string.IsNullOrWhiteSpace(v) ? fallback : v;
        }
        catch
        {
            return fallback;
        }
    }

    private static void LoadPlugin(PluginInfo p)
    {
        if (p.Instance is null || p.Loaded)
            return;
        try
        {
            p.Instance.OnLoad();
            p.Loaded = true;
            p.Error = "";
            ModBase.Log($"[Plugin] 已加载插件：{p.Name} {p.Version}");
        }
        catch (Exception ex)
        {
            p.Loaded = false;
            p.Error = "OnLoad 异常：" + ex.Message;
            ModBase.Log(ex, $"[Plugin] 加载插件 {p.Name} 时出错");
        }
    }

    private static void UnloadPlugin(PluginInfo p)
    {
        try
        {
            if (p.Loaded && p.Instance is not null)
                p.Instance.OnUnload();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Plugin] 卸载插件 {p.Name} 时出错");
        }

        p.Loaded = false;
        p.Instance = null;
        try
        {
            p.Context?.Unload();
        }
        catch
        {
            // 忽略卸载异常
        }

        p.Context = null;
    }

    /// <summary>
    ///     启用/禁用插件并立即生效。
    /// </summary>
    public static void SetEnabled(PluginInfo plugin, bool enabled)
    {
        lock (SyncLock)
        {
            if (enabled)
            {
                if (plugin.Instance is null && !string.IsNullOrEmpty(plugin.FilePath))
                {
                    // 被禁用时已卸载上下文，重新发现
                    var fresh = Discover(plugin.FilePath, plugin.FileName, true);
                    plugin.Name = fresh.Name;
                    plugin.Version = fresh.Version;
                    plugin.Author = fresh.Author;
                    plugin.Description = fresh.Description;
                    plugin.Instance = fresh.Instance;
                    plugin.Context = fresh.Context;
                    plugin.Error = fresh.Error;
                }

                plugin.Enabled = true;
                LoadPlugin(plugin);
            }
            else
            {
                plugin.Enabled = false;
                UnloadPlugin(plugin);
            }

            WriteEnabledSet();
        }
    }

    /// <summary>
    ///     导入插件：复制 DLL 到插件目录并立即加载。
    /// </summary>
    /// <returns>导入的插件；失败返回 null</returns>
    public static PluginInfo? Import(string dllPath)
    {
        lock (SyncLock)
        {
            try
            {
                if (!File.Exists(dllPath) || !dllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    return null;
                Directory.CreateDirectory(PluginFolder);
                var fileName = Path.GetFileName(dllPath);
                var target = Path.Combine(PluginFolder, fileName);
                if (!string.Equals(Path.GetFullPath(dllPath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                {
                    // 覆盖同名插件前先卸载旧实例
                    var old = Plugins.FirstOrDefault(p =>
                        string.Equals(p.FileName, fileName, StringComparison.OrdinalIgnoreCase));
                    if (old is not null)
                    {
                        UnloadPlugin(old);
                        Plugins.Remove(old);
                    }

                    File.Copy(dllPath, target, true);
                }

                var info = Discover(target, fileName, true);
                Plugins.Add(info);
                WriteEnabledSet();
                if (info.Instance is not null)
                    LoadPlugin(info);
                return info;
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Plugin] 导入插件失败");
                return null;
            }
        }
    }

    #endregion
}
using PCL;

namespace PCL.Plugin.Sample;

/// <summary>
///     示例插件：演示 PCL CE 插件系统的最小实现。
///     把编译出的 PCL.Plugin.Sample.dll 放进 PCL\Plugins 即可被加载。
/// </summary>
public class SamplePlugin : IPclPlugin
{
    public string Name => "示例插件";

    public string Version => "1.0.0";

    public string Author => "PCL CE 自定义版";

    public string Description => "演示插件系统：启用时弹出提示并写入日志，禁用时输出卸载日志";

    public void OnLoad()
    {
        ModBase.Log("[示例插件] 已加载，插件系统工作正常");
        HintService.Hint("示例插件已加载，插件系统工作正常", HintType.Success);
    }

    public void OnUnload()
    {
        ModBase.Log("[示例插件] 已卸载");
    }
}
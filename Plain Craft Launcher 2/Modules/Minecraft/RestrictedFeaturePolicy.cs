using PCL.Core.App.Region;
using PCL.Core.App.Localization;
using PCL.Core.UI;

namespace PCL;

internal static class RestrictedFeaturePolicy
{
    internal static RegionAssessment Assess() => RegionPolicy.Evaluate(RegionPolicy.ReadWindowsSignals());

    // 已解除地区限制：Minecraft 下载、补全、安装、修复、整合包与加载器安装等全部放行
    internal static bool IsRestricted => false;

    internal static bool Check(string feature, bool showHint = true)
    {
        return true;
    }

    internal static void ThrowIfRestricted(string feature)
    {
        if (Check(feature, false)) return;
        throw new ModBase.CancelledException();
    }
}

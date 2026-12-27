using System.Windows;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.UI;
using PCL.Core.Utils;
using PCL.Core.Utils.Exts;

namespace PCL;

public partial class PagePluginManage
{
    public PagePluginManage()
    {
        InitializeComponent();
        Loaded += PagePluginManage_Loaded;
    }

    private void PagePluginManage_Loaded(object sender, RoutedEventArgs e)
    {
        PanBack?.ScrollToHome();
        RefreshList();
    }

    private void RefreshList()
    {
        PanList.Children.Clear();
        if (ModPlugin.Plugins.Count == 0)
        {
            PanList.Children.Add(new MyListItem
            {
                Title = "还没有安装任何插件",
                Info = "把插件 DLL 放进 " + ModPlugin.PluginFolder + " 或点击上方「导入插件」"
            });
            LabStatus.Text = "插件目录：" + ModPlugin.PluginFolder;
            return;
        }

        foreach (var plugin in ModPlugin.Plugins)
        {
            var state = plugin.Error.Length > 0 && !plugin.Loaded
                ? "加载失败：" + plugin.Error
                : plugin.Enabled
                    ? (plugin.Loaded ? "已启用" : "已启用（未加载）")
                    : "已禁用";
            var info = $"{plugin.Author} · {plugin.Version} · {plugin.Description}";
            var item = new MyListItem
            {
                Title = plugin.Name,
                Info = info,
                Tag = plugin,
                Type = MyListItem.CheckType.Clickable
            };
            item.Click += PluginItem_Click;
            PanList.Children.Add(item);

            PanList.Children.Add(new MyListItem
            {
                Title = "   状态：" + state,
                Info = "   文件：" + plugin.FileName + " · 点击上方条目切换启用/禁用"
            });
        }

        LabStatus.Text = $"共 {ModPlugin.Plugins.Count} 个插件，已启用 {ModPlugin.Plugins.Count(p => p.Enabled)} 个（点击插件条目可切换启用/禁用）。插件目录：{ModPlugin.PluginFolder}";
    }

    private void PluginItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not MyListItem { Tag: PluginInfo plugin })
            return;
        ModPlugin.SetEnabled(plugin, !plugin.Enabled);
        HintService.Hint($"{plugin.Name} 已{(plugin.Enabled ? "启用" : "禁用")}", HintType.Success);
        RefreshList();
    }

    private void BtnImport_Click(object sender, MouseButtonEventArgs e)
    {
        var file = SystemDialogs.SelectFile("DLL 插件文件|*.dll", "选择要导入的 PCL 插件 DLL");
        if (string.IsNullOrEmpty(file))
            return;
        var info = ModPlugin.Import(file);
        if (info is null)
        {
            LabStatus.Text = "导入失败：无法读取该 DLL。";
            HintService.Hint("插件导入失败", HintType.Error);
        }
        else
        {
            LabStatus.Text = info.Instance is not null
                ? $"已导入并加载插件：{info.Name} {info.Version}"
                : $"已复制到插件目录，但加载失败：{info.Error}";
            HintService.Hint($"已导入插件：{info.Name}", info.Instance is not null ? HintType.Success : HintType.Warning);
        }

        RefreshList();
    }

    private void BtnOpenDir_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ModPlugin.PluginFolder);
            Basics.OpenPath(ModPlugin.PluginFolder);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Plugin] 打开插件目录失败");
        }
    }

    private void BtnReload_Click(object sender, MouseButtonEventArgs e)
    {
        ModPlugin.ReloadAll();
        RefreshList();
        HintService.Hint("插件已重新加载", HintType.Success);
    }
}
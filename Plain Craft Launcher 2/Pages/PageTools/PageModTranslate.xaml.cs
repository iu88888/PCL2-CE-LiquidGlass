using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PCL;

public partial class PageModTranslate
{
    private readonly List<(string Name, string Dir)> _instances = new();
    private readonly List<TranslationEntry> _entries = new();
    private Dictionary<string, int> _modMissing = new();
    private bool _busy;
    private bool _refreshingCombo;

    public PageModTranslate()
    {
        InitializeComponent();
        Loaded += PageModTranslate_Loaded;
    }

    private (string Name, string Dir)? SelectedInstance
    {
        get
        {
            var idx = ComboInstance.SelectedIndex;
            return idx >= 0 && idx < _instances.Count ? _instances[idx] : null;
        }
    }

    private void PageModTranslate_Loaded(object sender, RoutedEventArgs e)
    {
        PanBack?.ScrollToHome();
        if (_instances.Count == 0)
            RefreshInstances();
        // 调试用：PCL_CE_DEBUG_AUTO=scan,translate,export 自动执行流程
        var dbgAuto = Environment.GetEnvironmentVariable("PCL_CE_DEBUG_AUTO");
        if (!string.IsNullOrEmpty(dbgAuto))
            _ = RunDebugAutoAsync(dbgAuto);
    }

    private async Task RunDebugAutoAsync(string spec)
    {
        await Task.Delay(400);
        var instName = Environment.GetEnvironmentVariable("PCL_CE_DEBUG_INSTANCE");
        if (!string.IsNullOrEmpty(instName))
            for (var i = 0; i < _instances.Count; i++)
                if (string.Equals(_instances[i].Name, instName, StringComparison.OrdinalIgnoreCase))
                {
                    ComboInstance.SelectedIndex = i;
                    break;
                }

        await Task.Delay(300);
        if (spec.Contains("scan"))
        {
            BtnScan_Click(this, null!);
            await WaitIdleAsync();
        }

        if (spec.Contains("translate"))
        {
            BtnTranslate_Click(this, null!);
            await WaitIdleAsync();
        }

        if (spec.Contains("export"))
        {
            BtnExport_Click(this, null!);
            await WaitIdleAsync();
        }

        ModBase.Log("[Debug] 自动流程结束：" + spec + " | 状态：" + LabStatus.Text);
    }

    private async Task WaitIdleAsync()
    {
        await Task.Delay(400);
        while (_busy)
            await Task.Delay(500);
        await Task.Delay(300);
    }

    private void RefreshInstances()
    {
        _refreshingCombo = true;
        try
        {
            _instances.Clear();
            _instances.AddRange(ModTranslate.ListInstances());
            ComboInstance.Items.Clear();
            foreach (var item in _instances)
                ComboInstance.Items.Add(item.Name);
            if (_instances.Count > 0)
            {
                ComboInstance.SelectedIndex = 0;
                // 默认选中游戏当前选中的实例
                try
                {
                    var current = ModInstanceList.McMcInstanceSelected?.Name;
                    if (!string.IsNullOrEmpty(current))
                        for (var i = 0; i < _instances.Count; i++)
                            if (string.Equals(_instances[i].Name, current, StringComparison.OrdinalIgnoreCase))
                            {
                                ComboInstance.SelectedIndex = i;
                                break;
                            }
                }
                catch
                {
                    // 忽略
                }
            }
        }
        finally
        {
            _refreshingCombo = false;
        }

        if (_instances.Count == 0)
            LabStatus.Text = "未找到包含 mods 文件夹的实例，请先在启动器中安装或导入整合包。";
        else
            UpdateIdleStatus();
    }

    private void UpdateIdleStatus()
    {
        LabStatus.Text = "选择实例后点击「扫描缺失汉化」。";
        PanDetail.Children.Clear();
    }

    private void ComboInstance_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingCombo)
            return;
        _entries.Clear();
        _modMissing = new Dictionary<string, int>();
        UpdateIdleStatus();
    }

    private void BtnRefresh_Click(object sender, MouseButtonEventArgs e)
    {
        if (_busy)
            return;
        RefreshInstances();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BtnScan.IsEnabled = !busy;
        BtnTranslate.IsEnabled = !busy;
        BtnExport.IsEnabled = !busy;
        BtnRefresh.IsEnabled = !busy;
        ComboInstance.IsEnabled = !busy;
    }

    private async void BtnScan_Click(object sender, MouseButtonEventArgs e)
    {
        if (_busy)
            return;
        var inst = SelectedInstance;
        if (inst is null)
        {
            HintService.Hint("请先选择目标实例", HintType.Error);
            return;
        }

        SetBusy(true);
        LabStatus.Text = "正在扫描模组与语言文件，请稍候…";
        PanDetail.Children.Clear();
        try
        {
            var dir = inst.Value.Dir;
            var (entries, modMissing, modCount) = await Task.Run(() => ModTranslate.Scan(dir));
            var local = await Task.Run(() => ModTranslate.ApplyLocalPacks(entries, dir));
            _entries.Clear();
            _entries.AddRange(entries);
            _modMissing = modMissing;

            if (entries.Count == 0)
            {
                LabStatus.Text = $"扫描完成：共 {modCount} 个模组，全部已包含中文语言文件，无需汉化。";
                return;
            }

            LabStatus.Text =
                $"【{inst.Value.Name}】共 {modCount} 个模组，检测到以下 {modMissing.Count} 个文件缺少中文语言文件（共 {entries.Count} 条文本）。" +
                $"其中 {local} 条可由本地汉化资源包直接补齐，剩余 {entries.Count - local} 条需要在线翻译。\n" +
                "点击「一键自动汉化」继续。";

            var shown = 0;
            foreach (var kv in modMissing.OrderByDescending(k => k.Value))
            {
                if (shown++ >= 120)
                {
                    PanDetail.Children.Add(new MyListItem
                    {
                        Title = $"……以及另外 {modMissing.Count - 120} 个文件",
                        Info = "仅显示缺失最多的前 120 个文件"
                    });
                    break;
                }

                PanDetail.Children.Add(new MyListItem
                {
                    Title = kv.Key,
                    Info = $"缺失 {kv.Value} 条文本"
                });
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[ModTranslate] 扫描失败");
            LabStatus.Text = "扫描失败：" + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void BtnTranslate_Click(object sender, MouseButtonEventArgs e)
    {
        if (_busy)
            return;
        if (_entries.Count == 0)
        {
            HintService.Hint("请先点击「扫描缺失汉化」", HintType.Error);
            return;
        }

        var inst = SelectedInstance;
        if (inst is null)
            return;
        var dir = inst.Value.Dir;
        SetBusy(true);
        try
        {
            var pendingCount = _entries.Count(x => string.IsNullOrEmpty(x.Translated));
            LabStatus.Text = $"正在汉化：本地汉化包已补齐 {_entries.Count - pendingCount} 条，剩余 {pendingCount} 条将使用缓存与在线翻译…";
            var progress = new Progress<(int Done, int Total, string Info)>(p =>
            {
                LabStatus.Text = $"【{inst.Value.Name}】{p.Info}";
            });
            var (applied, failed) = await Task.Run(async () =>
            {
                // 进度回调需要回到 UI 线程
                var lastReport = 0;
                var res = await ModTranslate.TranslateOnlineAsync(_entries,
                    (done, total, info) =>
                    {
                        if (done == total || done - lastReport >= 20 || done == 0)
                        {
                            lastReport = done;
                            ((IProgress<(int, int, string)>)progress).Report((done, total, info));
                        }
                    });
                return res;
            });

            var localCount = _entries.Count(x => x.Source == "本地汉化包");
            var cacheCount = _entries.Count(x => x.Source == "缓存");
            var onlineCount = _entries.Count(x => x.Source == "在线翻译");
            var left = _entries.Count(x => string.IsNullOrEmpty(x.Translated));
            LabStatus.Text =
                $"汉化完成：共 {_entries.Count} 条 · 本地汉化包 {localCount} 条 · 缓存 {cacheCount} 条 · 在线翻译 {onlineCount} 条" +
                (left > 0 ? $" · 未翻译 {left} 条（可再次点击重试）" : "") +
                "。\n点击「导出并启用汉化包」写入游戏。";

            PanDetail.Children.Clear();
            var shown = 0;
            foreach (var entry in _entries.OrderBy(x => x.ModFile, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Key))
            {
                if (shown++ >= 300)
                {
                    PanDetail.Children.Add(new MyListItem
                    {
                        Title = $"……其余 {_entries.Count - 300} 条已省略显示",
                        Info = "全部内容都会写入导出的汉化资源包"
                    });
                    break;
                }

                PanDetail.Children.Add(new MyListItem
                {
                    Title = entry.Original.Replace("\n", " "),
                    Info = $"{entry.Translated.Replace("\n", " ")}  [{entry.Source} · {entry.Namespace}]",
                    Tag = entry
                });
            }

            HintService.Hint($"汉化完成，成功 {applied} 条，失败 {failed} 条", left == 0 ? HintType.Success : HintType.Warning);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[ModTranslate] 在线翻译失败");
            LabStatus.Text = "汉化失败：" + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void BtnExport_Click(object sender, MouseButtonEventArgs e)
    {
        if (_busy)
            return;
        var inst = SelectedInstance;
        if (inst is null)
            return;
        if (_entries.Count == 0 || _entries.All(x => string.IsNullOrEmpty(x.Translated)))
        {
            HintService.Hint("还没有可导出的汉化内容，请先扫描并汉化", HintType.Error);
            return;
        }

        SetBusy(true);
        try
        {
            var enable = CheckEnable.Checked == true;
            var entries = _entries.ToList();
            var msg = await Task.Run(() => ModTranslate.Export(entries, inst.Value.Dir, inst.Value.Name, enable));
            LabStatus.Text = "导出完成：\n" + msg;
            HintService.Hint("汉化资源包已导出", HintType.Success);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[ModTranslate] 导出失败");
            LabStatus.Text = "导出失败：" + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }
}
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.Utils;
using PCL.Core.App.Localization;
using PCL.Core.Utils.OS;
using PCL.Network;

namespace PCL;

public partial class PageSetupUpdate
{
    public VersionDataModel updateInfo;

    // 更新检查来源：本改版自己的 GitHub 仓库
    private const string PotatoRepo = "iu88888/Potato-Craft-Launcher";
    private const string PotatoReleasesUrl = "https://github.com/iu88888/Potato-Craft-Launcher/releases";
    private const string PotatoLatestApi = "https://api.github.com/repos/iu88888/Potato-Craft-Launcher/releases/latest";
    // 当前构建对应的 Release 标签；发布新版本时同步更新
    private const string PotatoCurrentTag = "v3.0";
    private string potatoReleaseUrl = PotatoReleasesUrl;
    private string potatoReleaseBody = "";

    public PageSetupUpdate()
    {
        InitializeComponent();
        Loaded += (_, _) => Init();
    }

    private void Init()
    {
        ModAnimation.AniControlEnabled += 1;
        ComboSystemUpdateChannel.SelectedIndex = (int)Config.Update.UpdateChannel;
        ComboSystemUpdateMode.SelectedIndex = (int)Config.Update.UpdateMode;
        TextCurrentVersion.Text = "Potato Craft Launcher " + VersionNameFormat(ModBase.versionBaseName);
        ModAnimation.AniControlEnabled -= 1;
        CheckUpdate();
    }

    private static int[] ParseTagNumbers(string tag)
    {
        var result = new[] { 0, 0, 0 };
        if (string.IsNullOrWhiteSpace(tag)) return result;
        var match = Regex.Match(tag, @"\d+(\.\d+)*");
        if (!match.Success) return result;
        var parts = match.Value.Split('.');
        for (var i = 0; i < 3 && i < parts.Length; i++)
            int.TryParse(parts[i], out result[i]);
        return result;
    }

    private static int CompareTags(string a, string b)
    {
        var x = ParseTagNumbers(a);
        var y = ParseTagNumbers(b);
        for (var i = 0; i < 3; i++)
        {
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        }
        return 0;
    }

    public async void CheckUpdate()
    {
        ModBase.Log("[Update] 开始检查更新，来源 GitHub 仓库: " + PotatoRepo);
        CardUpdate.Visibility = Visibility.Collapsed;
        CardCheck.Visibility = Visibility.Visible;
        TextCurrentDesc.Text = Lang.Text("Setup.Update.Checking");
        BtnCheckAgain.IsEnabled = false;
        try
        {
            var release = await Task.Run(() =>
                Requester.FetchJson(PotatoLatestApi, new RequestParam
                {
                    Retries = 2,
                    UseBrowserUserAgent = true,
                    Timeout = 15000
                }) as JsonObject);
            if (release is null)
                throw new Exception("GitHub Release 数据为空");

            var tag = release["tag_name"]?.ToString() ?? "";
            var name = release["name"]?.ToString();
            if (string.IsNullOrWhiteSpace(name)) name = tag;
            var body = release["body"]?.ToString() ?? "";
            var htmlUrl = release["html_url"]?.ToString();
            potatoReleaseUrl = string.IsNullOrWhiteSpace(htmlUrl) ? PotatoReleasesUrl : htmlUrl;
            potatoReleaseBody = body;

            if (CompareTags(tag, PotatoCurrentTag) > 0)
            {
                ModBase.Log($"[Update] GitHub 仓库发现新版本: {tag}（当前 {PotatoCurrentTag}）");
                var displayTag = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag[1..] : tag;
                TextUpdateName.Text = "Potato Craft Launcher " + displayTag;
                TextUpdateDesc.Text = "by iu88888 · GitHub Release";
                TextChangelog.Text = string.IsNullOrWhiteSpace(body) ? name : body;
                BtnUpdate.Text = "前往下载";
                BtnUpdate.IsEnabled = true;
                CardUpdate.Visibility = Visibility.Visible;
                CardCheck.Visibility = Visibility.Collapsed;
            }
            else
            {
                ModBase.Log($"[Update] 已是最新版本（GitHub 最新: {tag}，当前: {PotatoCurrentTag}）");
                CardUpdate.Visibility = Visibility.Collapsed;
                CardCheck.Visibility = Visibility.Visible;
                TextCurrentDesc.Text = Lang.Text("Setup.Update.Latest");
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(
                ex,
                Lang.Text("Setup.Update.Error.NetworkFailed"),
                ModBase.LogLevel.Hint,
                userSummary: Lang.Text("Setup.Update.Error.NetworkFailed"));
            CardUpdate.Visibility = Visibility.Collapsed;
            CardCheck.Visibility = Visibility.Visible;
            TextCurrentDesc.Text = Lang.Text("Setup.Update.CheckFailed");
        }
        finally
        {
            BtnCheckAgain.IsEnabled = true;
        }
    }

    public void BtnUpdate_Timer()
    {
        while (UpdateManager.updateLoader is not null && UpdateManager.updateLoader.State == ModBase.LoadState.Loading)
        {
            ModBase.RunInUi(() => BtnUpdate.Text = Lang.Number(UpdateManager.updateLoader.Progress, "P2"));
            Thread.Sleep(200);
        }
    }

    private void BtnUpdate_Click(object sender, MouseButtonEventArgs e)
    {
        // 前往本改版 GitHub 仓库的最新 Release 下载更新
        ModBase.OpenWebsite(potatoReleaseUrl);
    }

    private void BtnChangelogDetail_Click(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(potatoReleaseBody))
            ModBase.OpenWebsite(potatoReleaseUrl);
        else
            ModMain.MyMsgBoxMarkdown(potatoReleaseBody, Lang.Text("Setup.Update.Changelog.Title"));
    }

    private void ComboSystemUpdateMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModAnimation.AniControlEnabled == 0)
            Config.Update.UpdateMode = (LauncherAutoUpdateBehavior)ComboSystemUpdateMode.SelectedIndex;
    }

    private void ComboSystemUpdateBranch_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModAnimation.AniControlEnabled != 0)
            return;

        var isCancelled = false;
        switch (ComboSystemUpdateChannel.SelectedIndex)
        {
            case 0:
            {
                break;
            }
            case 1:
            {
                if (ModMain.MyMsgBox(Lang.Text("Setup.Update.Channel.Beta.Warning.Message"),
                        Lang.Text("Setup.Update.Channel.Common.Warning.Title"),
                        Lang.Text("Setup.Update.Channel.Common.Warning.Confirm"),
                        Lang.Text("Common.Action.Cancel"), isWarn: true) == 2)
                    isCancelled = true;
                else
                    CheckUpdate();
                break;
            }
            case 2:
            {
                if (ModMain.MyMsgBox(Lang.Text("Setup.Update.Channel.Dev.Warning.Message"),
                        Lang.Text("Setup.Update.Channel.Common.Warning.Title"),
                        Lang.Text("Setup.Update.Channel.Common.Warning.Confirm"),
                        Lang.Text("Common.Action.Cancel"), isWarn: true) == 2)
                {
                    isCancelled = true;
                    break;
                }

                var confirmText = Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.ExpectedInput");
                var ret = ModMain.MyMsgBoxInput(
                    Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Title"),
                    Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Message", confirmText),
                    button1: Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Submit"),
                    button2: Lang.Text("Common.Action.Cancel"), isWarn: true);
    
                if (ret == confirmText)
                {
                    CheckUpdate();
                }
                else
                {
                    HintService.Hint(Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.WrongInput"));
                    isCancelled = true;
                }
                break;
            }
        }

        if (isCancelled)
        {
            ModAnimation.AniControlEnabled += 1;
            ComboSystemUpdateChannel.SelectedItem = e.RemovedItems[0];
            ModAnimation.AniControlEnabled -= 1;
        }
        else
        {
            Config.Update.UpdateChannel = (Core.App.UpdateChannel)ComboSystemUpdateChannel.SelectedIndex;
        }
    }

    private void BtnChangelog_Click(object sender, MouseButtonEventArgs e)
    {
        ModBase.OpenWebsite(potatoReleaseUrl);
    }

    public string VersionNameFormat(string str)
    {
        str = str.Replace("v", "");
        if (!str.Contains("-"))
            return str;
        var add = str.AfterLast("-");
        str = str.BeforeLast("-");
        return $"{str} {add.Replace(".", " ").Replace("beta", "Beta").Replace("rc", "RC")}";
    }

    private void BtnCheckAgain_OnClick(object sender, MouseButtonEventArgs e)
    {
        CheckUpdate();
    }

    private enum UpdateStatus
    {
        Checking = 0,
        Available = 1,
        Error = 2,
        Latest = 3
    }
}

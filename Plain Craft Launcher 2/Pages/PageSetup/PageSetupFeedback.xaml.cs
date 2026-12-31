using System.Windows.Input;

namespace PCL;

public partial class PageSetupFeedback
{
    private const string FeedbackEmail = "w18681823915@outlook.com";

    public PageSetupFeedback()
    {
        InitializeComponent();
    }

    private void BtnFeedbackCopy_Click(object sender, MouseButtonEventArgs e)
    {
        ModBase.ClipboardSet(FeedbackEmail);
        HintService.Hint("反馈邮箱已复制：" + FeedbackEmail, HintType.Success);
    }

    private void BtnFeedbackMail_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mailto:" + FeedbackEmail + "?subject=Potato%20Craft%20Launcher%20%E6%84%8F%E8%A7%81%E5%8F%8D%E9%A6%88")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            ModBase.ClipboardSet(FeedbackEmail);
            HintService.Hint("未找到邮件客户端，已复制反馈邮箱：" + FeedbackEmail, HintType.Info);
        }
    }
}

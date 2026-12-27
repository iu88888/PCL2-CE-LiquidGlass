using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCL.Core.App;
using PCL.Core.UI.Theme;

namespace PCL;

public static class ThemeManager
{
    private static bool _contextMenuHandlerRegistered;

    public static bool IsDarkMode => ThemeService.IsDarkMode;

    public static ResourceDictionary AppResources => System.Windows.Application.Current.Resources;

    public static ModBase.MyColor colorGray1 = new(AppResources["ColorObjectGray1"]);
    public static ModBase.MyColor colorGray4 = new(AppResources["ColorObjectGray4"]);
    public static ModBase.MyColor colorGray5 = new(AppResources["ColorObjectGray5"]);
    public static ModBase.MyColor colorSemiTransparent = new(AppResources["ColorBrushSemiTransparent"]);

    public static void ThemeRefresh(int newTheme = -1)
    {
        colorGray1 = new ModBase.MyColor(AppResources["ColorObjectGray1"]);
        colorGray4 = new ModBase.MyColor(AppResources["ColorObjectGray4"]);
        colorGray5 = new ModBase.MyColor(AppResources["ColorObjectGray5"]);
        colorSemiTransparent = new ModBase.MyColor(AppResources["ColorBrushSemiTransparent"]);
        ThemeRefreshMain();
    }

    public static void ThemeRefreshMain()
    {
        ModBase.RunInUi(() =>
        {
            if (!ModMain.frmMain.IsLoaded) return;
            RefreshBackground();
            RefreshAllContextMenuThemes();
        });
    }
    
    // 主页面背景
    private static void RefreshBackground()
    {
        var main = ModMain.frmMain;
        var res = AppResources;
        var glass = ModGlass.Settings;
        if (ModGlass.IsAcrylicEnabled && glass.Enabled && main is not null)
        {
            // 液态玻璃：整窗亚克力模糊 + 半透明流光渐变背景（窗体本身也铺满同一画刷，避免窗体外圈露出一圈空白边框）
            var args = ThemeService.GetCurrentThemeArgs();
            var tone = ThemeService.CurrentTone;
            var glassBrush = ModGlass.CreateGlassBrush(IsDarkMode, args.Hue, tone.C5, tone.C7,
                glass.BackgroundOpacity / 100d);
            glassBrush.Freeze();
            main.PanForm.Background = glassBrush;
            main.Background = glassBrush;
            // 液态玻璃铺满整个窗口：去掉 PanBack 的 10px 外边距与四周的黑色投影矩形，避免外圈出现一条深色/浅色边
            ApplyGlassWindowChrome(main, true);
            try
            {
                if (glass.OuterGlass)
                {
                    // 外层玻璃：标题栏、左侧栏
                    main.PanTitle.BackgroundBrush = ModGlass.CreateTitleGlassBrush(IsDarkMode, args.Hue, tone.C5);
                    main.RectLeftBackground.BackgroundBrush = ModGlass.CreateGlassPaneBrush(IsDarkMode, glass);
                }
                else
                {
                    main.PanTitle.BackgroundBrush = (SolidColorBrush)res["ColorBrush3"];
                    main.RectLeftBackground.SetResourceReference(AnimatedBackgroundGrid.BackgroundBrushProperty,
                        "ColorBrushTransparentBackground");
                }

                if (glass.GlobalGlass)
                {
                    // 全局液态玻璃：所有页面的卡片、列表、次级面板半透明
                    ModGlass.ApplyGlobalGlassResources(IsDarkMode, glass);
                }
                else
                {
                    // 未开启全局玻璃时，恢复可能被覆盖过的主题画刷
                    ThemeService.ApplyGrayResources();
                    ThemeService.ApplyColorResources();
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Glass] 应用液态玻璃界面失败");
            }

            return;
        }

        // 非液态玻璃模式：先还原主题原始画刷与外观
        ThemeService.ApplyGrayResources();
        ThemeService.ApplyColorResources();
        if (main is not null)
        {
            try
            {
                main.PanTitle.BackgroundBrush = (SolidColorBrush)res["ColorBrush3"];
                main.RectLeftBackground.SetResourceReference(AnimatedBackgroundGrid.BackgroundBrushProperty,
                    "ColorBrushTransparentBackground");
                main.Background = null; // 恢复窗体默认透明背景（原 XAML 为 x:Null）
                ApplyGlassWindowChrome(main, false);
            }
            catch
            {
                // 忽略
            }
        }

        if (Config.Preference.Background.BackgroundColorful)
        {
            var brush = new LinearGradientBrush
            {
                EndPoint = new Point(0.1, 1),
                StartPoint = new Point(0.9, 0)
            };

            var hue = ThemeService.GetCurrentThemeArgs().Hue;
            var hue1 = hue - 15;
            var hue2 = hue + 15;
            var tone = ThemeService.CurrentTone;
            var darkLight = IsDarkMode ? 0.2d : 1d;
            brush.GradientStops.Add(new GradientStop
                { Offset = -0.1d, Color = LabColor.FromLch(0.84d * darkLight, tone.C5, hue1) });
            brush.GradientStops.Add(new GradientStop
                { Offset = 0.4d, Color = LabColor.FromLch(0.96d * darkLight, tone.C7, hue) });
            brush.GradientStops.Add(new GradientStop
                { Offset = 1.1d, Color = LabColor.FromLch(0.84d * darkLight, tone.C5, hue2) });
            if (main is not null)
                main.PanForm.Background = brush;
        }
        else
        {
            if (main is not null)
                main.PanForm.Background = (Brush)res["ColorBrushBackground"];
        }

        if (main is not null)
            main.PanForm.Background.Freeze();
    }

    // 液态玻璃模式：内容铺满整窗（隐藏原版四周 10px 投影装饰、PanBack 无边距、裁切不再圆角）；关闭时恢复原版布局
    private static void ApplyGlassWindowChrome(FormMain main, bool glass)
    {
        try
        {
            main.PanBack.Margin = glass ? new Thickness(0) : new Thickness(10);
            main.RectForm.RadiusX = glass ? 8d : 6d;
            main.RectForm.RadiusY = glass ? 8d : 6d;
            if (main.Content is Grid root)
            {
                foreach (var child in root.Children)
                {
                    if (child is System.Windows.Shapes.Rectangle rect && !rect.IsHitTestVisible)
                        rect.Visibility = glass ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            // 显式宽高必须跟上新的 PanBack 尺寸，否则 PanForm/PanMain 会保持旧尺寸并被居中，仍留一圈边
            main.UpdateLayout();
            SyncGlassFormSize(main, force: true);
            if (!_glassChromeHooked)
            {
                _glassChromeHooked = true;
                // 启动时窗口尚未显示，PanBack 尺寸要等布局真正跑完才更新；挂上尺寸变化后自动重排，避免"刚打开还有边、点一下才消失"
                main.PanBack.SizeChanged += (_, _) =>
                {
                    if (ModGlass.IsAcrylicEnabled && ModGlass.Settings.Enabled)
                        SyncGlassFormSize(main);
                };
                main.PanTitle.SizeChanged += (_, _) =>
                {
                    if (ModGlass.IsAcrylicEnabled && ModGlass.Settings.Enabled)
                        SyncGlassFormSize(main);
                };
            }
            main.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (ModGlass.IsAcrylicEnabled && ModGlass.Settings.Enabled)
                        SyncGlassFormSize(main, force: true);
                }
                catch
                {
                    // 忽略
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Glass] 调整窗口铺满布局失败");
        }
    }

    private static bool _glassChromeHooked;

    /// <summary>
    ///     让 PanForm / PanMain / 背景视频 / 裁切矩形与 PanBack 的实际尺寸保持一致。
    /// </summary>
    private static void SyncGlassFormSize(FormMain main, bool force = false)
    {
        var w = main.PanBack.ActualWidth;
        var h = main.PanBack.ActualHeight;
        if (w <= 0d || h <= 0d)
            return;
        var formWidth = w + 0.001d;
        var formHeight = h + 0.001d;
        if (!force && Math.Abs(main.PanForm.Width - formWidth) < 0.01d && Math.Abs(main.PanForm.Height - formHeight) < 0.01d &&
            Math.Abs(main.PanMain.Width - formWidth) < 0.01d && Math.Abs(main.RectForm.Rect.Width - w) < 0.01d)
            return;
        main.PanForm.Width = formWidth;
        main.PanForm.Height = formHeight;
        main.PanMain.Width = formWidth;
        main.PanMain.Height = main.PanTitle is not null
            ? Math.Max(0d, formHeight - main.PanTitle.ActualHeight)
            : formHeight;
        main.VideoBack.Width = formWidth;
        main.VideoBack.Height = formHeight;
        main.RectForm.Rect = new Rect(0d, 0d, w, h);
    }

    // 通用ContextMenu主题刷新
    private static void RefreshAllContextMenuThemes()
    {
        try
        {
            if (!_contextMenuHandlerRegistered)
            {
                EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
                    new RoutedEventHandler(OnContextMenuOpened));
                _contextMenuHandlerRegistered = true;
            }

            foreach (Window window in System.Windows.Application.Current.Windows)
                RefreshContextMenusInElement(window);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "刷新ContextMenu主题时出错");
        }
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is ContextMenu contextMenu)
            {
                contextMenu.ClearValue(FrameworkElement.StyleProperty);
                contextMenu.UpdateDefaultStyle();
            }
        }
        catch
        {
            // 忽略个别错误
        }
    }

    private static void RefreshContextMenusInElement(DependencyObject element)
    {
        if (element is null)
            return;

        try
        {
            if (element is FrameworkElement { ContextMenu: not null } fe)
            {
                fe.ContextMenu.ClearValue(FrameworkElement.StyleProperty);
                fe.ContextMenu.UpdateDefaultStyle();
            }

            var childrenCount = VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < childrenCount; i++)
                RefreshContextMenusInElement(VisualTreeHelper.GetChild(element, i));
        }
        catch
        {
            // 忽略个别元素的错误，继续处理其他元素
        }
    }
}
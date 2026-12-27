using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using PCL.Core.UI.Theme;
using PCL.Core.Utils.OS;

namespace PCL;

/// <summary>
///     液态玻璃设置（保存在 PCL\glass.json）。
/// </summary>
public class GlassConfig
{
    /// <summary>液态玻璃总开关（整窗亚克力模糊）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>外层玻璃：标题栏、左侧栏与窗口边框的半透明玻璃外观。</summary>
    public bool OuterGlass { get; set; } = true;

    /// <summary>全局液态玻璃：所有页面的卡片、列表与面板半透明磨砂。</summary>
    public bool GlobalGlass { get; set; } = true;

    /// <summary>亚克力色调强度（0-100）。</summary>
    public int TintStrength { get; set; } = 30;

    /// <summary>卡片不透明度百分比（5-100）。</summary>
    public int CardOpacity { get; set; } = 30;

    /// <summary>流光背景强度百分比（5-100）。</summary>
    public int BackgroundOpacity { get; set; } = 75;
}

/// <summary>
///     液态玻璃：为启动器主窗口开启 Windows 系统级整窗亚克力（Acrylic）模糊背景，并提供全局玻璃样式。
/// </summary>
public static class ModGlass
{
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmsbtNone = 1;
    private const int DwmsbtTransientWindow = 3; // Acrylic

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    private static readonly object SettingsLock = new();
    private static bool _loaded;

    /// <summary>
    ///     当前液态玻璃设置。
    /// </summary>
    public static GlassConfig Settings { get; private set; } = new();

    public static string ConfigPath => Path.Combine(ModBase.exePath, "PCL", "glass.json");

    static ModGlass()
    {
        LoadSettings();
    }

    /// <summary>
    ///     读取液态玻璃设置（仅首次生效）。
    /// </summary>
    public static void LoadSettings()
    {
        lock (SettingsLock)
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var cfg = JsonSerializer.Deserialize<GlassConfig>(File.ReadAllText(ConfigPath, Encoding.UTF8));
                    if (cfg is not null)
                        Settings = Normalize(cfg);
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Glass] 读取液态玻璃设置失败，使用默认设置");
            }
        }
    }

    private static GlassConfig Normalize(GlassConfig c)
    {
        c.TintStrength = Math.Clamp(c.TintStrength, 0, 100);
        c.CardOpacity = Math.Clamp(c.CardOpacity, 0, 100);
        c.BackgroundOpacity = Math.Clamp(c.BackgroundOpacity, 0, 100);
        return c;
    }

    /// <summary>
    ///     保存液态玻璃设置到 PCL\glass.json。
    /// </summary>
    public static void SaveSettings()
    {
        lock (SettingsLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Glass] 保存液态玻璃设置失败");
            }
        }
    }

    /// <summary>
    ///     当前是否已开启整窗亚克力模糊。
    /// </summary>
    public static bool IsAcrylicEnabled { get; private set; }

    private static int BuildGradientColor()
    {
        var alpha = (byte)Math.Clamp(Settings.TintStrength * 255 / 100, 0, 235);
        // 亚克力着色跟随当前主题配色色相：ABGR
        Color c;
        try
        {
            c = (Color)LabColor.FromLch(0.58d, 22d, ThemeService.GetCurrentThemeArgs().Hue);
        }
        catch
        {
            c = Color.FromRgb(0x2E, 0x1C, 0x26);
        }
        return (alpha << 24) | (c.B << 16) | (c.G << 8) | c.R;
    }

    private static bool SetAccent(IntPtr hwnd, int state, int flags, int gradientColor)
    {
        var accent = new AccentPolicy
        {
            AccentState = state,
            AccentFlags = flags,
            GradientColor = gradientColor
        };
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = ptr,
                SizeOfData = size
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>
    ///     尝试为窗口开启亚克力模糊。成功返回 true；失败时调用方应保持原有不透明背景。
    /// </summary>
    public static bool Enable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;
        if (!Settings.Enabled)
        {
            Disable(hwnd);
            return false;
        }

        try
        {
            var ok = false;
            var build = Environment.OSVersion.Version.Build;
            if (build >= 22621)
            {
                // Win11 22H2+：深色沉浸式标题栏 + 系统亚克力背景（DWMSBT_TRANSIENTWINDOW）
                var dark = 1;
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
                var backdrop = DwmsbtTransientWindow;
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
                // 再次扩展 DWM 框架，确保系统背景材质铺满整个窗口
                try
                {
                    WindowInterop.ExtendFrameIntoClientArea(hwnd, -1);
                }
                catch
                {
                    // 忽略
                }
            }

            // 圆润窗口：Win11 圆角（DWMWCP_ROUND）并去掉系统 1px 边框描边
            if (build >= 22000)
            {
                try
                {
                    var cornerPref = 2; // DWMWCP_ROUND
                    DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
                    var borderNone = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                    DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderNone, sizeof(int));
                }
                catch
                {
                    // 忽略
                }
            }

            // 全系统通用：SetWindowCompositionAttribute 亚克力模糊（Win10 1803+ / Win11 均可生效）
            ok = SetAccent(hwnd, AccentEnableAcrylicBlurBehind, 2, BuildGradientColor());

            IsAcrylicEnabled = ok;
            ModBase.Log("[Glass] 整窗亚克力模糊（液态玻璃）：" + (ok ? "已开启" : "当前系统不支持，保持原有背景"));
            return ok;
        }
        catch (Exception ex)
        {
            IsAcrylicEnabled = false;
            ModBase.Log(ex, "[Glass] 开启整窗亚克力模糊失败");
            return false;
        }
    }

    /// <summary>
    ///     关闭整窗亚克力模糊，恢复系统默认窗口背景。
    /// </summary>
    public static void Disable(IntPtr hwnd)
    {
        IsAcrylicEnabled = false;
        if (hwnd == IntPtr.Zero)
            return;
        try
        {
            var build = Environment.OSVersion.Version.Build;
            if (build >= 22621)
            {
                var none = DwmsbtNone;
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref none, sizeof(int));
            }

            if (build >= 22000)
            {
                var cornerDefault = 0; // DWMWCP_DEFAULT
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerDefault, sizeof(int));
                var borderDefault = unchecked((int)0xFFFFFFFF); // DWMWA_COLOR_DEFAULT
                DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderDefault, sizeof(int));
            }
            SetAccent(hwnd, 0, 0, 0);
            ModBase.Log("[Glass] 整窗亚克力模糊（液态玻璃）：已关闭");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Glass] 关闭整窗亚克力模糊失败");
        }
    }

    /// <summary>
    ///     立即把当前设置应用到主窗口（开关、外层/全局玻璃、强度调节都会调用）。
    /// </summary>
    public static void ApplyToMainWindow()
    {
        ModBase.RunInUi(() =>
        {
            try
            {
                var hwnd = ModBase.frmHandle;
                if (Settings.Enabled)
                    Enable(hwnd);
                else
                    Disable(hwnd);
                ThemeManager.ThemeRefresh();
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Glass] 应用液态玻璃设置失败");
            }
        });
    }

    /// <summary>
    ///     生成液态玻璃主背景：半透明彩色流光渐变，让窗口后方的桌面亚克力模糊透出来。
    /// </summary>
    /// <param name="opacity">背景强度（0.2 - 1.0）</param>
    public static Brush CreateGlassBrush(bool isDark, int hue, double chroma5, double chroma7, double opacity = 1d)
    {
        opacity = Math.Clamp(opacity, 0.05d, 1d);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0d, 0d),
            EndPoint = new Point(1d, 1d)
        };
        if (isDark)
        {
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.34d, chroma5 + 12d, hue - 38d, 0.66d * opacity), 0d));
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.22d, chroma7 + 4d, hue, 0.42d * opacity), 0.48d));
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.36d, chroma5 + 14d, hue + 32d, 0.62d * opacity), 1d));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.88d, chroma5 + 10d, hue - 38d, 0.72d * opacity), 0d));
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.96d, chroma7, hue, 0.55d * opacity), 0.48d));
            brush.GradientStops.Add(new GradientStop(
                (Color)LabColor.FromLch(0.88d, chroma5 + 10d, hue + 32d, 0.68d * opacity), 1d));
        }

        return brush;
    }

    /// <summary>
    ///     外层玻璃：标题栏半透明主题色玻璃。
    /// </summary>
    public static SolidColorBrush CreateTitleGlassBrush(bool isDark, int hue, double chroma5)
    {
        var color = isDark
            ? (Color)LabColor.FromLch(0.26d, chroma5, hue, 0.78d)
            : (Color)LabColor.FromLch(0.88d, chroma5, hue, 0.82d);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    ///     外层玻璃：左侧栏半透明磨砂面板。
    /// </summary>
    public static SolidColorBrush CreateGlassPaneBrush(bool isDark, GlassConfig g)
    {
        var a = (byte)Math.Clamp((isDark ? g.CardOpacity : g.CardOpacity + 18) * 255 / 100, 10, 235);
        var brush = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    ///     全局液态玻璃：覆盖全局主题画刷，让所有页面的卡片、列表、次级面板都变成半透明磨砂玻璃。
    ///     会在每次主题刷新时先由 ThemeService 还原原始画刷，再按需覆盖。
    /// </summary>
    public static void ApplyGlobalGlassResources(bool isDark, GlassConfig g)
    {
        var res = Application.Current.Resources;
        var aCard = (byte)Math.Clamp(g.CardOpacity * 255 / 100, 10, 240);
        var card = new SolidColorBrush(isDark
            ? Color.FromArgb(aCard, 255, 255, 255)
            : Color.FromArgb((byte)Math.Min(215, aCard + 45), 255, 255, 255));
        card.Freeze();
        res["ColorBrushTransparentBackground"] = card;

        var aPanel = (byte)Math.Min(210, aCard + 10);
        var panel = new SolidColorBrush(isDark
            ? Color.FromArgb(aPanel, 255, 255, 255)
            : Color.FromArgb((byte)Math.Min(225, aCard + 55), 255, 255, 255));
        panel.Freeze();
        res["ColorBrushBg1"] = panel;

        // 全部弹窗窗口（消息框、输入框、选择框、Markdown 框、验证服务器框、登录框）：同步主题色半透明玻璃底
        try
        {
            var hue = ThemeService.GetCurrentThemeArgs().Hue;
            var dlgAlpha = isDark
                ? Math.Clamp(0.72d + g.CardOpacity * 0.002d, 0.72d, 0.94d)
                : Math.Clamp(0.80d + g.CardOpacity * 0.0015d, 0.80d, 0.95d);
            var dialogBrush = new SolidColorBrush(isDark
                ? (Color)LabColor.FromLch(0.21d, 14d, hue, dlgAlpha)
                : (Color)LabColor.FromLch(0.94d, 8d, hue, dlgAlpha));
            dialogBrush.Freeze();
            res["ColorBrushBackground"] = dialogBrush;
        }
        catch
        {
            // 忽略，保持普通主题底色
        }
    }
}
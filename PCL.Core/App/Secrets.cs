using PCL.Core.Utils.Exts;
using PCL.Core.Utils.OS;

namespace PCL.Core.App;

// ReSharper disable InconsistentNaming
public static class Secrets
{
    // 本地自编译兜底：未注入 CI 密钥时使用原版 2.15.1 内置的公开配置，保证联机 / 登录 / 下载等功能可用
    private const string FallbackLinkServers = "https://staticassets.naids.com/resources/pclce|https://s3.pysio.online/pcl2-ce";
    private const string FallbackMsClientId = "c14b0370-8d75-42f8-b329-5b60d39e319f";
    private const string FallbackCurseForgeKey = "$2a$10$TK3CR9laZ1oUb51B1rXZJ.UQ.bLHZGEZ8Y86nbMacMf1rorvdkBWG";
    private const string FallbackNaidClientId = "pclce2025";
    private const string FallbackNaidClientSecret = "$2y$10$bOfGWPKw2zwB.EYvHxmiN.F1AN3fvUbruNrhL0QMyCYcTsOiMO2Ta";
    private const string FallbackCommitSha = "1a7653127d578efdb2a9388999a3fdc67d9e49d5";
    private const string FallbackSentryDsn = "https://7956194f3e4cbb42cf2cd02250514c22@sentry.bakac.top/7";

    private static string Resolve(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value!;

    /// <summary>
    ///     微软 OAuth 的 Client ID
    /// </summary>
    public static string MSOAuthClientId { get; } = Resolve(
        EnvironmentInterop.GetSecret("MS_CLIENT_ID", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackMsClientId);

    /// <summary>
    ///     CurseForge API 的 Client ID
    /// </summary>
    public static string CurseForgeAPIKey { get; } = Resolve(
        EnvironmentInterop.GetSecret("CURSEFORGE_API_KEY", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackCurseForgeKey);

    /// <summary>
    ///     遥测密钥
    /// </summary>
    public static string TelemetryKey { get; } =
        EnvironmentInterop.GetSecret("TELEMETRY_KEY", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    ///     Natayark ID OAuth 的 Client ID
    /// </summary>
    public static string NatayarkClientId { get; } = Resolve(
        EnvironmentInterop.GetSecret("NAID_CLIENT_ID", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackNaidClientId);

    /// <summary>
    ///     Natayark ID OAuth 的 Client Secret
    /// </summary>
    public static string NatayarkClientSecret { get; } = Resolve(
        EnvironmentInterop.GetSecret("NAID_CLIENT_SECRET", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackNaidClientSecret);

    /// <summary>
    ///     联机根服务器
    /// </summary>
    public static string[] LinkServers { get; } = Resolve(
            EnvironmentInterop.GetSecret("LINK_SERVER_ROOT", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackLinkServers)
        .Split("|");

    /// <summary>
    ///     当前版本的 Git 提交 SHA
    /// </summary>
    public static string CommitHash { get; } = Resolve(
        EnvironmentInterop.GetSecret("GITHUB_SHA", readEnvDebugOnly: true).ReplaceNullOrEmpty(), FallbackCommitSha);

    /// <summary>
    ///     Sentry DSN（遥测上报地址，本地兜底用）
    /// </summary>
    public static string SentryDsn { get; } = Resolve(
        EnvironmentInterop.GetSecret("SENTRY_DSN", readEnvDebugOnly: true), FallbackSentryDsn);
}
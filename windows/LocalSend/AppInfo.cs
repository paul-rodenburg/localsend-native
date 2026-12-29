using System.Reflection;

namespace LocalSend;

internal static class AppInfo
{
    public static string Publisher { get; } = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()!.Company;

    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version!.ToString(3);

    public static string BuildNumber { get; } =
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "BuildNumber").Value!;
}

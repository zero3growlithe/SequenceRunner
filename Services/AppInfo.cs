using System;
using System.Reflection;

namespace SequenceRunner.Services;

/// <summary>Name and version shown in the window header.</summary>
public static class AppInfo
{
    public const string ProductName = "SequenceRunner";

    private const string FallbackVersion = "1.0.0";

    /// <summary>Version of the running assembly, so the header always matches the build actually in use.</summary>
    public static string Version
    {
        get
        {
            System.Version? version = Assembly.GetExecutingAssembly().GetName().Version;
            if (version is null)
            {
                return FallbackVersion;
            }
            return version.Revision > 0
                ? version.ToString(4)
                : version.Major + "." + version.Minor + "." + Math.Max(0, version.Build);
        }
    }

    public static string DisplayVersion => "v" + Version;

    public static string Header => ProductName + "  " + DisplayVersion;
}

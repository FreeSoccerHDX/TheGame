using System;
using Gnomeworks.Core;

namespace Gnomeworks.CoreTests;

/// <summary>0.35 player builds: release asset names, the binaries per platform and build_info.txt.</summary>
public static class ReleaseAssetTests
{
    public static void Register(Action<string, Action> add)
    {
        add("release: a source install wants the source zip, a build the zip of its platform", Names);
        add("release: build_info.txt round trip (version, platform, world format; comments and blanks ignored)", BuildInfo);
        add("release: binaries and .NET folder per platform", Binaries);
    }

    static void Names()
    {
        Assert.Equal("Gnomeworks-0.35.0.zip", ReleaseAssets.WantedAsset("0.35.0", null), "source install");
        Assert.Equal("Gnomeworks-0.35.0-windows.zip", ReleaseAssets.WantedAsset("0.35.0", ReleaseAssets.Windows), "windows build");
        Assert.Equal("Gnomeworks-0.35.0-linux.zip", ReleaseAssets.WantedAsset("0.35.0", ReleaseAssets.Linux), "linux build");
        Assert.True(ReleaseAssets.CurrentPlatform is ReleaseAssets.Windows or ReleaseAssets.Linux or null, "known platform");
    }

    static void BuildInfo()
    {
        var (v, p) = ReleaseAssets.ParseBuildInfo(ReleaseAssets.BuildInfoText("0.35.0", "linux", 3));
        Assert.Equal(3, ReleaseAssets.ParseWorldFormat(ReleaseAssets.BuildInfoText("0.35.0", "linux", 3)) ?? 0, "world format");
        Assert.True(ReleaseAssets.ParseWorldFormat("name=Gnomeworks\nversion=0.48.0\n") == null, "a build from before 0.49 names no format");
        Assert.Equal("0.35.0", v, "version");
        Assert.Equal("linux", p, "platform");
        var (v2, p2) = ReleaseAssets.ParseBuildInfo("# x\r\n\r\n version = 1.2.3 \r\nPLATFORM=Windows\r\nbogus\r\n");
        Assert.Equal("1.2.3", v2, "version with spaces and CRLF");
        Assert.Equal("windows", p2, "platform lower case");
        var (v3, p3) = ReleaseAssets.ParseBuildInfo(null);
        Assert.True(v3 == null && p3 == null, "empty text");
    }

    static void Binaries()
    {
        Assert.Equal("Gnomeworks.exe", ReleaseAssets.Binary(ReleaseAssets.Windows), "windows binary");
        Assert.Equal("Gnomeworks.x86_64", ReleaseAssets.Binary(ReleaseAssets.Linux), "linux binary");
        Assert.Equal(2, ReleaseAssets.Binaries(ReleaseAssets.Windows).Count, "windows ships the console wrapper too");
        Assert.Equal("data_Gnomeworks_linuxbsd_x86_64", ReleaseAssets.DotnetFolder(ReleaseAssets.Linux), ".NET folder");
    }
}

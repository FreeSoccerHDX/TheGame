using System;
using ModularSandbox.Core;

namespace ModularSandbox.CoreTests;

/// <summary>0.35 player builds: release asset names, the binaries per platform and build_info.txt.</summary>
public static class ReleaseAssetTests
{
    public static void Register(Action<string, Action> add)
    {
        add("release: a source install wants the source zip, a build the zip of its platform", Names);
        add("release: build_info.txt round trip (version, platform; comments and blanks ignored)", BuildInfo);
        add("release: binaries and .NET folder per platform", Binaries);
    }

    static void Names()
    {
        Assert.Equal("ModularSandbox-0.35.0.zip", ReleaseAssets.WantedAsset("0.35.0", null), "source install");
        Assert.Equal("ModularSandbox-0.35.0-windows.zip", ReleaseAssets.WantedAsset("0.35.0", ReleaseAssets.Windows), "windows build");
        Assert.Equal("ModularSandbox-0.35.0-linux.zip", ReleaseAssets.WantedAsset("0.35.0", ReleaseAssets.Linux), "linux build");
        Assert.True(ReleaseAssets.CurrentPlatform is ReleaseAssets.Windows or ReleaseAssets.Linux or null, "known platform");
    }

    static void BuildInfo()
    {
        var (v, p) = ReleaseAssets.ParseBuildInfo(ReleaseAssets.BuildInfoText("0.35.0", "linux"));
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
        Assert.Equal("ModularSandbox.exe", ReleaseAssets.Binary(ReleaseAssets.Windows), "windows binary");
        Assert.Equal("ModularSandbox.x86_64", ReleaseAssets.Binary(ReleaseAssets.Linux), "linux binary");
        Assert.Equal(2, ReleaseAssets.Binaries(ReleaseAssets.Windows).Count, "windows ships the console wrapper too");
        Assert.Equal("data_ModularSandbox_linuxbsd_x86_64", ReleaseAssets.DotnetFolder(ReleaseAssets.Linux), ".NET folder");
    }
}

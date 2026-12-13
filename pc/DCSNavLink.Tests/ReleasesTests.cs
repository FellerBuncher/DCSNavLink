using DCSNavLink.Core.Update;
using Xunit;

namespace DCSNavLink.Tests;

public class ReleasesTests
{
    const string Base = "https://github.com/FellerBuncher/DCSNavLink/releases/download/v0.3.0/";

    static string Json(string setupUrl) => $$"""
        {"tag_name":"v0.3.0","assets":[
          {"name":"DCSNavLink-Setup.exe","browser_download_url":"{{setupUrl}}"},
          {"name":"SHA256SUMS.txt","browser_download_url":"{{Base}}SHA256SUMS.txt"}]}
        """;

    [Fact]
    public void Offers_only_a_newer_release_from_this_repository()
    {
        var r = Releases.Parse(Json(Base + "DCSNavLink-Setup.exe"), "0.2.0");
        Assert.Equal("0.3.0", r!.Version);
        Assert.Null(Releases.Parse(Json(Base + "DCSNavLink-Setup.exe"), "0.3.0"));
        Assert.Null(Releases.Parse(Json("https://example.com/DCSNavLink-Setup.exe"), "0.2.0"));
    }

    [Fact]
    public void Reads_the_checksum_list()
    {
        string hash = new('A', 64);
        Assert.Equal(hash.ToLowerInvariant(), Releases.ChecksumFor($"{hash}  DCSNavLink-Setup.exe\r\n", "DCSNavLink-Setup.exe"));
        Assert.Null(Releases.ChecksumFor($"{hash}  other.exe\n", "DCSNavLink-Setup.exe"));
    }
}

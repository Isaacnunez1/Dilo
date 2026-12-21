using Dilo.Core.Updates;

namespace Dilo.Core.Tests;

public class UpdateCheckTests
{
    private static string Release(string tag, string name = "Dilo-Setup-0.1.9.exe", string repo = "Dilo", bool pre = false) => $$"""
        { "tag_name": "{{tag}}", "prerelease": {{(pre ? "true" : "false")}}, "html_url": "https://github.com/Isaacnunez1/Dilo/releases/tag/{{tag}}", "body": "Notes",
          "assets": [ { "name": "{{name}}", "size": 123, "digest": "sha256:ABCDEF",
                        "browser_download_url": "https://github.com/Isaacnunez1/{{repo}}/releases/download/{{tag}}/{{name}}" } ] }
        """;

    [Fact]
    public void Newer_release_is_offered()
    {
        var u = UpdateCheck.FromRelease(Release("v0.1.9"), new Version(0, 1, 8));
        Assert.NotNull(u);
        Assert.Equal(new Version(0, 1, 9), u!.Version);
        Assert.Equal("abcdef", u.Sha256);
        Assert.Equal(123, u.Size);
    }

    [Fact]
    public void Same_or_older_is_not() 
    {
        Assert.Null(UpdateCheck.FromRelease(Release("v0.1.9"), new Version(0, 1, 9)));
        Assert.Null(UpdateCheck.FromRelease(Release("v0.1.9"), new Version(0, 1, 10)));
    }

    [Fact]
    public void Only_dilos_own_installer_from_its_own_repository()
    {
        Assert.Null(UpdateCheck.FromRelease(Release("v0.2.0", name: "Noctera-Setup-0.2.0.exe"), new Version(0, 1, 0)));
        Assert.Null(UpdateCheck.FromRelease(Release("v0.2.0", repo: "Other"), new Version(0, 1, 0)));
        Assert.Null(UpdateCheck.FromRelease(Release("v0.2.0", pre: true), new Version(0, 1, 0)));
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("0.1.4-beta", "0.1.4")]
    [InlineData("nope", null)]
    public void Tags(string tag, string? expected) => Assert.Equal(expected is null ? null : Version.Parse(expected), UpdateCheck.ParseTag(tag));
}

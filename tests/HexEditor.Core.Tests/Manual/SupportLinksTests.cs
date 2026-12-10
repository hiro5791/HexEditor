using HexEditor.Core.Help;

namespace HexEditor.Core.Tests.Manual;

/// <summary>「開発を支援する」で出す寄付のページ (09 の UI-40 の仕様 6〜8)。</summary>
public sealed class SupportLinksTests
{
    private const string TC = "TC";

    [Fact]
    [Trait(TC, "TC-UI-40-04")]
    public void EachServiceOpensItsOwnDonationPage()
    {
        IReadOnlyList<SupportLink> links = SupportLinks.Build("alice", "bob", "carol");

        Assert.Equal([SupportService.GitHubSponsors, SupportService.KoFi, SupportService.PayPal], links.Select(l => l.Service));
        Assert.Equal("https://github.com/sponsors/alice", links[0].Url.AbsoluteUri);
        Assert.Equal("https://ko-fi.com/bob", links[1].Url.AbsoluteUri);
        Assert.Equal("https://www.paypal.com/paypalme/carol", links[2].Url.AbsoluteUri);
        Assert.All(links, l => Assert.Equal(Uri.UriSchemeHttps, l.Url.Scheme));
    }

    [Theory]
    [Trait(TC, "TC-UI-40-04")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a/b")]
    [InlineData("a?x=1")]
    [InlineData("../evil")]
    [InlineData("-leading")]
    public void ServicesWithoutAUsableAccountAreLeftOut(string? account)
    {
        IReadOnlyList<SupportLink> links = SupportLinks.Build("alice", account, account);

        SupportLink only = Assert.Single(links);
        Assert.Equal(SupportService.GitHubSponsors, only.Service);
        Assert.Empty(SupportLinks.Build(account, account, account));
    }

    [Fact]
    [Trait(TC, "TC-UI-40-04")]
    public void TheBuiltInLinksAreHttpsPagesOfTheThreeServices()
    {
        string[] hosts = ["github.com", "ko-fi.com", "www.paypal.com"];
        Assert.NotEmpty(SupportLinks.Available);
        Assert.All(SupportLinks.Available, l =>
        {
            Assert.Equal(Uri.UriSchemeHttps, l.Url.Scheme);
            Assert.Contains(l.Url.Host, hosts);
        });
    }
}

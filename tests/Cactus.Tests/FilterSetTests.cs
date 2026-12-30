using System.Diagnostics;
using System.Net.Http;
using Cactus.AdBlock;

namespace Cactus.Tests;

/// <summary>The rules behave as in Cactus for Android, whose tests these are.</summary>
public sealed class FilterSetTests(ITestOutputHelper output)
{
    private const string Page = "https://www.news.com/story";

    private static FilterSet Build(string rules)
    {
        var builder = new FilterSet.Builder();
        foreach (var line in rules.Split('\n')) builder.Add(line);
        return builder.Build();
    }

    private static bool Blocks(string rules, string url, string page = Page, RequestKind kind = RequestKind.Script) =>
        Build(rules).Blocks(url, page, kind);

    [Theory]
    [InlineData("https://ads.com/x", true)]
    [InlineData("https://a.b.ADS.com:8080/x", true)]
    [InlineData("https://ads.com", true)]
    [InlineData("https://badads.com/x", false)]
    [InlineData("https://ads.com.org/x", false)]
    [InlineData("https://good.com/?u=https://ads.com/", false)]
    [InlineData("https://ads.com@good.com/", false)]
    [InlineData("data:text/plain,ads.com", false)]
    public void HostRules(string url, bool blocked)
    {
        Assert.Equal(blocked, Blocks("||ads.com^", url));
        Assert.Equal(blocked, Blocks("0.0.0.0 ads.com # from a hosts file", url));
    }

    [Theory]
    [InlineData("||cdn.com^$third-party", "https://cdn.com/x", Page, true)]
    [InlineData("||cdn.com^$third-party", "https://img.cdn.com/x", "https://www.cdn.com/", false)]
    [InlineData("||cdn.com^$third-party", "https://cdn.com/x", "", false)]
    [InlineData("/ad.js$~third-party", "https://static.news.com/ad.js", Page, true)]
    [InlineData("/ad.js$~third-party", "https://other.com/ad.js", Page, false)]
    [InlineData("||a.co.uk^$3p", "https://a.co.uk/", "https://b.co.uk/", true)]
    public void ThirdParties(string rule, string url, string page, bool blocked) => Assert.Equal(blocked, Blocks(rule, url, page));

    [Theory]
    [InlineData("/banner/*/img^", "https://x.com/banner/foo/img?x", true)]
    [InlineData("/banner/*/img^", "https://x.com/banner/foo/img", true)]
    [InlineData("/banner/*/img^", "https://x.com/banner/foo/imgs", false)]
    [InlineData("|https://x.com/ad", "https://x.com/advert", true)]
    [InlineData("|https://x.com/ad", "https://y.com/?https://x.com/ad", false)]
    [InlineData("/swf|", "https://x.com/swf", true)]
    [InlineData("/swf|", "https://x.com/swf/a", false)]
    [InlineData("||x.com/ads/", "https://www.x.com/ads/1", true)]
    [InlineData("||x.com/ads/", "https://y.com/x.com/ads/1", false)]
    [InlineData("-ad-300", "https://x.com/some-ad-300x250.png", true)]
    [InlineData("||x.*/track", "https://x.org/track", true)]
    [InlineData("_ads*.gif|", "https://x.com/a_ads.gif/b_ads2.gif", true)]
    [InlineData("/AdServer/", "https://x.com/adserver/", true)]
    public void Patterns(string rule, string url, bool blocked) => Assert.Equal(blocked, Blocks(rule, url));

    [Fact]
    public void Expressions()
    {
        const string rule = @"/\/[0-9a-f]{8}\/invoke\.js$/$script,third-party";
        Assert.True(Blocks(rule, "https://x.com/0123abcd/invoke.js"));
        Assert.False(Blocks(rule, "https://x.com/0123abcg/invoke.js"));
        Assert.True(Blocks(@"/ads[0-9]+\.js$/", "https://x.com/ads12.js"));
        Assert.False(Blocks("/ads[/", "https://x.com/ads[/"));
    }

    [Fact]
    public void AnExpressionThatNeverEndsIsGivenUp()
    {
        var rules = Build("/(a+)+$/");
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++) Assert.False(rules.Blocks("https://x.com/" + new string('a', 60) + "!", Page, RequestKind.Script));
        Assert.True(watch.ElapsedMilliseconds < 2000);
    }

    [Theory]
    [InlineData("/pixel$domain=news.com|~sport.news.com", Page, true)]
    [InlineData("/pixel$domain=news.com|~sport.news.com", "https://sport.news.com/", false)]
    [InlineData("/pixel$domain=news.com|~sport.news.com", "https://othernews.com/", false)]
    [InlineData("/pixel$domain=~a.com", Page, true)]
    [InlineData("/pixel$domain=~a.com", "https://a.com/", false)]
    [InlineData("$script,domain=news.com", Page, true)]
    [InlineData("$script,domain=news.com", "https://y.com/", false)]
    [InlineData("/pixel$domain=google.*", "https://www.google.co.uk/", true)]
    [InlineData("/pixel$domain=google.*", "https://google.evil.com/", false)]
    public void RulesForSites(string rule, string page, bool blocked) => Assert.Equal(blocked, Blocks(rule, "https://x.com/pixel", page));

    [Theory]
    [InlineData("/ad.$image", RequestKind.Image, true)]
    [InlineData("/ad.$image", RequestKind.Script, false)]
    [InlineData("/ad.$~script", RequestKind.Script, false)]
    [InlineData("/ad.$subdocument", RequestKind.Frame, true)]
    [InlineData("/ad.$popup", RequestKind.Frame, false)]
    [InlineData("||x.com^$document", RequestKind.Frame, false)]
    [InlineData("*$ping,third-party", RequestKind.Fetch, false)]
    [InlineData("*$ping,third-party", RequestKind.Ping, true)]
    public void Kinds(string rule, RequestKind kind, bool blocked) => Assert.Equal(blocked, Blocks(rule, "https://x.com/ad.php", kind: kind));

    [Fact]
    public void Exceptions()
    {
        const string rules = "||ads.com^\n@@||ads.com/needed.js";
        Assert.False(Blocks(rules, "https://ads.com/needed.js"));
        Assert.True(Blocks(rules, "https://ads.com/other.js"));
        Assert.False(Blocks("||ads.com^\n@@||ads.com^$domain=news.com", "https://ads.com/a.js"));
        Assert.True(Blocks("||ads.com/a$important\n@@||ads.com^", "https://ads.com/a"));
        Assert.False(Blocks("||ads.com^\n@@||news.com^$document", "https://ads.com/a.js"));
        Assert.True(Blocks("||ads.com^\n@@||news.com^$generichide", "https://ads.com/a.js"));
    }

    [Fact]
    public void SkipsWhatItCannotApply() => Assert.False(Blocks(
        "! comment\n[Adblock Plus 2.0]\nnews.com##.ad\n$csp=script-src 'none',domain=news.com\n||x.com^$replace=/a/b/\n# x.com", "https://x.com/ad"));

    [Fact]
    public void Popups()
    {
        var rules = Build("||ads.com^$popup\n||shop.com^$popup,third-party\n@@||ads.com/ok$popup\n||plain.com^");
        Assert.True(rules.BlocksPopup("https://x.ads.com/a", Page));
        Assert.False(rules.BlocksPopup("https://ads.com/ok", Page));
        Assert.False(rules.BlocksPopup("https://shop.com/a", "https://www.shop.com/"));
        Assert.False(rules.BlocksPopup("https://plain.com/", Page));
        // Rules for pop-ups say nothing about what a page loads
        Assert.False(rules.Blocks("https://ads.com/a.js", Page, RequestKind.Script));
    }

    [Fact]
    public void Hiding()
    {
        var rules = Build("""
            ##.ad
            ###top
            ##div[id^="ad-"]
            news.com,~m.news.com##.promo
            ~blog.com##.side
            shop.com#@#.ad
            @@||quiet.com^$generichide
            quiet.com##.own
            @@||off.com^$elemhide
            off.com##.own
            ##.x{color:red}
            news.com#?#.y:-abp-has(a)
            ##.z:-abp-contains(b)
            """);
        bool Hides(string site, string selector) => rules.HidingStyle($"https://{site}/").Split(',', '{', '\n').Contains(selector);
        Assert.True(Hides("a.com", ".ad") && Hides("a.com", "#top") && Hides("a.com", "div[id^=\"ad-\"]"));
        Assert.True(Hides("www.news.com", ".promo") && !Hides("m.news.com", ".promo") && !Hides("a.com", ".promo"));
        Assert.True(Hides("a.com", ".side") && !Hides("www.blog.com", ".side"));
        Assert.True(!Hides("shop.com", ".ad") && Hides("shop.com", "#top"));
        Assert.True(!Hides("quiet.com", ".ad") && Hides("quiet.com", ".own"));
        Assert.Equal("", rules.HidingStyle("https://off.com/"));
        var all = rules.HidingStyle("https://news.com/");
        Assert.DoesNotContain("color", all);
        Assert.DoesNotContain("abp", all);
    }

    [Theory]
    [InlineData("a.b.example.co.uk", "example.co.uk")]
    [InlineData("www.example.com", "example.com")]
    [InlineData("x.me.github.io", "me.github.io")]
    [InlineData("t.co", "t.co")]
    [InlineData("192.168.1.1", "192.168.1.1")]
    [InlineData("", "")]
    public void Sites(string host, string site) => Assert.Equal(site, Hosts.Site(host));

    [Fact]
    public void HostsOfAddresses()
    {
        Assert.Equal("[::1]", Hosts.Of("http://[::1]:80/a"));
        Assert.Equal("", Hosts.Of("about:blank"));
        Assert.Equal("a.com", Hosts.Of("https://A.com.:443?x"));
    }

    [Fact]
    public void TheListsOfTheApp()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cactus-no-lists");
        using var client = new HttpClient();
        var watch = Stopwatch.StartNew();
        var loaded = new FilterStore(folder, client).Load([], "");
        var rules = loaded.Rules;
        output.WriteLine($"{rules.Count} rules in {watch.ElapsedMilliseconds} ms");
        Assert.True(rules.Count > 100_000);
        Assert.True(loaded.Date.Year >= 2026);

        string[] blocked =
        [
            "https://securepubads.g.doubleclick.net/tag/js/gpt.js", "https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js",
            "https://www.google-analytics.com/analytics.js", "https://static.criteo.net/js/ld/publishertag.js",
            "https://sb.scorecardresearch.com/beacon.js", "https://cdn.taboola.com/libtrc/news/loader.js"
        ];
        string[] allowed =
        [
            "https://www.news.com/main.js", "https://code.jquery.com/jquery-3.7.1.min.js",
            "https://cdnjs.cloudflare.com/ajax/libs/react/18.2.0/umd/react.production.min.js",
            "https://accounts.google.com/gsi/client", "https://apis.google.com/js/api.js", "https://www.gstatic.com/_/mss/x.js"
        ];
        Assert.All(blocked, url => Assert.True(rules.Blocks(url, Page, RequestKind.Script), url));
        Assert.All(allowed, url => Assert.False(rules.Blocks(url, Page, RequestKind.Script), url));
        Assert.True(rules.BlocksPopup("https://adzerk.net/x", Page));

        var style = rules.HidingStyle(Page);
        Assert.True(style.Length > 200_000);
        Assert.Contains(".adsense728", style);
        output.WriteLine($"Style of {style.Length} characters");

        watch.Restart();
        for (var i = 0; i < 1000; i++)
        {
            foreach (var url in blocked.Concat(allowed)) rules.Blocks(url, Page, RequestKind.Script);
        }
        output.WriteLine($"{watch.Elapsed.TotalMicroseconds / 12_000:F1} µs per request");
    }
}

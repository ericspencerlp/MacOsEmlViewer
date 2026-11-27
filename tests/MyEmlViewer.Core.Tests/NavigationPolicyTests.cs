using MyEmlViewer.Core.Navigation;

namespace MyEmlViewer.Core.Tests;

public class NavigationPolicyTests
{
    const string Page = "http://emlviewer.example/view-1.html";
    const string NextPage = "http://emlviewer.example/view-2.html";

    static NavigationDecision Decide(string url, string? expected = null) =>
        NavigationPolicy.Decide(url, Page, expected);

    [TestCase("https://example.com/a?b=c")]
    [TestCase("http://example.com")]
    [TestCase("mailto:someone@example.com")]
    public void Links_open_externally(string url)
    {
        Assert.That(Decide(url), Is.EqualTo(new NavigationDecision(NavigationAction.OpenExternal, url)));
    }

    [Test]
    public void Copy_and_open_actions_from_the_page_script()
    {
        var target = "https://example.com/x?y=1&z=2";
        var encoded = Uri.EscapeDataString(target);

        Assert.That(Decide("emlviewer://copy?u=" + encoded), Is.EqualTo(new NavigationDecision(NavigationAction.CopyLink, target)));
        Assert.That(Decide("emlviewer://open?u=" + encoded), Is.EqualTo(new NavigationDecision(NavigationAction.OpenExternal, target)));
        Assert.That(Decide("emlviewer://open?u=" + Uri.EscapeDataString("javascript:alert(1)")).Action, Is.EqualTo(NavigationAction.Block));
        Assert.That(Decide("emlviewer://delete?u=" + encoded).Action, Is.EqualTo(NavigationAction.Block));
    }

    [Test]
    public void Dropped_eml_files_are_opened()
    {
        var decision = NavigationPolicy.Decide("file:///Users/eric/Mail%20Exports/Hello.EML", null, null);
        Assert.That(decision.Action, Is.EqualTo(NavigationAction.OpenEmlFile));
        Assert.That(decision.Argument, Does.EndWith("Hello.EML"));
        Assert.That(decision.Argument, Does.Contain("Mail Exports"));
    }

    [Test]
    public void Only_the_expected_page_loads()
    {
        Assert.That(Decide(NextPage, expected: NextPage).Action, Is.EqualTo(NavigationAction.Allow));
        Assert.That(Decide(Page, expected: NextPage).Action, Is.EqualTo(NavigationAction.Block), "a stale load is not allowed");
        Assert.That(Decide("http://emlviewer.example/relative/link.html").Action, Is.EqualTo(NavigationAction.Block));
    }

    [Test]
    public void Fragment_jumps_within_the_page_are_allowed_but_reloads_are_not()
    {
        Assert.That(Decide(Page + "#section").Action, Is.EqualTo(NavigationAction.Allow));
        Assert.That(Decide(Page).Action, Is.EqualTo(NavigationAction.Block), "e.g. <a href=\"\">");
    }

    [Test]
    public void Mac_pages_use_a_file_base_url()
    {
        const string page = "file:///Applications/My%20Eml%20Viewer.app/view-1/";
        Assert.That(NavigationPolicy.Decide(page, null, page).Action, Is.EqualTo(NavigationAction.Allow));
        Assert.That(NavigationPolicy.Decide(page, page, null).Action, Is.EqualTo(NavigationAction.Block), "href=\"\" once loaded");
        Assert.That(NavigationPolicy.Decide(page + "#top", page, null).Action, Is.EqualTo(NavigationAction.Allow));
        Assert.That(NavigationPolicy.Decide("file:///Applications/My%20Eml%20Viewer.app/view-1/other.html", page, null).Action, Is.EqualTo(NavigationAction.Block));
    }

    [Test]
    public void IsSameDocument_ignores_fragment_escaping_and_http_upgrade()
    {
        Assert.That(NavigationPolicy.IsSameDocument("https://emlviewer.example/view-1.html#x", Page), Is.True);
        Assert.That(NavigationPolicy.IsSameDocument("file:///A%20B/", "file:///A B/"), Is.True);
        Assert.That(NavigationPolicy.IsSameDocument(NextPage, Page), Is.False);
        Assert.That(NavigationPolicy.IsSameDocument("file://emlviewer.example/view-1.html", Page), Is.False);
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("tel:+15555550100")]
    [TestCase("cid:part1@example.com")]
    [TestCase("data:text/html,hi")]
    [TestCase("file:///C:/Windows/win.ini")]
    [TestCase("file://attacker/share/x.png")]
    [TestCase("https://appdir/relative/link.html")]
    [TestCase("about:srcdoc")]
    [TestCase("not a url")]
    [TestCase("")]
    public void Everything_else_is_blocked(string url)
    {
        Assert.That(Decide(url).Action, Is.EqualTo(NavigationAction.Block));
    }

    [Test]
    public void About_blank_is_allowed()
    {
        Assert.That(Decide("about:blank").Action, Is.EqualTo(NavigationAction.Allow));
    }
}

using System;
using Microsoft.Web.WebView2.Core;

namespace MuseDesktop;

/// <summary>
/// Shared WebView2 hardening for the main window and the bridge-owned
/// Adobe Express window.
/// </summary>
internal static class WebGuard
{
    // Pages loaded here are third-party web content. They get no devtools,
    // no host objects (so no .NET object is reachable from page script) and
    // no postMessage channel into the app.
    public static void Harden(CoreWebView2 core)
    {
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;

        // A link must not take the window to the local file system or FTP.
        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeFile || uri.Scheme == Uri.UriSchemeFtp))
            {
                e.Cancel = true;
            }
        };
    }

    /// <summary>Only http(s) links may be opened in place of a new window.</summary>
    public static bool IsWebUri(string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) &&
        (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private static readonly string[] AdobeDomains = { "adobe.com", "adobelogin.com", "adobe.io" };

    /// <summary>
    /// /express/eval runs caller-supplied JavaScript with the signed-in Adobe
    /// session, so it is only allowed while the window is on an Adobe https
    /// page. If a link has taken the window elsewhere, eval is refused.
    /// </summary>
    public static bool IsAdobePage(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        var host = u.Host.ToLowerInvariant();
        foreach (var domain in AdobeDomains)
        {
            if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}

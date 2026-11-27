using System.Security.Cryptography;
using System.Text;

namespace MyEmlViewer.Core.Rendering;

/// <summary>Wraps body content in the page shown by the WebView: CSP, link highlighting and the hover "Copy / Open" chip.</summary>
internal static class PageTemplate
{
    /// <summary>Scheme used by the page script to talk to the app (the app cancels these navigations).</summary>
    public const string ActionScheme = "emlviewer";

    // Only our own script (by nonce) may run; e-mail scripts, inline handlers, frames, plug-ins and
    // form posts are blocked. Remote images/styles/fonts are allowed, as in a normal mail client.
    const string CspTemplate =
        "default-src 'none'; img-src * data: blob:; media-src * data: blob:; style-src * 'unsafe-inline'; " +
        "font-src * data:; script-src 'nonce-{0}'; form-action 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'";

    const string Css = """
        /* A tint layered over (not replacing) the link's own background, so styled buttons keep their look. */
        a.eml-link {
          background-image: linear-gradient(rgba(255, 212, 0, .26), rgba(255, 212, 0, .26)) !important;
          box-shadow: 0 0 0 1.5px rgba(232, 168, 0, .8) !important;
          border-radius: 3px !important;
          text-decoration: underline !important;
          cursor: pointer !important;
        }
        a.eml-link:hover { box-shadow: 0 0 0 2.5px rgba(232, 160, 0, 1) !important; }
        a.eml-link img { outline: 2px solid rgba(240, 180, 0, .9) !important; outline-offset: -2px; }
        #eml-chip {
          all: initial; position: fixed; z-index: 2147483647; display: none; align-items: center; gap: 6px;
          max-width: min(640px, calc(100vw - 16px)); box-sizing: border-box; padding: 4px 4px 4px 10px;
          border-radius: 8px; background: #1f2328; color: #f3f4f6; box-shadow: 0 6px 20px rgba(0, 0, 0, .28);
          font: 12px/1.4 -apple-system, BlinkMacSystemFont, "Segoe UI", system-ui, sans-serif;
        }
        #eml-chip .eml-u {
          all: initial; font: inherit; color: inherit; min-width: 0; flex: 1 1 auto;
          overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
        }
        #eml-chip button {
          all: initial; flex: none; font: inherit; font-weight: 600; color: #fff; background: #2563eb;
          padding: 3px 10px; border-radius: 6px; cursor: pointer;
        }
        #eml-chip button:hover { background: #1d4ed8; }
        #eml-chip button.eml-secondary { background: rgba(255, 255, 255, .14); }
        #eml-chip button.eml-secondary:hover { background: rgba(255, 255, 255, .24); }
        """;

    const string PlainCss = """
        html, body { margin: 0; }
        body.eml-plain { background: #ffffff; color: #1f2328; padding: 18px 22px 28px; }
        pre.eml-text {
          margin: 0; white-space: pre-wrap; overflow-wrap: anywhere; tab-size: 4;
          font: 14px/1.6 -apple-system, BlinkMacSystemFont, "Segoe UI", system-ui, sans-serif;
        }
        body.eml-source pre.eml-text { font: 12.5px/1.55 ui-monospace, SFMono-Regular, Menlo, Consolas, "Liberation Mono", monospace; }
        @media (prefers-color-scheme: dark) {
          body.eml-plain { background: #1e2125; color: #e6e8eb; }
          body.eml-plain a.eml-link { color: #9cc3ff !important; background-image: linear-gradient(rgba(255, 212, 0, .16), rgba(255, 212, 0, .16)) !important; }
        }
        """;

    const string Script = """
        (function () {
          'use strict';
          var chip = document.createElement('div');
          chip.id = 'eml-chip';
          var label = document.createElement('span'); label.className = 'eml-u';
          var copy = document.createElement('button'); copy.type = 'button'; copy.textContent = 'Copy';
          var open = document.createElement('button'); open.type = 'button'; open.className = 'eml-secondary'; open.textContent = 'Open';
          chip.appendChild(label); chip.appendChild(copy); chip.appendChild(open);
          (document.body || document.documentElement).appendChild(chip);

          var current = null, hideTimer = 0, resetTimer = 0;

          function place(a) {
            var rects = a.getClientRects();
            var r = rects.length ? rects[rects.length - 1] : a.getBoundingClientRect();
            chip.style.display = 'flex';
            var w = chip.offsetWidth, h = chip.offsetHeight;
            var x = Math.max(8, Math.min(r.left, window.innerWidth - w - 8));
            var y = r.bottom + 6;
            if (y + h > window.innerHeight - 8) y = Math.max(8, r.top - h - 6);
            chip.style.left = x + 'px';
            chip.style.top = y + 'px';
          }
          function show(a) {
            current = a;
            label.textContent = a.href;
            label.title = a.href;
            copy.textContent = 'Copy';
            place(a);
          }
          function hide() { chip.style.display = 'none'; current = null; }
          function scheduleHide() { clearTimeout(hideTimer); hideTimer = setTimeout(hide, 450); }
          function send(action) {
            if (current) location.href = 'emlviewer://' + action + '?u=' + encodeURIComponent(current.href);
          }

          document.addEventListener('mouseover', function (e) {
            var t = e.target;
            if (chip.contains(t)) { clearTimeout(hideTimer); return; }
            var a = t && t.closest ? t.closest('a.eml-link') : null;
            if (a) { clearTimeout(hideTimer); if (a !== current) show(a); }
            else if (current) scheduleHide();
          }, true);
          chip.addEventListener('mouseleave', scheduleHide);
          copy.addEventListener('click', function (e) {
            e.preventDefault(); e.stopPropagation();
            send('copy');
            copy.textContent = 'Copied ✓';
            clearTimeout(resetTimer);
            resetTimer = setTimeout(function () { copy.textContent = 'Copy'; }, 1500);
          });
          open.addEventListener('click', function (e) {
            e.preventDefault(); e.stopPropagation();
            send('open');
            hide();
          });
          window.addEventListener('scroll', hide, true);
          window.addEventListener('blur', hide);
        })();
        """;

    /// <summary>The e-mail's own (sanitized) HTML with our head content and script added.</summary>
    public static string EmailPage(string bodyHtml, string? docType)
    {
        var nonce = NewNonce();
        var sb = new StringBuilder(bodyHtml.Length + Css.Length + Script.Length + 1024);

        // Keep the message's doctype (or lack of one) so it renders in the mode it was authored for.
        // Elements before the message's <html> tag are hoisted into <head> by the HTML parser.
        if (docType is not null)
            sb.Append(docType).Append('\n');
        AppendHead(sb, nonce, colorScheme: "light", Css);
        sb.Append(bodyHtml);
        AppendScript(sb, nonce);
        return sb.ToString();
    }

    /// <summary>A page for plain text (already HTML-encoded and linkified).</summary>
    public static string TextPage(string encodedText, bool monospace)
    {
        var nonce = NewNonce();
        var sb = new StringBuilder(encodedText.Length + Css.Length + PlainCss.Length + Script.Length + 1024);
        sb.Append("<!DOCTYPE html>\n<html><head>");
        AppendHead(sb, nonce, colorScheme: "light dark", Css + PlainCss);
        sb.Append("</head><body class=\"eml-plain").Append(monospace ? " eml-source" : "").Append("\"><pre class=\"eml-text\">");
        sb.Append(encodedText);
        sb.Append("</pre>");
        AppendScript(sb, nonce);
        sb.Append("</body></html>");
        return sb.ToString();
    }

    static void AppendHead(StringBuilder sb, string nonce, string colorScheme, string css)
    {
        sb.Append("<meta charset=\"utf-8\">");
        sb.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"").Append(string.Format(CspTemplate, nonce)).Append("\">");
        sb.Append("<meta name=\"referrer\" content=\"no-referrer\">");
        sb.Append("<meta name=\"color-scheme\" content=\"").Append(colorScheme).Append("\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<style>").Append(css).Append("</style>\n");
    }

    static void AppendScript(StringBuilder sb, string nonce) =>
        sb.Append("\n<script nonce=\"").Append(nonce).Append("\">").Append(Script).Append("</script>");

    static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
}

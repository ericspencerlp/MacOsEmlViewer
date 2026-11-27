# EML Viewer

A small .NET 10 MAUI desktop app (macOS via Mac Catalyst, and Windows) for reading `.eml` files.

- **Open** a file with the Open button / ⌘O / Ctrl+O, or **drag and drop** it onto the window.
  The Open dialog always starts in the folder you last opened a file from.
- **Recent** list of the last 20 messages that opened successfully (invalid files never get in). Right-click a row to copy its path or remove it.
- **HTML / Text / Source** views (⌘1-3 / Ctrl+1-3). Text view uses the message's plain-text part; for HTML-only
  messages it converts the HTML and keeps every link target visible (`Click here <https://…>`).
  Source shows the raw message: all headers and MIME parts.
- **Links** are highlighted in the HTML and Text views. Click one to open it in your default browser.
  Hover one for a small **Copy / Open** chip showing the real target. The **Links panel** (⌘L / Ctrl+L) lists every
  link in the current view, with Copy, Open and Copy all.
- **Attachments** are shown as chips under the headers, each with Save…. Attached messages (`message/rfc822`) and
  Outlook `winmail.dat` contents are included.
- Light and dark mode follow the system.

## Build and run

Requirements: the .NET 10 SDK with the MAUI workload (`dotnet workload install maui`). On a Mac you also need Xcode.

```bash
# macOS
dotnet build src/MyEmlViewer -t:Run -f net10.0-maccatalyst

# Windows (unpackaged, so it runs straight from the build output)
dotnet build src/MyEmlViewer -t:Run -f net10.0-windows10.0.19041.0

# Core library tests (any OS)
dotnet test tests/MyEmlViewer.Core.Tests
```

Or open `MyEmlViewer.slnx` in Rider or Visual Studio. The app project builds only the target for the OS you're on, so a Mac doesn't need the Windows workload and the reverse is also true.

`samples/` has test messages: HTML + text with an inline image and a PDF, plain text only, HTML only,
attachments with an attached message, and a non-email `.eml` that should be rejected.

## Layout

```
src/MyEmlViewer.Core/        net10.0 class library: no UI, fully unit-tested
  EmlDocument.cs             parsing (MimeKitLite), attachments, inline cid: parts, validity check
  Rendering/                 HtmlBodyProcessor (sanitize + linkify), HtmlToPlainText, UrlFinder,
                             ViewRenderer + PageTemplate (the page the WebView shows)
  Navigation/                NavigationPolicy: what each WebView navigation is allowed to do
  History/                   AppStateStore: recent files, last folder, preferred view (JSON)
src/MyEmlViewer/             the MAUI app
  MainPage.xaml(.cs)         the single window; ViewModels/MainViewModel.cs holds the state
  Services/                  IFileDialogService, AppPaths
  Platforms/Windows/         COM file dialogs, drop reading, WebView2 setup, Ctrl shortcuts
  Platforms/MacCatalyst/     UIDocumentPicker dialogs, drop reading, WKWebView setup
tests/MyEmlViewer.Core.Tests NUnit tests for the Core library
```

## Design notes

**Dependencies.** The only package is **MimeKitLite** (MIT). It is MimeKit without the S/MIME/PGP stack and its
BouncyCastle dependency. MIME parsing is where hand-rolling would cost the most: transfer encodings, charsets,
RFC 2047/2231 headers and TNEF. MimeKitLite also provides the HTML tokenizer the sanitizer uses. There's no MVVM
toolkit or CommunityToolkit; the app needs one small `INotifyPropertyChanged` base and MAUI's own `Command`.

**Showing untrusted HTML safely.** Every navigation in the body WebView either opens the system browser or is
blocked, so nothing in a message may navigate by itself. There are two layers:
1. `HtmlBodyProcessor` removes scripts, frames, plug-ins, forms, `<meta>`/`<base>`, `on*` handlers,
   `javascript:` URLs and `target`/`ping` attributes. It also rewrites `//host` and `\\host` references to `https://`.
2. The page carries a Content-Security-Policy that only allows our own nonce'd script, which runs the hover chip.

Remote images and styles still load, as in a normal mail client.

**Links → app.** Clicking a link starts a WebView navigation, which `MainPage` cancels before handing the URL
to `Launcher`. The hover chip asks the app to copy or open a link by navigating to `emlviewer://copy?u=…`, which the app
also cancels and handles. This works the same way with WebView2 and WKWebView, and needs no JS bridge.

**Windows specifics.**
- MAUI shows `HtmlWebViewSource` through WebView2's `NavigateToString`, which is limited to 2 MB. That is easy to
  exceed once inline images are embedded. So each page is written to a per-process cache folder and served from
  `http://emlviewer.example/`, a WebView2 virtual host mapped to that folder.
- WinRT's `FileOpenPicker` can't start in an arbitrary folder, so the Open and Save dialogs use the shell's
  `IFileOpenDialog`/`IFileSaveDialog` (`SetFolder`) through COM interop. That needs built-in COM, so don't turn on
  trimming or NativeAOT without revisiting it.
- A file dropped straight onto the message body is handled by WebView2, which tries to navigate to it. The
  navigation policy turns that into "open this .eml".

**Mac specifics.**
- **App Sandbox is off** (`Platforms/MacCatalyst/Entitlements.plist`). A sandboxed app can only reopen a file in a
  later session through a security-scoped bookmark, so the Recent list and the remembered folder wouldn't work as
  plain paths. You only need the sandbox for the Mac App Store.
- Because the app isn't sandboxed, state lives in `~/Library/Application Support/com.myemlviewer.app/`. The
  `Info.plist` usage strings explain the macOS prompt that appears the first time a Recent file is reopened from
  Documents, Downloads or Desktop.
- WKWebView's own drop handling is removed, so files dropped on the body reach the window's drop handler.
  Messages dragged out of Mail have no file on disk; they are copied into the app's folder so they can appear
  under Recent.

## Status

The Core library builds and its tests pass (78). The MAUI app itself was written without access to the MAUI
workload, so it has **not been compiled or run yet**. It was checked line by line against the MAUI 10.0.110 and
.NET for Mac Catalyst binding sources, but expect to fix the odd compile error on the first build. These are the
things to try first on each platform:

- dragging a file from Finder or Explorer onto the body and onto the sidebar
- Ctrl+O and Ctrl+L while the body has focus (Windows)
- right-clicking a Recent row
- saving an attachment

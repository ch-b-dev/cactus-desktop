# Cactus Desktop

A lightweight, privacy-focused browser for Windows, made with C#, WPF and Microsoft WebView2. It belongs to [Cactus for Android](https://github.com/ch-b-dev/cactus) and shares its rules and look, but both apps are independent.

**[Download for Windows](https://github.com/ch-b-dev/cactus-desktop/releases/latest)** · [Website](https://ch-b-dev.github.io/cactus/#windows)

For Windows 10 (1809 or later) and 11, 64-bit. The installer isn't signed, so SmartScreen warns about it: choose **More info** and **Run anyway** if you trust this source.

**State: all 7 phases are built, version 0.8.0.** A start page with your own shortcuts and three wallpapers. Tabs, colored tab groups and several windows that come back after a restart or a crash, bookmarks with folders and a bookmarks bar, history, a list of downloads, private windows, themes, settings, blocking of ads, trackers and pop-ups, encrypted connections first, and permissions for sites. Tabs that nobody uses go to sleep, and there is an installer.

New in 0.8.0:

- **Find anything** (Ctrl+K): one box for tabs, bookmarks, history and commands.
- **Tabs on the left** (Ctrl+Shift+,): a list that can shrink to the logos.
- **Split view** (Ctrl+Shift+E): two tabs next to each other, with a line that you can move.
- **Reader** (F9): only the text and the pictures of an article.
- **Floating video** (F8): the video of a page in a small window above all others.
- **Screenshots**: a part of the page (Ctrl+Shift+S) or all of it, saved in `Pictures\Cactus`.
- **Send to phone**: a QR code with the address of the page.
- **Apps on the desktop**: a site with its own icon and window.
- **Mouse gestures**: hold the right button on a page and move. Left is back, right is forward, up and down are the previous and the next tab.
- **Mute a tab** (Ctrl+M), and **drag bookmarks** on the bookmarks bar.
- **Glass look**: the desktop shines through the bars. It is off until you turn it on in Settings.
- Downloads go on by themselves after the connection was gone.

Bookmarks and history from 0.8.0 can't be opened by older versions of Cactus.

## Build

You need Windows 10 or 11, the .NET 10 SDK and the WebView2 Runtime.

```
dotnet build Cactus.slnx
dotnet test --solution Cactus.slnx
dotnet publish src/Cactus.Desktop -c Release -r win-x64 --self-contained -o artifacts/Cactus
```

`powershell -ExecutionPolicy Bypass -File tools/make-installer.ps1` makes `artifacts/Cactus-Desktop-<version>-setup.exe`. It downloads the compiler of Inno Setup from nuget.org once, checks it and doesn't install it. The installer needs no administrator and installs for one Windows user. It isn't signed, so SmartScreen warns about it. Uninstalling keeps the browsing data unless the user chooses to delete it.

## Projects

- `Cactus.Core`: the rules for addresses, colors, zoom, the padlock, tabs and groups, bookmarks and downloads, plus the settings (JSON) and the database (SQLite). No Windows or WebView2 code.
- `Cactus.AdBlock`: filter lists, their rules and updates. No Windows or WebView2 code.
- `Cactus.Browser`: everything that touches WebView2.
- `Cactus.Desktop`: windows and view models.
- `Cactus.Tests`: unit tests, and tests that run the real engine against a local server.

## Privacy

- Browsing data is in `%LOCALAPPDATA%\Cactus Desktop`. Sign-ins survive a restart.
- Cactus itself sends no telemetry. WebView2 is made by Microsoft and sends diagnostic data to Microsoft according to the Windows privacy settings. Its crash reports are kept on the PC.
- This software includes Microsoft Defender SmartScreen, which warns about dangerous sites and downloads. It sends information about them to Microsoft.
- Cactus doesn't change its user agent. Google can refuse sign-in in browsers that are part of another app. Cactus says so and offers the main browser, and doesn't work around it.
- Open tabs, bookmarks, history and the list of downloads are saved in `browser.db` in the same folder. In Settings you can choose to start without the old tabs. Cleared history is overwritten in the file.
- Private windows share cookies and storage only with each other, in memory. All of it is gone when the last private window closes. They add nothing to the history or to the saved list of downloads. Downloaded files and bookmarks stay on the PC, and websites, the internet provider and the owner of the network can still see the activity.
- Programs that were downloaded are only shown in their folder, never started with one click. SmartScreen can hold a file back; "Review" opens the warning of Microsoft, where the user decides. Without a decision, the file is deleted when its window closes.
- Ads and trackers are blocked with EasyList and EasyPrivacy, plus lists and rules that the user adds. The lists come with the app. About once a week, Cactus downloads newer ones from easylist.to and from the addresses the user added. "Allow ads on this site" is saved in `settings.json`, except in private windows, where it is forgotten.
- WebView2 doesn't report WebSocket connections, so those can't be blocked. The tracking protection of Microsoft stays on as a second layer.
- Cactus never opens a page with a bad certificate, and has no button to go on anyway.
- Pages are opened with HTTPS, even if a link says HTTP. If a site has no working HTTPS, Cactus asks before it opens it without. The exception counts until the browser closes, in private windows until the last one closes. Addresses in the own network, addresses with a port, and forms that send data stay as they are.
- Camera, microphone, location, notifications and similar things need the consent of the user for each site. WebView2 keeps the decisions in its profile. They can be removed in the menu of the site and in Settings.
- The user can delete the data of one site, of Google, or of all sites. For that, Cactus goes through the names and domains of the cookies. It never reads, keeps or shows their values.
- Links to other apps are left to the question of WebView2, except for parts of Windows that attackers use, which are never opened.
- An installed Cactus can be chosen as the default browser, but only by the user in the Windows settings. Links from other programs open in a normal window, never in a private one. Only `http` and `https` are accepted, and nothing in a link can act as a command line option.
- Search suggestions send what the user types to the chosen search engine, without cookies. Private windows never do that, complete addresses aren't sent, and it can be switched off. Suggestions from bookmarks and history stay on the PC.
- The logos of shortcuts come from the sites themselves, also before the first visit: Cactus asks the site for its page and its logo, without cookies. Logos are saved only for shortcuts and bookmarks. Private windows show no shortcuts and no bookmarks bar, and add no logos.
- The QR code of "Send to phone" is made on the PC, and nothing is sent. The phone opens the page in the browser that it uses for links.
- The reader, screenshots and floating video work inside the page. Screenshots are only saved when the user asks for them, also in private windows.
- Mouse gestures follow the mouse only while a Cactus window is in use, and only the way with the right button down. Nothing of it is saved.
- For an app on the desktop, Cactus asks the site for its logo, and keeps the logo in `Apps` in its folder. The window shares cookies with normal windows, and shows the address as soon as it leaves the site. A deleted shortcut leaves its logo behind.
- An installed Cactus asks GitHub once a day for a new version, unless that is switched off, and only installs it when the user says so. It refuses an installer without a valid signature of the key in `AppUpdate.cs`, or with another version than announced.

## Development

- `Cactus.exe --data-folder=C:\some\folder` starts a completely separate browser, for example for tests.
- `Cactus.AdBlock` is the engine of Cactus for Android, rewritten in C#, and its tests came along. It doesn't know WebView2. `WebViewPage` asks it about every request, on the interface thread. A list file is only replaced by a complete new one.
- Cancelling a navigation can come too late: its request is often sent anyway. So `WebViewPage` also answers the request of a cancelled page itself. A test counts what reaches the server.
- Frames need two steps: cancelling their navigation keeps them empty, but the request still has to be answered with an error.
- WebView2 only reports about a download while the page that started it is alive. `TabHost` keeps such a page, hidden, after its tab was closed.
- The bookmarks file is the HTML format that Cactus for Android and other browsers read and write. The tables `history` and `bookmarks` have the same columns as on Android, plus `folderId`.
- A restored tab only starts its page when you open it.
- The database has version 3 since 0.8.0: bookmarks and folders have a `position`.
- When the connection breaks, the engine goes on by itself for a moment, and reports that as a new download while the old one claims to run forever. `DownloadService` joins them. After that the engine gives up, and `DownloadService` tries again with growing pauses, up to 25 times without progress.
- `PagesPanel` is the place of the pages, also for split view. A page is a window of its own, so whatever lies above it has to be a `Popup`, and `SnipView` takes the place of the page.
- `MouseWatcher` only acts when the page wants to open its menu. Sites that use the right button themselves open none.
- `Cactus.exe --app <address>` opens the window of an app. When nothing else is open, the saved windows wait until the user wants a normal one.
- The blur of `GlassWindow` uses a function of Windows that isn't documented.
- `ZXing.Net` is only used by the tests, to read the QR codes.
- The wallpapers are drawn by `Desert` with the shapes and colors of Cactus for Android. The colors are in `Wallpaper.cs`.
- `SiteIcons` only decodes PNG, ICO, JPEG and GIF files, up to 2048 pixels, and refuses white logos, because logos lie on white.
- `TabHost` puts hidden pages to sleep with `TrySuspendAsync` after the time chosen in Settings. Some pages wake up by themselves, so it looks again every 30 seconds. Pages with sound, downloads, an open question, or permission for notifications, camera or microphone stay awake.
- `tools/make-installer.ps1 -Test` makes an installer with other names, which doesn't touch an installed Cactus.
- The WebView2 control closes the whole window when a page closes itself. `WebViewPage.KeepWindowOpen` removes that private handler. After an update of the WebView2 package, run `TabHostTests` to see if it still works.
- `tools/make-icon.ps1` draws the app icon.
- For a release, run `tools/make-installer.ps1` and then `tools/sign-installer.sh <installer>`, and publish the `.exe` and the `.exe.sig` in a release with the tag `v<version>`. The private key isn't in this repository. Without it, installed copies can't be updated.

## Measured

On one Windows 10 PC. Start and memory of the start page are from version 0.7.2, the rest from 0.7.0. Other PCs and pages give other numbers.

- Start: the window appears after 1.2 to 1.4 seconds, and after about 5 seconds the first time after installing. Precompiled code made the start about 15% faster (median 1103 instead of 1297 ms).
- Memory with the start page: 249 to 256 MB in 7 processes, including WebView2.
- Six open news, video and other sites: about 1970 MB in RAM. With five of them asleep: about 1200 MB. The memory they reserve only falls by 10 to 20%.

## Licences of others

Made by ch-b_dev. The other works in the installer are listed in `installer/third-party.txt`.

EasyList and EasyPrivacy in `src/Cactus.AdBlock/Lists` are made by the [EasyList authors](https://easylist.to/) and used under the [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) licence. The copies are shortened: comments and rules that Cactus cannot use were removed.

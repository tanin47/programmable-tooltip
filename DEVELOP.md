Develop
========

How to build Programmable Tooltip from source and run its tests. Most of this page is about the Mac app in `mac-app/`; the Windows app in `windows-app/` is at the end, under [Windows app](#windows-app).


Requirements
-------------

* macOS 15 or later
* Xcode 27.2 or later (accept the license once with `sudo xcodebuild -license accept`)
* Ruby at `/usr/bin/ruby` (ships with macOS) for the UI tests


Build
------

Open `mac-app/Tip.xcodeproj` in Xcode and run the **debug** scheme. Or build from the command line:

```sh
cd mac-app
xcodebuild -scheme debug -skipPackagePluginValidation -skipMacroValidation build
```

`-skipPackagePluginValidation` is needed because [R.swift](https://github.com/mac-cain13/R.swift) runs as a Swift package build plugin. In Xcode, approve the plugin the first time it asks.

### Analytics

The app sends anonymous usage events to our self-hosted [Aptabase](https://aptabase.com) server at `https://atb.superintendent.app` only when it's built with an Aptabase app key. The key must be a self-hosted one (`A-SH-...`) from that server; Aptabase ignores the host for other keys and sends their events to its own cloud. Without one, analytics are off and nothing is sent. To build with a key, set the `APTABASE_APP_KEY` environment variable:

```sh
APTABASE_APP_KEY=A-SH-1234567890 xcodebuild -scheme debug -skipPackagePluginValidation -skipMacroValidation build
```

The key ends up in the app's `Info.plist` as `AptabaseAppKey`. Xcode only sees the variable when it's started from a shell where the variable is set; when building from the Xcode app, either launch Xcode that way, or pass the value as a build setting instead (`xcodebuild APTABASE_APP_KEY=A-SH-1234567890 ...`).

### Crash reporting

The app reports crashes and errors with [Sentry](https://github.com/getsentry/sentry-cocoa) only when it's built with a Sentry DSN. Without one, Sentry isn't started and nothing is sent. It works like the Aptabase key: set the `SENTRY_DSN` environment variable (or build setting), and it ends up in `Info.plist` as `SentryDSN`.

```sh
SENTRY_DSN=https://<key>@<host>/<project> xcodebuild -scheme debug -skipPackagePluginValidation -skipMacroValidation build
```

`TipAppDelegate.startCrashReporting()` sets Sentry up to send only crashes, errors and session counts: no performance tracing, no breadcrumbs, and no user or device name. Its `beforeSend` masks every error message with `CrashReportMasking`, the same way as the [Windows app](#crash-reporting-1): letters become `A`, `a`, `U` or `u`, digits `N`, and symbols and whitespace stay. Events are tagged with the environment `debug`, `app-store` or `direct`.

### Code signing

The project is set up with the maintainer's Apple team (`DEVELOPMENT_TEAM`). To build and run it yourself, either:

* select your own team under **Signing & Capabilities** for the `Tip` target (don't commit that change), or
* build without signing: add `CODE_SIGNING_ALLOWED=NO` to the `xcodebuild` command above.


### App Store and direct-download builds

The app ships in two ways, and the build configuration decides which one you get:

| Configuration | Scheme | For | Updates |
| --- | --- | --- | --- |
| `Debug` | `debug` | Development and tests | None |
| `Release` | `release` | The Mac App Store | By the App Store |
| `ReleaseDirect` | `release-direct` | The download on GitHub Releases | By itself, with [Sparkle](https://sparkle-project.org) |

The Mac App Store rejects apps that update themselves, so only `ReleaseDirect` contains Sparkle:

* **Code**: updater code goes inside `#if DIRECT_DISTRIBUTION` (see `Tip/App/AppUpdater.swift`).
* **Framework**: `Debug` and `Release` list Sparkle in `EXCLUDED_SOURCE_FILE_NAMES`, so they neither link nor embed it. `Sparkle.xcframework` there prevents linking, and `Sparkle.framework` prevents embedding; both are needed, or the app crashes at launch.
* **Info.plist**: the **Add Sparkle keys to Info.plist** build phase adds `SUPublicEDKey` (from the `SPARKLE_PUBLIC_ED_KEY` build setting, which only `ReleaseDirect` defines), `SUEnableInstallerLauncherService`, and `SUEnableAutomaticChecks`, which turns on automatic update checks from the first launch instead of Sparkle asking on the second. `AppUpdater` also turns them back on at every launch, and Settings has no switch for them, so they can't be turned off.
* **Entitlements**: `ReleaseDirect` uses `Tip/TipDirect.entitlements`, which lets the sandboxed app reach Sparkle's installer.

If you add a build configuration, decide which kind it is and copy all four. `release/verify-distribution.sh <app> <app-store|direct>` checks a built app, and CI runs it on both release builds.

A `ReleaseDirect` build that's only signed to run locally can't start: the hardened runtime refuses to load a framework that isn't signed by the same team. To try the updater, make a signed build with `SKIP_NOTARIZE=1 release/release-direct.sh arm64` (see [Release](#release)).


Test
-----

```sh
cd mac-app
xcodebuild -scheme debug -skipPackagePluginValidation -skipMacroValidation test
```

The UI tests launch the app and drive it on screen, so don't use the mouse or keyboard while they run.

**Your provider script is swapped out while the tests run.** The app only runs `~/Library/Application Scripts/tanin.tip/provider.script`, and the sandboxed test runner can't write there. So the **debug** scheme's Test pre-action (`mac-app/TipUITests/uitest_provider.sh install`):

1. moves your `provider.script` to `provider.script.uitest-backup`, and
2. installs `uitest_provider_dispatcher.sh` as `provider.script`.

Each test copies its own provider (`mac-app/TipUITests/*.rb`) into the test runner's container, and the dispatcher runs it. The Test post-action (`uitest_provider.sh restore`) puts your script back. If a run is interrupted, run this to restore it:

```sh
mac-app/TipUITests/uitest_provider.sh restore
```

The first time you run the tests from Xcode, macOS may ask whether Xcode can access data from other apps. Allow it, or the pre-action can't install the dispatcher and every test will show "No Tips".


Format and lint
----------------

The project uses Apple's [swift-format](https://github.com/swiftlang/swift-format), which ships with Xcode. Its configuration is `.swiftformat`. From the repository root:

```sh
# Fix formatting
xcrun swift-format format --configuration .swiftformat --recursive --in-place mac-app

# Check for lint errors (CI fails on any)
xcrun swift-format lint --configuration .swiftformat --recursive --strict mac-app
```


Continuous integration
-----------------------

The **mac-ci** workflow (`.github/workflows/mac-ci.yml`) runs on every pull request and every push to `main`:

* **Build and test (Mac)**: first runs the two swift-format commands above and fails if the code has lint errors or isn't formatted. Then it builds the app and runs the UI tests on GitHub's `xcode-27` macOS runner with Xcode 27.2. A failed test is retried once. If the tests fail, download the `TestResults` artifact and open it in Xcode to see what happened.
* **App Store and direct builds**: builds the `release` and `release-direct` schemes and checks that only the direct build contains Sparkle.

Two more workflows publish releases: one builds the Mac direct download and the Windows installers when a GitHub release is published, and one uploads the App Store build to TestFlight when you run it (see [Release](#release)).

When you move to a new Xcode version, update `XCODE_PATH` and `runs-on` in all three of these workflows: `mac-ci.yml`, `release.yml` and `publish-testflight.yml`.


Release
--------

Bump `CFBundleShortVersionString` and `CFBundleVersion` in `mac-app/Tip/Info.plist` first. Both builds use the same numbers. Sparkle compares `CFBundleVersion`, so it must go up with every release.

### Mac App Store

Push a tag `v<version>` (for example, `v4.0.0`; publishing the GitHub release for the direct download creates it), then run the **Publish to TestFlight** workflow (`.github/workflows/publish-testflight.yml`) from the Actions tab, selecting the tag or typing it in the **tag** field:

```sh
gh workflow run publish-testflight.yml -f tag=v4.0.0
```

The workflow runs `release/release-app-store.sh`, which archives the `release` scheme for Apple silicon and Intel, signs it for the App Store, and packages it as `ProgrammableTooltip.pkg`. The workflow then validates the package and uploads it to App Store Connect. Once Apple has processed it (usually 10 to 30 minutes), the build appears in TestFlight; submit it for review from App Store Connect.

App Store Connect accepts each build number only once per version, so the workflow builds with `<CFBundleVersion>.<run number>.<attempt>` (for example, `400.12.1`) instead of the plain `CFBundleVersion`. The direct download keeps the plain one. The workflow fails if the tag isn't `v` followed by the app's version.

To try it on your Mac without uploading anything, with the certificates below in your keychain:

```sh
cd mac-app
release/release-app-store.sh
```

#### Provisioning profile

The build is signed with the Mac App Store provisioning profile in `mac-app/release/AppStore.provisionprofile`. It isn't secret: it holds no private key, and every App Store build ships a copy of it. Profiles expire after a year. To replace it, make a **Mac App Store Connect** distribution profile for `tanin.tip` with the Mac App Distribution certificate under **Certificates, Identifiers & Profiles > Profiles** on the Apple Developer website, download it, and commit it in place of the old one.

#### Secrets

Besides `NOTARY_APPLE_ID`, `NOTARY_PASSWORD`, `APTABASE_APP_KEY` and `SENTRY_DSN` from the [direct download's secrets](#secrets-1), which it uses to upload and build in the same way, the workflow needs:

| Secret | What it is |
| --- | --- |
| `APP_STORE_CERTIFICATES_P12_BASE64` | The **3rd Party Mac Developer Application** and **3rd Party Mac Developer Installer** certificates (Apple Developer calls them Mac App Distribution and Mac Installer Distribution) with their private keys. Select both in Keychain Access, export them together as one `.p12` file, then `base64 -i certificates.p12 \| gh secret set APP_STORE_CERTIFICATES_P12_BASE64` |
| `APP_STORE_CERTIFICATES_PASSWORD` | The password you chose when exporting the `.p12` file |

### Direct download

Publish a GitHub release tagged `v<version>` (for example, `v4.0.0`):

```sh
gh release create v4.0.0 --title v4.0.0 --generate-notes
```

The **Release** workflow (`.github/workflows/release.yml`) then runs its `mac` jobs, which run `release/release-direct.sh` once for Apple silicon (`arm64`) and once for Intel (`x64`). Its `windows` jobs build the Windows installers at the same time (see [Windows release](#windows-release)). Each run archives the `release-direct` scheme for that architecture, signs it with Developer ID, notarizes it, and attaches two files to the release:

* `ProgrammableTooltip-<version>-<arch>.dmg`: a disk image with the app and a link to /Applications. Both the app and the disk image are notarized and stapled
* `appcast-<arch>.xml`: the feed that tells installed copies of that architecture about the new version, with the disk image's EdDSA signature

The workflow fails if the tag isn't `v` followed by the app's version. If a run fails, fix the cause and re-run it from the Actions tab; it replaces the files it already attached.

An installed copy reads `https://github.com/tanin47/tip/releases/latest/download/appcast-<arch>.xml`, so it only sees a release that is the latest one (not a draft or a pre-release) and has the files attached. Between publishing a release and the workflow finishing (about ten minutes), that URL doesn't exist, and **Check for Updates…** shows an error.

#### Secrets

The workflow needs these repository secrets (**Settings > Secrets and variables > Actions**, or `gh secret set <name>`):

| Secret | What it is |
| --- | --- |
| `DEVELOPER_ID_CERTIFICATE_P12_BASE64` | The **Developer ID Application** certificate and its private key. Export it from Keychain Access as a `.p12` file, then `base64 -i certificate.p12 \| gh secret set DEVELOPER_ID_CERTIFICATE_P12_BASE64` |
| `DEVELOPER_ID_CERTIFICATE_PASSWORD` | The password you chose when exporting the `.p12` file |
| `NOTARY_APPLE_ID` | The Apple ID to notarize with |
| `NOTARY_PASSWORD` | An [app-specific password](https://support.apple.com/102654) for that Apple ID |
| `SPARKLE_PRIVATE_KEY` | The private EdDSA key that signs updates. `generate_keys -x key.txt && gh secret set SPARKLE_PRIVATE_KEY < key.txt && rm key.txt` |
| `APTABASE_APP_KEY` | The analytics key (see [Analytics](#analytics)). Optional; without it the release sends no analytics |
| `SENTRY_DSN` | The crash reporting DSN (see [Crash reporting](#crash-reporting)). Optional; without it the release sends no crash reports |

The private EdDSA key lives in the login keychain of the Mac that generated it (the item is named "Private key for signing Sparkle updates"), and its public half is `SPARKLE_PUBLIC_ED_KEY` in the Xcode project. **Back it up**: without it, you can't publish an update that installed copies will accept. `generate_keys` is one of Sparkle's tools; after a build, it's in `SourcePackages/artifacts/sparkle/Sparkle/bin` in the derived data folder.

#### Building it on your Mac

To try a release build without publishing anything:

```sh
cd mac-app
SKIP_NOTARIZE=1 release/release-direct.sh arm64
```

It needs the Developer ID Application certificate and the private EdDSA key in your keychain, and writes the files to `mac-app/build/direct-arm64/dist`. Without `SKIP_NOTARIZE=1`, it also notarizes the app, using a keychain profile named `tip-notary` (`xcrun notarytool store-credentials tip-notary --apple-id <your Apple ID> --team-id <your team ID>`).

Debugging
----------

* Update the list of macOS Services after changing them in `Info.plist`: `/System/Library/CoreServices/pbs -update`
* See the list of macOS Services: `/System/Library/CoreServices/pbs -dump`
* See the UI tree in a UI test: `print(app.debugDescription)`, or print `.debugDescription` on any `XCUIElement` or `XCUIElementQuery`
* See the app's logs: open **Show log** from the menu bar icon, or open Console.app and filter by the `tanin.tip` subsystem


Windows app
------------

The Windows app is in `windows-app/`. It's a separate C# app (.NET 10 and WPF) that shares only the provider script contract with the Mac app. See [windows-app/README.md](windows-app/README.md) for what it does and how it differs from the Mac app.

| Project | Target | What's in it |
| --- | --- | --- |
| `src/Tip.Core` | `net10.0` | The provider script contract, finding and running the script, and turning its output into tips. No Windows APIs, so its tests run on any OS. |
| `src/Tip.App` | `net10.0-windows` | The tray icon, the global shortcut, reading the selection, and the tooltip window. |
| `tests/Tip.Core.Tests` | `net10.0` | Unit tests for `Tip.Core`, including runs of real Python and PowerShell provider scripts. |

### Requirements

* The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
* Python 3 on the `PATH`, for the tests
* Windows 10 (1809) or later to run the app. It builds on macOS and Linux too (`EnableWindowsTargeting`), but only runs on Windows. On a Mac, use a Windows 11 virtual machine, e.g. in Parallels or UTM.

### Build, test and format

```sh
cd windows-app
dotnet build
dotnet test
dotnet format              # or: dotnet format --verify-no-changes
```

The tests for the example script, `scripts/provider.ps1`, run only when `pwsh` or `powershell` is on the `PATH`; elsewhere they pass without running.

Warnings are errors (`Directory.Build.props`), as in CI.

### Run

On Windows, `dotnet run --project src/Tip.App`. The app has no window: look for its icon in the notification area. Select some text in any app and press `Ctrl+Shift+7`.

A Debug build never turns on starting at sign-in, or changes it, by itself; a Release build turns it on the first time it starts (when `%LOCALAPPDATA%\ProgrammableTooltip\settings.json` doesn't exist yet). Either can turn it on and off from **Settings**, which points the `Run` registry value at that build.

### Analytics

Like the Mac app, the Windows app sends anonymous usage events to `https://atb.superintendent.app` only when it's built with a self-hosted Aptabase app key (`A-SH-...`). Without one, analytics are off and nothing is sent; with any other kind of key, the app logs an error and sends nothing. Set the `APTABASE_APP_KEY` environment variable when building:

```powershell
$env:APTABASE_APP_KEY = 'A-SH-1234567890'
dotnet build
```

The key ends up in the app's assembly metadata as `AptabaseAppKey`. The [Release](#windows-release) workflow builds the installers with the `APTABASE_APP_KEY` secret.

Aptabase's .NET SDK needs .NET MAUI, so `Tip.Core/Analytics.cs` sends the events itself with Aptabase's API, the same way its SDKs do. It sends `tip_started`, and `tip_process_started`, `tip_process_succeeded` (with the number of tips) and `tip_process_failed` each time the provider script runs.

### Crash reporting

Like the Mac app, the Windows app reports crashes and errors with [Sentry's .NET SDK](https://github.com/getsentry/sentry-dotnet) only when it's built with a Sentry DSN, to whatever server the DSN names (Sentry, or a Sentry-compatible server such as GlitchTip). Set the `SENTRY_DSN` environment variable when building, as with the Aptabase key; it ends up in the assembly's metadata as `SentryDSN`. The [Release](#windows-release) workflow builds the installers with the `SENTRY_DSN` secret.

`CrashReportOptions` (in `Tip.Core`, so it's tested) sends only crashes, errors and session counts: no tracing, no breadcrumbs, and no user or computer name. Events are tagged with the environment `debug` or `direct`. Before a report is sent, every error message in it is masked, since a message can hold the selected text or a file path: an ASCII letter becomes `A` or `a`, a digit `N`, any other letter `U` or `u` (`u` for letters with no case, such as Thai), and symbols and whitespace stay. The exception's type and stack trace stay as they are. Besides what Sentry catches itself, an exception that reaches the WPF dispatcher is reported, and then ignored so the app keeps running.

### Installer

On Windows, with [Inno Setup](https://jrsoftware.org/isdl.php) 6.3 or later (`winget install JRSoftware.InnoSetup`):

```powershell
cd windows-app
installer/build-installer.ps1 -Arch x64     # or arm64
```

It publishes the app as one self-contained `.exe`, which needs no .NET installed, and packs it into `build/<arch>/dist/ProgrammableTooltip-<version>-<arch>-Setup.exe`. The version is the `Version` in `Directory.Build.props` unless you pass `-Version`. The installer (`installer/ProgrammableTooltip.iss`):

* Installs for the current user, without admin rights, in `%LOCALAPPDATA%\Programs\Programmable Tooltip`, and adds a Start menu entry.
* Closes a running Tip before it replaces it, and offers to start Tip at the end. Tip's first start turns on starting at sign-in.
* Has an uninstaller, under **Settings > Apps**, that stops Tip and removes it from the programs that start at sign-in. It leaves the settings and the provider script.

### Windows release

The [Release](#direct-download) workflow's `windows` jobs build the installer for `x64` and `arm64` from the release tag:

1. The version is the tag without its `v`, e.g. `5.3.0` for `v5.3.0`. The Windows app has no version of its own to match. The job fails if the tag isn't `v<major>.<minor>.<patch>`.
2. `installer/build-installer.ps1 -Sign` signs the app, the uninstaller and the installer with SSL.com's [CodeSignTool](https://www.ssl.com/guide/esigner-codesigntool-command-guide/), through `installer/sign.ps1`. CodeSignTool reports success even when signing fails, so the script checks what it prints and that Windows sees a valid signature.
3. The job checks the signatures again and makes the update feed, `appcast-windows-<arch>.xml`, with its signature, `appcast-windows-<arch>.xml.signature` (see [Windows updates](#windows-updates)).
4. It attaches `ProgrammableTooltip-<version>-<arch>-Setup.exe` and the feed to the release.

The installers are built with the `APTABASE_APP_KEY` and `SENTRY_DSN` secrets (see [Analytics](#analytics-1) and [Crash reporting](#crash-reporting-1)). Signing needs these repository secrets, the same as Superintendent's:

| Secret | What it is |
| --- | --- |
| `SSL_COM_USERNAME` | The SSL.com account that holds the code signing certificate |
| `SSL_COM_PASSWORD` | Its password |
| `SSL_COM_TOTP_SECRET` | The secret of the account's eSigner one-time passwords, so signing needs no prompt |

Signing the update feed needs the `NETSPARKLE_PRIVATE_KEY` secret (see [Windows updates](#windows-updates)).

To sign on your own PC, unpack CodeSignTool, set `CODESIGN_TOOL_DIR` to its folder and the three variables above, and add `-Sign`.

### Windows updates

The installers from the Release workflow update themselves with [NetSparkle](https://github.com/NetSparkleUpdater/NetSparkle), the .NET take on Sparkle. Only a build made with the `AUTO_UPDATE` environment variable set to `true` has the updater (`AppUpdater.cs`), which the workflow sets; a debug build, or an installer from a pull request, never replaces itself with the release.

* Tip checks `https://github.com/tanin47/programmable-tooltip/releases/latest/download/appcast-windows-<arch>.xml` a few seconds after it starts and then once a day, and when the person picks **Check for Updates…** from its menu. As on the Mac, the feed is only there for the latest release that isn't a draft or a pre-release. There's no switch for the automatic check.
* NetSparkle shows the release notes (the GitHub release's text) and offers to install, skip the version, or remind later. To install, it downloads the installer to `%LOCALAPPDATA%\ProgrammableTooltip\updates`, quits Tip, runs the installer with `/SILENT`, and starts Tip again.
* The feed and each installer are signed with an Ed25519 key. Tip has the public key (`PublicKey` in `AppUpdater.cs`, and `SPARKLE_PUBLIC_KEY` in `release.yml`) and refuses a feed or an installer that isn't signed with its private half, the `NETSPARKLE_PRIVATE_KEY` repository secret. It's a different key from the Mac's.
* Skipped versions and the time of the last check are in the registry, under `HKCU\Software\Tanin Na Nakorn\Programmable Tooltip`.

The private key is backed up in the login keychain of the Mac that made it, as the generic password **NetSparkle private key for Programmable Tooltip Windows updates**. **Keep it**: without it, you can't publish an update that installed copies will accept. To read it, `security find-generic-password -s "NetSparkle private key for Programmable Tooltip Windows updates" -w`.

To make a new key pair, which only copies installed after the change will accept, install the generator with `dotnet tool install --global NetSparkleUpdater.Tools.AppCastGenerator` and run `netsparkle-generate-appcast --generate-keys --key-path <folder>`. Put `NetSparkle_Ed25519.pub` in `AppUpdater.cs` and `release.yml`, and `gh secret set NETSPARKLE_PRIVATE_KEY < <folder>/NetSparkle_Ed25519.priv`.

To try an update, build an installer with `AUTO_UPDATE=true` and a lower version than the latest release (`installer/build-installer.ps1 -Arch x64 -Version 5.0.0`), install it, and pick **Check for Updates…**. Its log, under **Show log**, has NetSparkle's messages, which start with `Updates:`.

Use `-r win-arm64` for Windows on ARM.

### Continuous integration

The **windows-ci** workflow (`.github/workflows/windows-ci.yml`) builds, tests and checks formatting on `windows-latest` for every pull request and every push to `main`. It also builds the installers for x64 and ARM64 (see [Installer](#installer)) and uploads them as the `ProgrammableTooltip-windows` artifact, so a pull request can be tried without building it. They aren't signed, so Windows SmartScreen warns before running them.

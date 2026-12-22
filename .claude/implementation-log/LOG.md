# Implementation Log

The user set an autonomous overnight goal on 2026-10-06 ("make the decisions yourself from now on") and was away while every chunk below was built. The comprehension gate could not run during that time, so each chunk is recorded with its gate **pending**. Before any new implementation work starts, each pending gate must be cleared in order: the user explains the chunk in their own words, and the explanation is cross-referenced against the code.

---

## 2026-10-06 — Chunk 1: SiteBlockCore library

**Implemented:**
- `Sources/SiteBlockCore/DomainNormalizer.swift`, `Punycode.swift`, `DomainExpander.swift` turn typed text into a canonical site name and expand it into every host name to block.
- `Sources/SiteBlockCore/HostsFileEditor.swift` is a pure function that rewrites hosts-file text to contain exactly the managed section and no bypass lines.
- `Sources/SiteBlockCore/PasswordHasher.swift` uses PBKDF2-SHA256 with 210,000 rounds and a random salt.
- `Sources/SiteBlockCore/Engine.swift` holds all policy: commands, password lockout, countdowns driven by elapsed time.
- `Sources/SiteBlockCore/StateStore.swift`, `Models.swift`, `Protocol.swift`, `DaemonClient.swift`, `Formatting.swift`, `Paths.swift`.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-06 — Chunk 2: siteblockd daemon, watchdog and siteblock CLI

**Implemented:**
- `Sources/siteblockd/` contains the root daemon (socket server, hosts enforcement every 2 s, state self-repair), the watchdog mode, the launchd plist generator and the uninstaller.
- `Sources/siteblock/` contains the Terminal command, which talks to the daemon over `/var/run/siteblock.sock`.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-06 — Chunk 3: SiteBlock.app menu bar app

**Implemented:**
- `Sources/SiteBlockApp/` is a SwiftUI menu bar panel with these screens: setup, block list, unblock with password, countdown, banners, settings.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-07 — Chunk 4: Build, install and verification scripts

**Implemented:**
- `scripts/build.sh`, `scripts/install.sh`, `scripts/verify-install.sh`, `Install SiteBlock.command`, `Resources/Info.plist`.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-07 — Chunk 5: Hardening after code review

**Implemented:**
- A site cap of 500, setup limited to root or the console user, per-user connection limits, a 2 s socket timeout, and a socket created through umask.
- Hosts parsing that reads lines the way the macOS resolver does (NUL, trailing dot), and END markers that pair with the nearest BEGIN.
- Clearing of immutable flags, random temp names and an in-place write fallback in `HostsEnforcer`.
- The watchdog no longer stands down for a missing folder, and the uninstall boots out the watchdog first.
- Flood-controlled logging with newsyslog rotation.
- `scripts/dev-force-remove.sh` was removed.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-07 — Chunk 6: Private Relay guard, system-name guard, launchctl enable

**Implemented:**
- `Sources/SiteBlockCore/Engine.swift`: `hostsToWrite` adds `mask.icloud.com` and `mask-h2.icloud.com` while any site is blocked. This is Apple's documented signal that turns iCloud Private Relay off, so Safari's lookups go through `/etc/hosts`.
- `Sources/SiteBlockCore/HostsFileEditor.swift`: never writes `localhost`, `broadcasthost`, or names ending in `.local` or `.localhost`.
- `Sources/siteblockd/LaunchdGuard.swift`: runs `launchctl enable` before re-bootstrapping a job.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-07 — Chunk 7: Countdown catch-up before commands; core extraction

**Implemented:**
- `Sources/siteblockd/DaemonRuntime.swift`: every command first advances all countdowns using the shared clock reading. Before this, a countdown started between two ticks could finish up to one tick (2 s) early.
- `Sources/SiteBlockCore/ConnectionLimiter.swift` and `UninstallRule.swift` were moved out of the daemon so unit tests can reach them.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-11 — Chunk 8: Chrome URLBlocklist policy; named-pipe safety

**Implemented:**
- `Sources/SiteBlockCore/ChromePolicy.swift` and `Sources/siteblockd/ChromePolicyEnforcer.swift` write the blocked sites into Chrome's mandatory `URLBlocklist` in `/Library/Managed Preferences/com.google.Chrome.plist` and `/Library/Managed Preferences/<console user>/com.google.Chrome.plist`, repaired every pass. This was the fix for a Chrome window started with `--proxy-server=socks5://127.0.0.1:1080`, which resolved names through an SSH tunnel and bypassed `/etc/hosts`.
- The list is shortened to covering parent domains, staying under Chrome's 1,000-entry limit.
- `HostsEnforcer` and `ChromePolicyEnforcer` open their files with `O_NONBLOCK`, so a named pipe planted at either path can no longer freeze the daemon.
- Verified on the live system: headless Chrome with a blank profile gets `ERR_BLOCKED_BY_ADMINISTRATOR` for youtube.com, both directly and through the SOCKS proxy.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-13 — Chunk 9: Tab watcher for in-page switches; idle panel redraw fix

**Implemented:**
- `Sources/SiteBlockCore/TabRuleMatcher.swift`: decides whether a tab address falls under a path rule, the same way the browsers' block lists do (http/https only, the rule's site or a subdomain, a case-sensitive path prefix; hosts holding `/ ? # @ :` or whitespace after decoding are refused).
- `Sources/SiteBlockCore/TabReloadDecider.swift`: remembers which tab was reloaded at which address, so each tab is reloaded once per arrival on a blocked part and never in a loop; a repeated tab id is handled by its first appearance.
- `Sources/SiteBlockApp/ChromiumTabs.swift`: Apple Events to each Chrome, Edge and Brave process by process id (read window ids, tab ids and addresses; re-read one tab; reload one tab; check the Automation permission).
- `Sources/SiteBlockApp/TabWatcher.swift`: every 0.5 s while a path rule exists, reads the tabs, reloads the ones that moved onto a blocked part without loading, holds an App Nap activity while rules exist, and reports browsers that refused permission.
- `StatusModel.swift`, `BannersView.swift`, `Resources/Info.plist`: rules fed to the watcher, a permission banner, and the Automation usage text.
- `StatusModel.applyStatus`: an answer identical to the shown snapshot is not re-published (idle open panel went from about 5% CPU to 0%).
- Tests: TabRuleMatcherTests, TabReloadDeciderTests; integration log-count waits that fixed the flaky PrivateRelay test; CI annotations for failed tests.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-22 — Windows: guard hardening, and the Windows workflow green end to end

**Implemented:**
- Guards (`windows/src/SiteBlock.Service`): hosts takeover with the take-ownership privilege and owner-then-access-list order; an unreadable hosts file is never treated as empty; a byte-preserving read and write of the hosts file; a re-read before each write so a concurrent save is not lost; a whole-folder program restore; service type, account and dependency repair read from the registry; folder owners and per-file access lists of the state files; a capped, path-checked tray app restart.
- Service and pipe: a connection slot is freed before the reply is written; the 2-second request limit counts from accept; at most 4 hang-up waits per account; the DNS guard takes only adapters with TCP/IP settings of their own; sandbox reads with full file sharing.
- Updater: the elevated script sets PSModulePath to Windows PowerShell's own folders (it failed with "Get-FileHash not recognized").
- Tray app: Chrome 155's reload button offers no UI Automation Invoke, so it is pressed through MSAA (hit test at its centre, role and position checks, default action); a failed reload is retried 5 s later, at most 3 tries per address; the tab reader logs counts and control names only.
- Tests and CI: the e2e checks were corrected (lockout wording, lookup rule on Windows, tray app found by session and path, real page instead of about:blank) and report raw details on the public run page; flaky timing bounds were replaced with order checks or design-based margins; 98 new tests, audited (20 mutants, 17 killed, none a source bug) and tightened in one fix round.
- Result: GitHub's Windows run green four times in a row (109f00e, 0773b54, 368c397, b726562): all test projects, the package, and 27/27 end-to-end checks.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-25 — Family DNS: CleanBrowsing Family, chosen in one built-in providers file

**Implemented:**
- `Sources/SiteBlockCore/FamilyDNSProviders.json` lists the known family DNS services (CleanBrowsing Family Filter, Cloudflare for Families, AdGuard DNS Family Protection) and names the active one, `cleanbrowsing-family`. The Mac embeds it in SiteBlockCore and the Windows build embeds the same file in SiteBlock.Core, so switching means changing `active` and releasing; nothing on the installed computer can change it.
- Both parsers check the same rules: ids not empty or repeated, `active` names a provider, two IPv4 and two IPv6 addresses each in standard form. Windows also rejects a file that is not a JSON object and an address with a zone index.
- The DNS enforcers treat any known provider's list as family servers, so after a switch a service on the previous provider is moved to the new one and keeps its real original; the reachability probe checks the active provider's IPv4 pair. On Windows an adapter is given only the address families it has.
- Tests: 44 new tests on both platforms, audited (17 mutants, 14 killed; the two real survivors were closed in one fix round and confirmed killed). Mac 1393 tests pass; Windows core 210 pass.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-25 — Releases numbered by hand, published only when the number goes up

**Implemented:**
- The build number is a checked-in release number: `siteBlockBuildNumber` in `Sources/SiteBlockCore/Models.swift` (Mac) and `SiteBlockBuildNumber` in `windows/version.props` (Windows), both starting at 94, the build already published. The commit-count scripts and generated files are gone, and the workflows check out only the newest commit.
- `scripts/release-check.sh` and `windows/scripts/release-check.ps1` compare a new version file with the published one: `release` when higher, `skip` when equal, an error when lower or when either file has no top-level `build` holding a JSON whole number of 0 or more. Each workflow's "Decide whether this is a release" step downloads the published file and runs the check; every publishing step runs only on `release`, so an ordinary push is built and tested but not published, and windows-latest keeps the last release's files.
- Tests: the commit-count tests were replaced; the release checks, package scripts, version formula and both workflows' decide and publish steps are tested, the steps run for real against a stand-in `gh`. Audited (20 mutants, 15 killed); the fix round closed the gaps, and the two fail-open mutants were confirmed killed. Mac 1403 tests pass; Windows release tests 99 pass.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-26 — Universal Mac programs for Apple chips and Intel, and an installer that refuses early

**Implemented:**
- Cause: a Mac with an Intel processor ran the installer for 1.2.43, whose programs held only Apple-chip code; step 5, the first step that runs siteblockd, failed with "Bad CPU type in executable". On an Apple chip the same programs run even from a Rosetta-translated shell and even with a newer minimum macOS, so no other cause on an M1 was found.
- `scripts/build.sh` builds each program for arm64 and x86_64 (`--triple <arch>-apple-macosx14.0`), joins them with lipo, signs both copies ad hoc and checks both are present; `scripts/package.sh` refuses a program missing either copy. INSTALL.txt and the README say Apple chip or Intel, macOS 14 or newer.
- `scripts/install.sh` step 1 prints the Mac's processor and macOS version, and stops before copying anything on macOS older than 14 or when a program has no copy for this Mac (read with `file -b`, never lipo). It adds /usr/sbin and /sbin to the end of PATH so a short PATH still finds sysctl.
- `.github/workflows/package.yml` installs Rosetta, runs the whole Mac test suite again built for Intel under Rosetta, and runs the packaged Intel programs under Rosetta before publishing.
- Tests: about 90 new cases, audited (19 mutants, 13 killed); the fix round closed the real gaps (no-lipo rule, short PATH, Rosetta, every entry of the packaged check), confirmed killed. 1424 Mac tests pass natively and built for Intel under Rosetta.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-10-26 — Brave's Tor window turned off on Mac and Windows

**Implemented:**
- Cause: Brave's "New Private Window with Tor" sends its traffic through Tor, whose last relay looks site names up, so neither the hosts file nor the family DNS servers reach it; adult sites not on the block list would load there. Ordinary private windows in every browser stay filtered by the hosts file, the family DNS and the browser policies, so they are left available.
- Mac: `BrowserTarget.brave` owns and writes `TorDisabled` = true (boolean) in `com.brave.Browser`, beside the other adult-filter keys; the uninstaller removes it with them.
- Windows: `WindowsBrowserPolicy.Desired` writes `TorDisabled` (DWORD 1) under `SOFTWARE\Policies\BraveSoftware\Brave` and owns it, so a wrong type is rewritten and the uninstall removes it.
- Brave reads this policy only when it starts (`dynamic_refresh: false` in brave-core's `TorDisabled.yaml`), so an already-open Brave keeps the Tor window until it restarts. README and design plans say so.
- Tests: 16 new Mac cases and 20 new Windows cases plus updated Brave expectations; audited (15 mutants, all killed); the fix round re-checks TorDisabled during the uninstall wait and adds a QWORD 1 hand edit. 1440 Mac tests pass.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-11-01 — Tab watcher blocks whole sites in Chrome, Edge, Brave and Safari

**Implemented:**
- Cause: a site added while Chrome runs was not blocked, even in a new tab. A running Chrome keeps its process's cached copy of its managed policy, so its `URLBlocklist` stays old until restart (stopping cfprefsd only helps new processes; tested still unblocked 23 minutes later). Chrome and Safari also keep loading a site through connections they already have open after it is added to /etc/hosts (tested 90 seconds).
- The menu bar app's tab watcher now watches whole blocked sites (`StatusSnapshot.watchedTabRules`, a whole site is a `WatchedPathRule` with path "/") as well as path rules, in Chrome, Edge, Brave and Safari, and sets a matching tab's address to a `data:` "Blocked by SiteBlock" page (`BlockedPage`) instead of reloading it. Path rules use the same page.
- `ChromiumTabs` became `BrowserTabs` with Safari support: Safari tabs are named by position, and the change event names "every tab of window W whose URL is <address>", so a tab that shifted position is never changed (tested live).
- Review fixes: a tab whose change failed is forgotten by the decider and retried on the next tick; while the panel is closed the app polls one second after the next countdown that changes the watched list ends.
- Check timing (user decision): with only whole sites blocked the watcher checks every 4 seconds (about 3 Apple Events a second for four Chrome windows instead of about 26), checks at once whenever the rule list changes, and keeps half-second checks while a path rule exists.
- Tests: 63 new cases across `WatchedTabRulesTests` (including `WatchedRulesCheckSecondsTests`), `BlockedPageTests` and `TabReloadDeciderForgetTabTests`; audited with 20 mutants (17 killed, gaps closed in the fix round and the two survivors re-checked as killed). 1503 Mac tests pass. Windows unchanged.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-11-03 — Windows: running browsers pick up new blocks, and the tab watcher covers whole sites

**Implemented:**
- Cause: Chrome, Edge and Brave on Windows read their registry policy at start, on a 15-minute timer, and when Windows signals a Group Policy change (Chromium's `PolicyLoaderWin` listens only through `RegisterGPNotification`). SiteBlock wrote the registry directly, which sends no signal, so a running browser kept allowing a newly blocked site for up to 15 minutes. Tested on GitHub's Windows machine: even `gpupdate /force` sends no signal while Windows' own policy files are unchanged.
- The service now also keeps SiteBlock's browser policy in the Local Group Policy file (`Registry.pol`, with the computer version in `gpt.ini` raised), keeping the owner's own entries, and after a change asks Windows to apply it (`RefreshPolicyEx` with RP_FORCE, at most every 5 seconds). Tested live: a running Chrome refused a newly blocked site about 2 seconds after `siteblock add`, and a Chrome value written straight to the registry by another program survived. The uninstall removes SiteBlock's entries from the file and retries until that worked.
- The Windows tab watcher now watches whole sites too and sends a matching visible tab to a `data:` "Blocked by SiteBlock" page by typing it into the address bar through UI Automation (only when the address bar holds the focus), pressing reload when that fails; it checks every 4 seconds with only whole sites, every half second with a path rule, and at once when the rules change. Covers Windows Home, where the Local Group Policy file may not be applied.
- Review and audit fixes: uninstall cleanup checked and retried; Enter and Escape never sent to a page; failure lines once a minute; gpt.ini written before Registry.pol and byte for byte; temp files cleaned up.
- Tests: about 95 new cases (Local Group Policy format and merge, enforcer timing and failures, blocked page, watched rules, tab watcher), one audit with 14 mutants and one fix round; 923 Windows tests pass on the Mac and all 29 end-to-end checks pass on GitHub's Windows machine, including three new live checks.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-12-22 — Windows: the tray app and the command line reach the service without administrator rights

**Implemented:**
- Cause: a person reported that the panel showed "The SiteBlock service isn't running." after a clean install, and that running the installer again changed nothing. Before sending anything, the client checked that SYSTEM serves the pipe by opening the service's process and reading its account. Windows refuses that to a program without administrator rights, and the client reports any failure of the check as `NotRunning`. The tray app and most terminals run without administrator rights, so this affected every normal PC. Every check on GitHub's Windows machine ran as administrator, where the check passes, so no test caught it. Reproduced on GitHub's Windows machine: with both services running, `siteblock status` run as a throwaway account without administrator rights exited 2 with that sentence.
- Fix: `PipeOwner` in `windows/src/SiteBlock.Core/DaemonClient.cs` reads the owner Windows recorded on the pipe, through the client's own connection, and trusts only SYSTEM (`S-1-5-18`) or the Administrators group (`S-1-5-32-544`). Reading the owner needs only the "read permissions" right the pipe already grants every signed-in user. Any failure to read the owner still sends nothing.
- `windows/scripts/e2e.ps1` has a new check, `Test-StandardUserStatus`: it runs `siteblock status` as a throwaway ordinary account, reads the service pipe's owner as that account, and shows that the account cannot create a pipe whose owner is Administrators or SYSTEM.
- Tests: 29 cases for the owner rule, 5 Windows tests of `PipeOwner.IsTrusted` against real pipes and 2 of `DaemonClient` against a stand-in pipe named `siteblock` (an untrusted owner gives `NotRunning` and the stand-in receives no bytes). One audit with 13 mutants: the 11 mutants of the owner rule were killed, and the 2 at the call site survived and led to the stand-in tests in the fix round. GitHub's Windows run of 469f327 passed: every test project and 30/30 end-to-end checks.
- Not changed, found in review: the `SITEBLOCK_PIPE` environment variable makes the client use another pipe name and skip the owner check, and a refused pipe shows the same sentence as a stopped service.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-12-22 — Windows: the owner check covers every pipe, and a pipe another program created has its own message

**Implemented:**
- Environment variable gap: `DaemonClient.SendAsync` in `windows/src/SiteBlock.Core/DaemonClient.cs` reads the pipe's owner for every pipe on Windows, including a sandbox pipe and one named by `SITEBLOCK_PIPE`. A program running as the person can set that variable for the tray app and the command line, so a check that covered only the pipe named `siteblock` let such a program receive a typed password on a pipe of its own.
- Own error: `PipeOwner.Refusal` decides what an owner means. An owner that cannot be read gives `NotRunning`. A readable owner other than SYSTEM or the Administrators group gives the new `ClientError.Untrusted`, with the sentence "Another program is answering in place of the SiteBlock service." Nothing is sent in either case.
- Command line: `Send` in `windows/src/siteblock/Program.cs` exits 2 for `Untrusted` and prints a second line, "Nothing was sent to it, so nothing you typed was shared.", because some commands ask for the password before they connect.
- Panel: `DaemonConnection.AnotherProgramAnswers` (`windows/src/SiteBlock.AppLogic/Feedback.cs`) is set in `StatusModel.ApplyFailure`, and `PanelModel.UnreachableExplanation` and `UnreachableRepair` choose the "not running" screen's two lines from it. The second form says nothing was sent and tells the person to restart the PC.
- Consequence: on Windows a client accepts a sandbox service only when that service runs elevated, because only then is its pipe owned by Administrators. GitHub's Windows machine runs the tests elevated, and a new test pins that a pipe created there with the service's access list and no owner named has Administrators as its owner. `SandboxDaemon.WaitUntilReady` in the integration tests stops at once on `Untrusted` and says to run the tests from an elevated terminal.
- Tests: `PipeOwnerTests` (the `Refusal` cases), `ClientErrorSentenceTests`, `UntrustedScreenTests`, `CliServiceLostMidAddTests`, `CliUntrustedWindowsTests`, and in `PipeOwnerWindowsTests` the `ReadOwnerSid` tests and the stand-in pipes reached by the name `siteblock`, by a name passed to the client, and by `SITEBLOCK_PIPE` as a bare name, a full pipe address and a sandbox path. One audit with 15 mutants: 13 were killed on the Mac, and the other 2 are in the command line's `Untrusted` branch, which only the Windows-only test reaches. GitHub's Windows run of 9ab496f passed: every test project and 30/30 end-to-end checks.
- Audit findings left open: nothing checks the client's impersonation level; no test goes from the real client through to the panel model; the command line's `Untrusted` handling is tested for `status`, `add` and `unblock` only; an `add` with several sites that meets `Untrusted` after its first site is covered only by the `NotRunning` form of the same test; the WPF view `SimpleScreens.cs` has no test.
- Found and not changed: the Mac client reads `SITEBLOCK_SOCKET` from the environment and does not check who is on the other end of the socket (`Sources/SiteBlockCore/DaemonClient.swift`).

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

## 2026-12-22 — Windows: Install SiteBlock.cmd runs from a folder with brackets in its name

**Implemented:**
- Cause: a person downloaded the package a second time and reported that running `Install SiteBlock.cmd` opened nothing. A second download is saved as `SiteBlock-Windows (1).zip` and unzips to a folder named `SiteBlock-Windows (1)`. The file printed its own path (`%~dp0`) without quotation marks inside a bracketed `if ( ... )` block. `cmd.exe` puts the path into the text before it reads the block, read the `)` of `(1)` as the end of the block, and stopped the whole file with "\SiteBlock\ was unexpected at this time." before it showed anything. GitHub's Windows run of 2ce58d2, with the tests and the unfixed file, showed exactly that message with exit code 255 for the two folder names that hold brackets, while plain names and names with spaces, an ampersand or an apostrophe worked.
- Fix: in `windows/Install SiteBlock.cmd` the `pushd` check jumps to a label, `:no_folder`, which prints the message with the path inside quotation marks. The file uses its own path only inside quotation marks and never inside a bracketed block.
- `windows/scripts/e2e.ps1` has a new check, `Test-InstallerFileFromSecondDownload`: it copies the unzipped package to `SiteBlock-Windows (1)\SiteBlock` and runs the file there with `cmd.exe /c`, the way a double-click does. It is the first check that runs the file itself; every other install runs `install.ps1` directly, which is why this was never caught.
- Tests: `InstallerLauncherTests` in `windows/tests/SiteBlock.Integration.Tests/Release/`. On every system it reads the file: no path use inside a bracketed block (one-line blocks included), every path use inside quotation marks, CRLF line endings, each failure path ends in `pause` and `exit /b 1`, and the hand-off to administrator rights is wired as designed. On Windows it runs the real file with stand-in scripts from six folder names, started in `C:\Windows\System32` as "Run as administrator" does, and checks that the download mark is removed only inside the package folder. One audit with 22 mutants led to the one fix round. GitHub's Windows run of ae163a0 passed: every test project and 31/31 end-to-end checks.
- Audit findings left open: folder names with `%`, `^`, `!` or characters outside ASCII are not covered by the design or the tests; the real prompt for administrator rights cannot be answered by a test; the repository mode of the file, which builds first, is not run; the additions of the fix round were not mutation-tested.

**User's summary:**
> Gate waived for this project (user decision, 2026-10-13).

**Gaps found:**
- Not assessed (gate waived).

**Resolution:**
- Waived: the user turned comprehension gates off for SiteBlock.

---

# SiteBlock for Windows
> Part of the SiteBlock Design Plans
> See also: [01-overview-and-data.md](01-overview-and-data.md), [02-core-components.md](02-core-components.md), [03-daemon-cli-app.md](03-daemon-cli-app.md), [04-infrastructure.md](04-infrastructure.md), [05-testing-and-operations.md](05-testing-and-operations.md)

## Table of Contents
1. [Executive Summary](#executive-summary)
2. [What Is the Same on Both Systems](#what-is-the-same-on-both-systems)
3. [How Each Mac Piece Maps to Windows](#how-each-mac-piece-maps-to-windows)
4. [Solution Layout](#solution-layout)
5. [SiteBlock.Core (the C# port of SiteBlockCore)](#siteblockcore-the-c-port-of-siteblockcore)
6. [Service Layer (siteblockd.exe)](#service-layer-siteblockdexe)
7. [siteblock.exe CLI](#siteblockexe-cli)
8. [Tray App (SiteBlockApp.exe)](#tray-app-siteblockappexe)
9. [Installed Paths and Permissions](#installed-paths-and-permissions)
10. [Install, Package and Release](#install-package-and-release)
11. [Threat Model on Windows](#threat-model-on-windows)
12. [Testing](#testing)

---

## Executive Summary

SiteBlock for Windows is the same product as the Mac version, rebuilt for Windows 10 (version 2004, build 19041, or newer) and Windows 11, on x64 and Arm64 PCs. It blocks the sites a person chooses in every browser and app at once, it makes unblocking need the SiteBlock password and a waiting period, it can open a site for a chosen window of time, it always blocks adult websites, it repairs itself when someone tampers with it, and it updates itself from GitHub when the person agrees.

It is written in C# on .NET 10, the version of Microsoft's app platform installed on the build Mac. It has three programs, matching the Mac's three:

- `siteblockd.exe` runs as two Windows services (background programs that Windows starts at boot and runs under the built-in SYSTEM account, which may change system files). The `SiteBlock` service owns the block list and enforces it. The `SiteBlockWatchdog` service keeps the first one installed and running, and the first one does the same for it.
- `siteblock.exe` is the command-line tool, with the same commands as the Mac's `siteblock`.
- `SiteBlockApp.exe` is the tray app: a shield icon in the notification area (the icons beside the clock on the taskbar). Clicking it opens a panel with the same screens as the Mac's menu bar panel.

Everything the Mac version decides about blocking, unblocking, passwords, waits and temporary unblocks lives in `SiteBlock.Core`, a line-for-line C# port of `SiteBlockCore`. The Windows-only code is the part that talks to Windows: the hosts file, the registry (Windows' central settings database), the network adapters, the services, the named pipe the programs talk over, and the tray window.

---

## What Is the Same on Both Systems

The Windows version keeps every rule in [01-overview-and-data.md](01-overview-and-data.md) and [02-core-components.md](02-core-components.md) unless this file says otherwise:

1. **The policy values.** The 30-minute default delay, the 60-second to 7-day delay range, the 48-hour recovery and uninstall waits, the 5-minute to 4-hour temporary window, the start wait of at least the delay and at most 7 days, the 6-character password minimum, the 5-try lockout of 15 minutes, the 500-entry cap, the 2-second enforcement tick and the 5-second guard check.
2. **The data model.** `state.json` uses the same field names and the same JSON shapes, so the C# types read and write the same file the Swift types do. `savedDNS` is keyed by the network adapter's GUID (the adapter's permanent ID, such as `{4D36E972-E325-11CE-BFC1-08002BE10318}`) instead of a macOS service ID.
3. **The wire protocol.** One JSON line per request and one per response, with the same commands, fields, error codes and messages, carried over a named pipe instead of a Unix socket.
4. **The hosts file rules.** The same managed section with the same BEGIN and END markers, the same `0.0.0.0` and `::` lines, the same removal of user lines that point a blocked name somewhere real, and the same expansion of each site into its common host names.
5. **The browser block lists.** The same entries for Chrome, Edge, Brave and Firefox, including path rules, and the same adult-filter settings, written to the registry instead of property list files.
6. **The adult filter.** The active family DNS provider, CleanBrowsing Family Filter, from the same providers file (`Sources/SiteBlockCore/FamilyDNSProviders.json`, built into the Windows programs too), on every network adapter except VPN adapters, with the same reachability check and the same fallback on sign-in Wi-Fi.
7. **The logging rule.** No password, domain or path rule is ever written to a log.
8. **The version scheme.** A build number that is a release number kept by hand in a checked-in file, and a version people see in the form `<series>.<n>`. The Windows series is `1.0` and starts counting at its own first build (see § Install, Package and Release).

---

## How Each Mac Piece Maps to Windows

Each item names the Mac piece, then what does the same job on Windows.

- **`/etc/hosts`** becomes `%SystemRoot%\System32\drivers\etc\hosts`. Windows also lets an administrator point the resolver at a different hosts folder through the registry value `DataBasePath` under `HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters`. The service resets that value to `%SystemRoot%\System32\drivers\etc` on every pass, so moving the file is undone like editing it.
- **`chflags` immutable flags** become the read-only file attribute and the file's access list. Before each write the service clears the read-only, hidden and system attributes and, if the SYSTEM account was denied write access, takes ownership and resets the file's access list to the Windows default (SYSTEM and Administrators full control, Users read).
- **`dscacheutil -flushcache` and `killall -HUP mDNSResponder`** become a call to `DnsFlushResolverCache` in `dnsapi.dll`, which empties the Windows DNS Client's cache.
- **LaunchDaemons with `KeepAlive`** become two Windows services set to start automatically, each with recovery actions that restart it 5 seconds after it fails, three times, with the failure count reset after one day. Each service also checks the other every 5 seconds, so a service that was stopped on purpose, set to Disabled or deleted is brought back.
- **The Unix socket at `/var/run/siteblock.sock`** becomes the named pipe `\\.\pipe\siteblock` (a named pipe is a channel between programs on one computer that other programs reach by name). Its access list lets every signed-in user connect and exchange messages but never create a listening instance, and refuses the NETWORK group, so the pipe cannot be reached from another computer.
- **`LOCAL_PEERCRED` (the caller's user ID)** becomes the identity of the program on the other end of the pipe, read from that program's process token (see § PipeServer). "Root" means a caller that is SYSTEM, or a member of the Administrators group running with a full (elevated) token, which on Windows means a program started with "Run as administrator".
- **The owner of `/dev/console`** becomes the user signed in to the active console session (the session shown on the PC's own screen), read with `WTSGetActiveConsoleSessionId` and `WTSQuerySessionInformation`.
- **`/Library/Managed Preferences` property lists** become registry keys under `HKLM\SOFTWARE\Policies` (see § BrowserPolicyEnforcer).
- **SystemConfiguration DNS settings** become each adapter's static DNS servers, read from the registry and written with `SetInterfaceDnsSettings` from `iphlpapi.dll` (see § DNSEnforcer).
- **`SCDynamicStore` change notices** become `NetworkChange.NetworkAddressChanged` plus a registry change notice (`RegNotifyChangeKeyValue`) on the adapters' TCP/IP settings keys.
- **`ContinuousClock`** becomes `Environment.TickCount64`, the count of milliseconds since Windows started. It keeps counting while the PC sleeps and the person cannot change it.
- **The LaunchAgent that keeps the menu bar app running** becomes the `SiteBlock` value under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` (which starts the tray app at every sign-in) plus the service's AppGuard, which starts the tray app in the console user's session within 5 seconds whenever it is not running.
- **iCloud Private Relay** does not exist on Windows. The engine still writes `mask.icloud.com` and `mask-h2.icloud.com` with the other always-blocked names, because the engine is shared, and blocking them on Windows does no harm.
- **Apple Events tab reading** becomes UI Automation (the Windows accessibility interface that screen readers use to read and press controls in other apps). See § TabWatcher.
- **The macOS password prompt for updates** becomes the UAC prompt (User Account Control, the Windows dialog that asks before a program gets administrator rights). On an administrator account it asks "Yes" or "No"; on a standard account it asks for an administrator's password.
- **`newsyslog`** becomes size-based rotation inside the service's own logger: a log file over 1 MB is renamed to `.1` (older copies to `.2` and `.3`, the oldest deleted) before the next line is written.

---

## Solution Layout

```
windows/
├── SiteBlock.sln
├── Directory.Build.props         shared settings: .NET 10, C# latest, nullable on, warnings as errors
├── version.props                 WindowsSeries, WindowsSeriesFirstBuild, SiteBlockBuildNumber
├── src/
│   ├── SiteBlock.Core/           net10.0 class library: the port of SiteBlockCore, no Windows calls
│   ├── SiteBlock.Service/        net10.0 class library: daemon runtime, pipe server, enforcers, guards,
│   │                             uninstaller; Windows backends and sandbox backends side by side
│   ├── siteblockd/               net10.0 console exe: flags, service host, watchdog loop
│   ├── siteblock/                net10.0 console exe: the CLI
│   ├── SiteBlock.AppLogic/       net10.0 class library: everything the tray app decides, testable without a window
│   └── SiteBlockApp/             net10.0-windows WPF exe: the tray icon and panel
├── tests/
│   ├── SiteBlock.Core.Tests/         xUnit, runs on macOS and Windows
│   ├── SiteBlock.Integration.Tests/  runs the real siteblockd.exe in sandbox mode over a real pipe
│   ├── SiteBlock.AppLogic.Tests/     xUnit, runs on macOS and Windows
│   ├── SiteBlock.Windows.Tests/      Windows-only: registry, ACL, DNS read, UI Automation backends
│   └── SiteBlock.UpdateProbe/        test-only console program that runs the tray app's real updater
│                                     against addresses given on its command line (used by e2e.ps1)
├── scripts/
│   ├── release-check.ps1         decides release or skip from the new and the published version file
│   ├── build.ps1                 publishes the three programs into one self-contained folder
│   ├── package.ps1               writes dist/SiteBlock-Windows.zip and dist/version-windows.json
│   ├── install.ps1               the installer (run as administrator)
│   ├── verify-install.ps1        checks a real install
│   ├── stats.sh                  download counts for Mac and Windows releases
│   └── e2e.ps1                   the end-to-end test GitHub's Windows machine runs after a real install
├── Install SiteBlock.cmd         double-click installer: asks Windows for administrator rights, runs install.ps1
└── INSTALL.txt                   plain-text install steps that go inside the package
```

`SiteBlock.Core`, `SiteBlock.Service`, `siteblockd`, `siteblock` and `SiteBlock.AppLogic` target plain `net10.0`, so they build and their tests run on the Mac. Calls into Windows live behind small interfaces with a Windows implementation (marked `[SupportedOSPlatform("windows")]`) and a sandbox implementation that reads and writes files under the sandbox folder. Only `SiteBlockApp` targets `net10.0-windows`; it builds on the Mac with `EnableWindowsTargeting` but runs only on Windows.

**Program names:** Windows file names ignore letter case, so `siteblock.exe` and a `SiteBlock.exe` could not share a folder. The tray app is therefore `SiteBlockApp.exe`; its window title, tray tooltip and Task Manager description read "SiteBlock".

---

## SiteBlock.Core (the C# port of SiteBlockCore)

**Purpose:** Every rule from [02-core-components.md](02-core-components.md), in C#, with the same behavior on every input. It has no dependency outside the .NET base library.

**Naming:** namespace `SiteBlock.Core`. Each Swift type keeps its name (`DomainNormalizer`, `Punycode`, `DomainExpander`, `PathRuleParser`, `TabRuleMatcher`, `TabReloadDecider`, `HostsFileEditor`, `PasswordHasher`, `PersistedState`, `BlockedSite`, `BlockedPath`, `Countdown`, `TemporaryUnblock`, `PasswordHash`, `PendingDelayChange`, `Request`, `Response`, `StatusSnapshot`, `Command`, `ErrorCode`, `Engine`, `Policy`, `StateStore`, `DaemonClient`, `Formatting`, `ConnectionLimiter`, `UninstallRule`, `TemporaryUnblockOptions`, `UpdateCheck`, `UpdateInfo`, `DNSProbePacket`, `FamilyDNSProbe`, `FamilyDNSProviders`, `FamilyDNSProvider`, `BrowserBlockLists`, `BrowserTarget`, `BlockedPage`, `WatchedPathRule`, `PolEntry`, `RegistryPol`, `LocalGroupPolicy`). Methods and properties use .NET's PascalCase (`DomainNormalizer.Normalize`, `Engine.Handle`, `Engine.Tick`). Errors that Swift throws are C# exceptions of the same names (`DomainException` with a `DomainError` value, `PathRuleException`, `PasswordException`).

**Family DNS providers:** `FamilyDNSProviders.cs` has the rules of [02-core-components.md](02-core-components.md) § FamilyDNSProviders with C# names: `FamilyDNSProvider` (`Id`, `Name`, `Ipv4`, `Ipv6`, `Servers`), `FamilyDNSProviders` (`Active`, `Providers`, `BuiltIn`, `ActiveProvider`, `IsFamilyList`, `Parse`) and `FamilyDNSProvidersException`. `BuiltIn` is null when the embedded file is missing or breaks a rule. The file is `Sources/SiteBlockCore/FamilyDNSProviders.json` in the Mac source; `SiteBlock.Core.csproj` embeds it as the resource `FamilyDNSProviders.json`, so the installed programs need no file beside them and nothing on the PC can change the provider. `.github/workflows/windows.yml` also runs when that file changes. `UdpFamilyDNSProbe.FamilyTargets` is the active provider's two IPv4 servers on port 53, and is empty (every check unreachable) when `BuiltIn` is null.

**JSON:** `System.Text.Json` with property names exactly as the Swift design writes them (`camelCase`, for example `remainingSeconds`, `passwordHash`, `blockedPaths`), enums as their string values, missing optional keys read as null, unknown keys ignored, and keys written in sorted order. A `state.json` written by either version reads in the other. The rule that an unreadable `temporaryUnblock` record is dropped while the rest of the file loads is kept.

**State file reads and writes:** `StateStore` reads files while letting other programs read, write, rename or delete them. A state file that another program holds open without sharing (a Windows sharing violation, error 32, or a lock violation, error 33, as an antivirus scan causes) is read again for about 3 seconds. When it is still locked after that, loading fails and the service does not start; its recovery action starts it again 5 seconds later. Starting fresh instead would let the next save overwrite the real blocks and password with an empty state. Only content that cannot be decoded, or a read that fails for any other reason, moves the file aside as `state.json.corrupt-<unix time>`, as on the Mac. The rename that replaces the state file with a newly written one is tried again for a moment while another program holds the old file open.

**Who is calling:** Swift passes `peerUID: uid_t` with 0 meaning root. C# passes a `Peer` record: `Peer(string UserId, bool IsAdmin)`, where `UserId` is the caller's Windows security ID (SID) as text, such as `S-1-5-21-…-1001`, and `IsAdmin` is true for SYSTEM and for an elevated administrator. Every rule that says "uid 0" or "root" uses `IsAdmin`. `Engine.ConsoleUser` is a `Func<string?>` that returns the SID of the console user, or null to allow any caller (sandbox and tests), replacing `consoleUID`. `ConnectionLimiter` counts by `UserId` and keeps its reserved slots for admin callers. `Peer.Unknown` (`UserId` `"unknown"`, `IsAdmin` false) is used when the identity cannot be read, so a failure never grants admin-only commands.

**Messages:** every reply sentence stays the same, except two that name a Mac command: the `recoveryStart` refusal reads "Password recovery can only be started by an administrator. Open Terminal or PowerShell with "Run as administrator" and run siteblock recover." and any "sudo" in a sentence is replaced by that same instruction. These are the only text differences, and the C# engine holds the Windows wording directly.

**Hashing and randomness:** `PasswordHasher` uses `Rfc2898DeriveBytes.Pbkdf2` with SHA-256, 210,000 iterations, a 16-byte salt from `RandomNumberGenerator`, and a 32-byte result compared with `CryptographicOperations.FixedTimeEquals`, so a hash made on one system verifies on the other.

**Clock:** the engine takes elapsed seconds and never reads a clock, as in Swift. The service measures elapsed time with `Environment.TickCount64` (see § Service Layer).

**Windows browser policy rules:** `WindowsBrowserPolicy` (in `SiteBlock.Core`, pure and unit-tested) turns a `BrowserTarget`, the browser lists and the adult-filter flag into the registry contents SiteBlock wants. Each target has one policy key and owns named values in it plus whole list subkeys:
- **Chrome** — key `SOFTWARE\Policies\Google\Chrome`: `SafeSitesFilterBehavior` (DWORD 1), `ForceGoogleSafeSearch` (DWORD 1), `DnsOverHttpsMode` (string `off`), and the subkey `URLBlocklist` whose values are named `1`, `2`, `3` … and hold one entry each (string).
- **Edge** — key `SOFTWARE\Policies\Microsoft\Edge`: `DnsOverHttpsMode` (string `off`), `ForceGoogleSafeSearch` (DWORD 1), `ForceBingSafeSearch` (DWORD 2), subkey `URLBlocklist`.
- **Brave** — key `SOFTWARE\Policies\BraveSoftware\Brave`: `DnsOverHttpsMode` (string `off`), `SafeSitesFilterBehavior` (DWORD 1), `ForceGoogleSafeSearch` (DWORD 1), `TorDisabled` (DWORD 1; the constant is `BrowserPolicy.BraveTorDisabledKey`), subkey `URLBlocklist`. `TorDisabled` removes Brave's "New Private Window with Tor" option, whose traffic would bypass the hosts file and the family DNS servers. Brave reads it only when it starts, so an already-open Brave keeps the option until it is restarted.
- **Firefox** — key `SOFTWARE\Policies\Mozilla\Firefox`: subkey `DNSOverHTTPS` with `Enabled` (DWORD 0) and `Locked` (DWORD 1), and subkey `WebsiteFilter\Block` with values `1`, `2`, `3` … (string).

The list subkeys are left out when their list is empty, each list is capped at 1,000 entries with whole-site entries kept first (the same `BrowserPolicy.capped` rule), and the adult-filter values (including Brave's `TorDisabled`) are left out only during an uninstall. Values SiteBlock does not own in those keys, and subkeys it does not own (such as Firefox's `WebsiteFilter\Exceptions`), are never changed. A value of the right name but the wrong type (a string `1` where a DWORD is wanted) counts as wrong and is rewritten, because a browser ignores a policy of the wrong type.

**Local Group Policy rules:** `LocalGroupPolicy.cs` (pure and unit-tested) holds the rules for keeping a copy of the same browser policy in the computer's Local Group Policy file (see § BrowserPolicyEnforcer for why). Local Group Policy is the policy store every Windows PC has for its own settings; it lives in the file `Registry.pol` and the version file `gpt.ini`. It has these types:
- `PolEntry` is one entry of a policy file: a key path, a value name, a registry value type and the value's bytes.
- `PolFormatException` is thrown when a file does not follow the format.
- `RegistryPol` reads and writes the `Registry.pol` format (the "PReg" format: the four letters `PReg`, a version number, then one bracketed entry for each setting). `Parse` turns the bytes of a file into a list of `PolEntry` and throws `PolFormatException` when the file is not valid. `Serialize` turns a list of entries back into bytes.
- `LocalGroupPolicy.IsOwned` says whether an entry belongs to SiteBlock: it is a value or a list SiteBlock writes, in one of the four browsers' policy keys (the keys in § Windows browser policy rules).
- `LocalGroupPolicy.Wanted` turns the registry contents `WindowsBrowserPolicy` wants into the entries SiteBlock wants in the file. Each owned list is written as a `**delvals.` entry (the format's instruction to delete every value in the key before the entries that follow) and then the values `1` to `N`.
- `LocalGroupPolicy.Merged` takes the entries already in the file and the wanted ones and returns the new list: every entry SiteBlock does not own stays where it is, and SiteBlock's entries are removed and added again at the end. It returns null when the entries SiteBlock owns, read in file order, are already exactly the wanted ones, so nothing needs writing.
- `LocalGroupPolicy.UpdatedGptIni` takes the text of `gpt.ini` (or nothing, when the file is missing) and returns text in which the computer half of `Version` is one higher, so Windows sees that the policy changed, and in which `gPCMachineExtensionNames` lists the registry extension, so Windows applies `Registry.pol` at all.
- The constants `RegistryExtension` (`{35378EAC-683F-11D2-A89A-00C04FBBCFA2}`, the Group Policy extension that applies registry settings) and `AdministrativeTemplatesTool` (`{D02B1F72-3407-48AE-BA88-E8213C6761F1}`, the tool ID that goes beside it in `gPCMachineExtensionNames`).

**Blocked page:** `BlockedPage.cs` is the C# port of [02-core-components.md](02-core-components.md) § BlockedPage, with the same `data:` address and the same escaping. Its last sentence reads "To open it again, use the SiteBlock icon in the system tray."

**Rules for the tab watcher:** `WatchedPathRule` also holds `WholeSitePath` (`/`, the path of a rule that stands for a whole blocked site), `IsWholeSite`, `DisplayText` (the site name alone for a whole site, otherwise the site and path joined), the two intervals `PathRuleCheckInterval` (0.5 seconds) and `WholeSiteCheckInterval` (4 seconds), and `CheckInterval(rules)`, which gives 0.5 seconds when the list holds a path rule and 4 seconds otherwise. `StatusSnapshot` has `WatchedTabRules` and `SecondsUntilWatchedRulesChange`, which follow the rules of the Mac's `watchedTabRules` and `secondsUntilWatchedRulesChange` in [02-core-components.md](02-core-components.md) § TabRuleMatcher.

---

## Service Layer (siteblockd.exe)

### Flags

`siteblockd.exe` takes the same flags as the Mac's `siteblockd` (`--daemon`, `--watchdog`, `--sandbox <dir>`, `--tick <seconds>`, `--policy-fast`, `--version`, `--print-dns-plan`), with these differences:
- `--daemon` and `--watchdog` run under the Windows service control manager when Windows starts them as a service, and as a plain console process when started from a terminal (sandbox runs and tests). The two service names are `SiteBlock` (display name "SiteBlock") and `SiteBlockWatchdog` (display name "SiteBlock Watchdog").
- `--print-plist` does not exist. The service definitions are written by `ServiceGuard` from code, so a deleted service can always be recreated.
- On Windows, `--sandbox` is accepted when the process is elevated (started with "Run as administrator"). It is refused with exit code 64 when the sandbox folder is the same as, inside, or contains any of these three real folders: the hosts folder (`%SystemRoot%\System32\drivers\etc`), `C:\Program Files\SiteBlock` and `C:\ProgramData\SiteBlock`. Paths are compared without regard to letter case, a leading `\\?\` prefix (the form Windows uses for long paths) is ignored, and a drive root such as `C:\` contains everything on that drive. The reason is that a sandbox run must never write the real hosts file, and test machines such as GitHub's Windows runner run every test elevated, so refusing every elevated process would make the sandbox unusable there while refusing only the real folders keeps the real system safe.
- On macOS and Linux, `--sandbox` is refused with exit code 64 when the process runs as root, as on the Mac.
- `--daemon` and `--watchdog` decide whether Windows started them as a service by looking at the parent process: when the parent is `services.exe` (the Windows program that starts services) and the process is in session 0 (the session reserved for services), it runs as a service. In every other case it runs in the console. Ctrl+C and SIGTERM in a console run save the state and exit with code 0.
- The console user's SID (`ConsoleSession.cs`) comes from `WTSQueryUserToken` on the active console session, falling back to the session's account name when the token cannot be read. When nobody is signed in to the console, or the lookup fails, the answer is the SYSTEM SID, so only administrators may set the first password.
- `--version` prints `siteblockd <version> (build <n>)`.

### DaemonRuntime (`src/SiteBlock.Service/DaemonRuntime.cs`)

**Purpose:** The same job as [03-daemon-cli-app.md](03-daemon-cli-app.md) § DaemonRuntime: it owns the engine, runs the tick, saves state, repairs the state file and runs the enforcers.

**Key differences:**
- All engine access runs on one dedicated thread that takes work from a queue, so a command and a tick never run at once.
- Elapsed time comes from `Environment.TickCount64`, clamped to 0 through 604,800 seconds.
- A stop request from the service control manager, or Ctrl+C or SIGTERM in a console run, saves state and exits with code 0. The watchdog and the service recovery actions start it again.
- Startup first checks the pipe. When a live service already answers a `status` request, the process exits with code 1 before it saves or enforces anything, so a second copy can never overwrite the running copy's state. This check comes before the Mac's startup step 5.
- The tick timer and the guard timer start before the pipe is opened. When the pipe cannot be created (for example because another program created a pipe with the same name during a restart), the service does not exit. It keeps ticking and guarding, logs "cannot start the pipe server: <reason>; trying again every 5 seconds" once, and tries to create the pipe again every 5 seconds until it works.
- When the save of a newly recorded original DNS setting fails, the in-memory record goes back to what is on disk, so the next pass records it again.
- DNS passes are coalesced like ticks: at most one is queued while another runs, and further requests join the queued one.
- An uninstall waits at most 30 seconds for a guard pass that is already in progress to finish before it removes anything.
- In production, when the uninstall cleanup has not stopped the service within 2 minutes, the service exits so that Windows restarts it and the uninstall is tried again.
- Every other step (the rest of the startup order, the finished-uninstall check, the hand-set `uninstalling` check, the save rules, the catch-up before each command, the enforcement after each command, the answers during an uninstall, the log rules and the rejected-request summary) follows the Mac design exactly.

### PipeServer (`src/SiteBlock.Service/PipeServer.cs`)

**Purpose:** Accepts connections on `\\.\pipe\siteblock` and turns each into one request and one response, following [03-daemon-cli-app.md](03-daemon-cli-app.md) § SocketServer.

**Behavior:**
1. At startup, try to connect to the pipe. When a live daemon answers a `status` request, exit with code 1. Otherwise start serving.
2. Create each pipe instance by calling the Windows function `CreateNamedPipe` directly, in byte mode, with `FILE_FLAG_OVERLAPPED` (overlapped I/O, so the 2-second limits can cancel a read that waits for a silent client without holding a thread), `FILE_FLAG_FIRST_PIPE_INSTANCE` on the first instance (so creation fails when the pipe name already exists), `PIPE_REJECT_REMOTE_CLIENTS` (so Windows itself refuses connections from other computers, in addition to the access list's NETWORK deny) and at most 32 instances. The handle is then wrapped in a `NamedPipeServerStream`. The access list gives Authenticated Users (`S-1-5-11`) only these rights: read data, write data, read attributes, read extended attributes and read permissions. The list never grants the right to create a new pipe instance, so no other program can add a listening instance to the pipe and pose as the service. SYSTEM and Administrators get full control, and everything is denied to NETWORK (`S-1-5-2`). Keep up to 32 instances waiting, so 32 connections can be open at once.
3. For each connected client, read the caller's identity from the client's process, not by impersonation (taking on the client's identity for a moment). The server calls `GetNamedPipeClientProcessId`, opens that process with `OpenProcess` and `PROCESS_QUERY_LIMITED_INFORMATION`, opens its token with `OpenProcessToken`, and reads the token's SID and whether it is SYSTEM or an elevated member of Administrators. A process whose creation time is later than the moment the connection was accepted is not trusted, because its process ID was reused after the real client exited; it gives `Peer.Unknown`, and so does any failure to read the identity. Windows refuses impersonation until the server has read data from the client, and reading identity before any data keeps the per-user connection limit in front of the read, so a client that never sends anything cannot hold a connection outside the limit.
4. Apply `ConnectionLimiter` by SID, read one line of at most 65,536 bytes with a 2-second limit, answer, and close, with the same `badRequest` answers as the Mac. The 2-second limit counts from the moment the connection was accepted (on `Environment.TickCount64`), but a request already waiting always gets at least 250 milliseconds to be read. The connection's slot is given back just before the reply is written, not after: a client can read its reply the moment the bytes are out and open its next connection at once, and that next connection must never find the finished one still counted against the same user. The wait of up to 2 seconds for the client to hang up after its reply holds a pipe instance but no slot, so each account may have at most 4 such waits at once; a further connection of that account waits at most 250 milliseconds for its client to hang up and is then closed, so a client that reads its reply at once (for example one running several commands in quick succession before the server has noticed its earlier hang-ups) never loses that reply, while a client that never reads holds the pipe instance only briefly. After writing the reply the server waits up to 2 seconds for the client to hang up (a cancellable read), so the reply is never discarded by closing the pipe early, and a client that never reads cannot hold the connection past that limit.
5. Run the cheap domain and rule checks on the connection's own thread before queuing the request for the engine, as the Mac does. A handler that has not answered within 30 seconds produces an `internal` error reply.

The accept loop logs every failure and retries; it never ends on its own, so one bad connection cannot stop the service from listening.

In sandbox mode the pipe name is the full path `<sandbox>/siteblock.pipe`. On Windows that becomes `\\.\pipe\` plus a name made from the sandbox path. On macOS and Linux the pipe is a Unix socket at `<sandbox>/siteblock.pipe`, and a Unix socket path must be at most 103 bytes long, so the daemon refuses to start with a sentence that says the sandbox path is too long when the full path is longer. Identity in sandbox mode is always `Peer("sandbox-user", false)`, so `recoveryStart` from a test returns `notRoot`, as on the Mac.

`DaemonClient` connects with `NamedPipeClientStream`, uses the `SITEBLOCK_PIPE` environment variable when it is set (tests and sandbox runs), and keeps the Mac's error cases: `NotRunning` when the pipe does not exist or the connection is refused, `Timeout`, and `BadResponse`. Windows has one more, `Untrusted`, described below. On Windows it opens the pipe asking for exactly the rights the access list grants Authenticated Users, and it allows only Identification-level impersonation (the lowest level, which lets the server learn who the client is but never act as the client), so a program posing as the service can never act with the client's rights.

On Windows, `DaemonClient` checks who created the pipe before it sends anything. The check runs for every pipe: the installed service's pipe `siteblock`, a sandbox pipe, and a pipe named by `SITEBLOCK_PIPE`. Windows records an owner on every pipe at the moment the pipe is created. `DaemonClient` reads that owner through the connection it already holds (`PipeOwner.ReadOwnerSid`, in `DaemonClient.cs`). Reading it needs only the "read permissions" right, which the access list grants every signed-in user, so the check works for a program without administrator rights, which is how the tray app and most terminals run. `DaemonClient` sends the request only when the owner's security ID is exactly SYSTEM (`S-1-5-18`) or the Administrators group (`S-1-5-32-544`) (`PipeOwner.IsTrustedSid`); Windows records Administrators as the owner of a pipe that a SYSTEM program or an elevated program creates. The check has two failures (`PipeOwner.Refusal` decides which), and in both `DaemonClient` sends nothing:
- When the owner can be read and is any other account, another program created the pipe. `DaemonClient` reports `Untrusted`, with the sentence "Another program is answering in place of the SiteBlock service."
- When the owner cannot be read, nothing is known about who is answering. `DaemonClient` reports `NotRunning`, the same as for a missing pipe.

`Untrusted` tells the person what happened; it is not what keeps the password safe. A program that creates the pipe with an access list that withholds the "read permissions" right makes the client's connection fail, because the client asks for that right when it connects, and that is reported as `NotRunning`. Nothing is sent in that case either.

The check guards against two ways a program could collect a typed password. While the service restarts, another program could create a pipe named `siteblock` and wait. And a program running as the person could set `SITEBLOCK_PIPE` for that person's tray app and command line, so they connect to a pipe that program created. A program without administrator rights cannot give a pipe either trusted owner, because Windows refuses an owner that the program's account is not allowed to name, so its pipe is refused in both cases. A program with administrator rights can create a pipe with a trusted owner, and administrators are outside what SiteBlock defends against (§ Threat Model on Windows). Because the check also covers sandbox pipes, a client on Windows accepts a sandbox service only when that service runs elevated, as every process does on GitHub's Windows machine; its pipe is then owned by Administrators. On macOS and Linux the pipe is a Unix socket and this check does not run.

### HostsEnforcer (`src/SiteBlock.Service/HostsEnforcer.cs`)

**Purpose:** The same job as [03-daemon-cli-app.md](03-daemon-cli-app.md) § HostsEnforcer, using `HostsFileEditor.Render`.

**Steps of one pass:**
1. **Check `DataBasePath`.** Each pass first compares the registry value `DataBasePath` with what Windows would read from it. A value stored as an expandable string (`REG_EXPAND_SZ`, a registry string whose `%Name%` parts Windows replaces with their values) is expanded first. A value stored as a plain string is taken literally, so a plain string that holds `%SystemRoot%\...` counts as wrong, because Windows would look for a folder with that literal name. When the value is wrong, the enforcer writes `%SystemRoot%\System32\drivers\etc` as `REG_EXPAND_SZ`, logs "hosts file location repaired" and flushes the DNS cache.
2. **Read the file.** The file is opened with read, write and delete sharing, so a program that has it open (an editor saving it) does not block the read. Its bytes are decoded without losing any of them: every valid UTF-8 sequence becomes its character, and each byte that is not part of valid UTF-8 (such as an accented letter in a comment saved in an older single-byte encoding) becomes its own placeholder character, U+DC00 plus the byte. Writing reverses this, so SiteBlock's own lines are always UTF-8 (the BEGIN marker's em dash included), the person's stray bytes go back exactly as they were, and a second pass reads the same text and changes nothing. Only a missing file counts as empty. When the access list refuses the read, the enforcer runs the takeover (below) and reads once more. A file that still cannot be read, or one that another program holds open, is left unchanged for that pass: the pass returns false and logs "hosts file could not be read, so it was left unchanged this pass" at most once a minute. Rewriting text that was never read would delete the person's own lines, so no write is attempted.
3. **Move a folder aside.** When a folder sits at the hosts path, it is renamed to `hosts.siteblock-moved-<random>` before the file is written, and the enforcer logs "a folder in place of the hosts file was moved aside".
4. **Write.** The enforcer computes the wanted text. When it differs from the file, the enforcer clears the read-only, hidden and system attributes, runs the takeover if needed, and reads the file once more: when another program or the person saved it since the first read, the pass starts over from the new text, with at most three attempts in all, and only then leaves the file for the next pass. This keeps a concurrent save from being replaced by text built from the older copy, except in the short moment between the last read and the replacing move, and except for a save that writes the file in place and is read half-written; neither can be closed without stopping other programs from writing the file. The uninstaller tries its hosts clean-up up to 5 times, half a second apart. Otherwise it writes the text to a randomly named temp file in the same folder, moves it over the hosts file with `File.Move(…, overwrite: true)`, and falls back to writing in place when that fails. It then calls `DnsFlushResolverCache` and logs "blocks removed from hosts file" or "hosts file repaired" for changes that no command caused.

The written file keeps `\n` line endings, which the Windows resolver and Notepad both read.

**The takeover:** The enforcer first clears the read-only, hidden and system attributes. When that is refused, or when SYSTEM cannot open the file for writing, it switches on the `SeTakeOwnershipPrivilege` and `SeRestorePrivilege` privileges (rights a process holds but keeps switched off until it asks for them) for the process, once; they then stay on. It makes Administrators the owner of the file, because an owner may always rewrite the access list. In a second call it writes the default access list: SYSTEM and Administrators with full control, and Users, ALL APPLICATION PACKAGES and ALL RESTRICTED APPLICATION PACKAGES with read. It then clears the attributes again and logs "hosts file access list repaired". The take-ownership privilege is the one the takeover needs; the restore privilege is switched on as well when the account holds it, and its absence is not a failure. `OwnershipNative.cs` holds these calls, which the folder guard in § Installed Paths and Permissions also uses.

**Logging:** each failure message is logged at most once a minute, with the time kept separately for each message, so one lasting problem does not hide a different one. A failure names the error by its type and code (such as `IOException 0x80070020`) and never quotes .NET's error text, because that text holds file paths, including the random temp file's path, which would make the same failure a new message on every pass.

**Windows Defender:** Microsoft Defender can report a changed hosts file as `SettingsModifier:Win32/PossibleHostsFileHijack`, most of all when it blocks Microsoft's own names. SiteBlock never blocks Microsoft names on its own, but a person can type one. When Defender restores the file, the next pass writes the section back and logs "hosts file repaired". The installer does not add a Defender exclusion, because turning off scanning of a system file is not SiteBlock's decision to make.

### BrowserPolicyEnforcer (`src/SiteBlock.Service/BrowserPolicyEnforcer.cs`)

**Purpose:** Keeps the registry policy of every supported browser equal to what `WindowsBrowserPolicy` wants, on every enforcement pass, through an `IPolicyStore` interface.

- `RegistryPolicyStore` (Windows) reads and writes `HKLM` in the 64-bit registry view. Tests point it at a key under `HKCU` by giving it a root prefix, so they never touch the real policy keys.
- `FilePolicyStore` (sandbox) keeps the same keys and values in `<sandbox>/registry.json`, so tests can read and tamper with them. The file is one JSON object from key path to an object of values, and each value is written as `{"type":"string"|"dword","value":…}`. A value of another type or shape reads as the wrong type, which the pass then rewrites. A file that is not valid JSON reads as empty and is replaced on the next write.

A pass reads each target's key, compares every owned value by name, type and content and every owned list subkey value by value, and rewrites only what differs. A list subkey is made to hold exactly the wanted values by writing values `1` to `N` over the existing key and then removing any leftover values and subkeys. The key itself is never deleted on the way, so a browser that reloads its policy in the middle of a change never sees an empty list, and a stray value such as `1001` that was added by hand does not survive. Each browser is handled on its own, so a failure in one never stops the others. A pass that changes anything a command did not ask for logs "browser policy repaired (<browser>)".

**Why a running browser needs a signal:** Chrome, Edge and Brave on Windows read their registry policy when they start, on their own 15-minute timer, and when Windows signals that Group Policy was applied (Chromium's `PolicyLoaderWin` registers for that signal with `RegisterGPNotification` and does not watch the registry). `RegistryPolicyStore` writes `HKLM\SOFTWARE\Policies` directly, which sends no such signal, so a running browser could keep allowing a newly blocked site for up to 15 minutes. A connection the browser already has open also gets past the hosts file. Firefox reads its policy only when it starts.

**Local Group Policy copy:** after the registry pass, the enforcer keeps SiteBlock's entries in the Local Group Policy file equal to the same values, so that Windows can apply them and send the signal. Windows applies this file by writing its entries into `HKLM\SOFTWARE\Policies`, which is the same place the registry pass writes. In one pass the enforcer does the following:
1. It reads `C:\Windows\System32\GroupPolicy\Machine\Registry.pol` (a missing file counts as empty) and parses it with `RegistryPol.Parse`.
2. It builds the new list with `LocalGroupPolicy.Merged`: entries SiteBlock does not own stay in place, and SiteBlock's entries are removed and added again at the end, each list as a `**delvals.` entry followed by the values `1` to `N`.
3. When the list differs from the file, it raises the computer half of `Version` in `C:\Windows\System32\GroupPolicy\gpt.ini` and makes sure `gPCMachineExtensionNames` in that file lists the registry extension, and then writes the new `Registry.pol`. `gpt.ini` goes first, so when its write fails `Registry.pol` is still unchanged and the next pass tries both again. Each file is written to a temporary file beside it and moved over the original, so Windows never reads a half-written file; the temporary file of a failed move is deleted. A missing `Registry.pol` counts as empty, so it is created only when something is wanted. `gpt.ini` is read and written one byte per character (Latin-1), so the owner's other lines keep their exact bytes whatever the PC's code page. A failure to read or write either file, and a failed refresh request, is logged at most once a minute, with its own record kept apart from the registry pass's. That record is cleared only on a pass that leaves nothing to do, with both files right and no refresh waiting.
4. A file that does not parse is left alone, and the enforcer logs that it could not be read, because rewriting it would lose the owner's own settings. A failure to write is logged too, and never affects the registry pass, which has already run.

**Asking Windows to apply the policy:** after the file changed, the enforcer asks Windows to apply it through `IPolicyRefresher` (`src/SiteBlock.Service/PolicyRefresh.cs`):
- `GroupPolicyRefresher` calls `RefreshPolicyEx(TRUE, RP_FORCE)` in `userenv.dll`, the call behind `gpupdate /target:computer /force`. It starts the refresh and returns without waiting for it. Windows applies the file and signals the browsers, which read their policy again. RP_FORCE makes Windows apply the file even when it thinks the raised version was already applied, which happens when Windows' own background refresh runs between SiteBlock's two file writes. The forced refresh runs only after SiteBlock changed the file.
- `FilePolicyRefresher` (sandbox) adds the line `refresh` to `<sandbox>/policy-refreshes.log`, so tests can count the requests.
- `PolicyRefreshers.For(paths)` picks the sandbox refresher for a sandbox run and the real one otherwise.

The request is made at most once every 5 seconds (`MinRefreshIntervalMs`); a change that comes inside that time is refreshed by the first pass after it. The time of a request is taken before the call, so a refresh that fails also waits out the interval. A failed request is logged at most once a minute and is tried again by a later pass. A successful request logs "asked Windows to apply the Local Group Policy, so running browsers read the new block lists".

**Paths:** `Paths` has three fields for this: `LocalPolicyFile` (`C:\Windows\System32\GroupPolicy\Machine\Registry.pol`), `LocalPolicyIni` (`C:\Windows\System32\GroupPolicy\gpt.ini`) and `PolicyRefreshLog`. In sandbox mode the first two are `<sandbox>/GroupPolicy/Machine/Registry.pol` and `<sandbox>/GroupPolicy/gpt.ini`, and `PolicyRefreshLog` is `<sandbox>/policy-refreshes.log`.

**Limit:** Windows Home may not apply the Local Group Policy file. There the browsers still pick up a changed list only at start or on their 15-minute timer, and the tab watcher (§ TabWatcher) covers the gap.

The uninstall pass removes every owned value and list subkey and also deletes the keys SiteBlock emptied: Firefox's `DNSOverHTTPS` and `WebsiteFilter` subkeys, and each browser's policy key, each one only when nothing else is left in it. It removes SiteBlock's entries from the Local Group Policy file the same way (the lists are empty and the filter is off, so `Merged` leaves only entries SiteBlock does not own), and asks Windows to apply the file at once, without the 5-second interval, because no later pass will come. `LocalPolicyHealthy` is true after a pass that left SiteBlock's part of the file right with no request waiting or failed; the uninstaller repeats the browser policy step up to 5 times, half a second apart, until the pass succeeds and `LocalPolicyHealthy` is true. Entries left in the file would be written back into the registry by Windows at every start, long after SiteBlock is gone. A `Registry.pol` that does not follow the format cannot be cleaned, but Windows does not apply such a file either.

### DNSEnforcer (`src/SiteBlock.Service/DnsEnforcer.cs`)

**Purpose:** The same job as [03-daemon-cli-app.md](03-daemon-cli-app.md) § DNSEnforcer, through an `IDnsSettingsBackend` interface with two implementations.

- `WindowsDnsBackend` lists adapters with `NetworkInterface.GetAllNetworkInterfaces()` and keeps the Ethernet and Wi-Fi ones that are not loopback and that have TCP/IP settings of their own (a key under `HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\<GUID>` or the matching `Tcpip6` key; each address family is written only when the adapter has settings for it, and an adapter with IPv6 settings only is kept, so its IPv6 servers are no way around the filter). Windows also reports network filters (such as "Ethernet 3-WFP Native MAC Layer LightWeight Filter-0000") and virtual switch ports as Ethernet adapters; they have no such key, cannot hold DNS servers, and are left out. It skips tunnel and PPP adapters and any adapter whose description names a VPN (it contains `VPN`, `TAP-Windows`, `WireGuard`, `Wintun`, `OpenVPN`, `Tailscale`, `ZeroTier`, `AnyConnect`, `Fortinet`, `GlobalProtect` or `Cloudflare WARP`, compared without regard to case). It reads each adapter's static servers from the `NameServer` values under `HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\<GUID>` and the matching `Tcpip6` key, where an empty value means the adapter takes its servers from the network. It writes with `SetInterfaceDnsSettings`, once for IPv4 (the active provider's two IPv4 addresses) and once with `DNS_SETTING_IPV6` (its two IPv6 addresses). Writing an empty server list puts the adapter back on the network's servers. After a write it reads the values back.
- `FileDnsBackend` (sandbox) uses `<sandbox>/network-services.json` in the same shape as the Mac's sandbox file, keyed by adapter GUID. An entry may carry `"ipv6": false` to describe an adapter without IPv6 settings.

**Which servers an adapter wants:** `DnsAdapter` has `HasIpv4` and `HasIpv6`. The servers wanted for an adapter are the active provider's IPv4 pair when it has IPv4 settings, then the IPv6 pair when it has IPv6 settings, matching what the backend writes. An adapter that has no key under the `Tcpip6` interfaces key has no IPv6 settings, so it gets and holds only the two IPv4 servers and no IPv6 write is ever made to it. An adapter that has IPv6 settings only gets and holds the two IPv6 servers, so it is not set again on every pass.

**Known providers:** the enforcer treats an adapter that holds any known provider's list for it, and has a saved original, as overridden, so an adapter still on the previous provider after a switch gets its originals back if the family servers stop answering. The saved originals of an adapter that already has a record are never replaced, so a switch never records the previous provider's servers as someone's original settings. When the providers file cannot be read, the family server list is empty and a pass behaves as if the family servers do not answer: it sets nothing and puts overridden adapters' originals back.

**One adapter at a time:** each adapter is written on its own. An adapter whose write fails, or whose read-back differs from what was written, gets its original servers back and is left alone for 10 minutes, so one adapter that refuses the change never stops the others from being protected. A pass in which nothing needs to change writes nothing. The registry change watch skips a key that does not exist.

**Putting the saved servers back:** the same one-adapter-at-a-time rule applies when the saved servers are written back, both while the family servers are unreachable and during an uninstall. Each adapter is written on its own, so one adapter that refuses never stops the others from being restored. During an uninstall the saved record is kept while any adapter still lacks its original servers, so a retry can finish the restore.

**Windows before version 2004:** `SetInterfaceDnsSettings` does not exist on those versions, so a write there fails as an ordinary failed write and is handled like any other failure above.

**Log wording:** the log sentences keep the Mac's wording, such as "for N network services", where N counts adapters.

The reachability check (`FamilyDNSProbe`), the three-failure rule, the 30-second fallback timer, the "family DNS unreachable" fallback that puts the saved servers back on sign-in Wi-Fi, the saving of originals in `savedDNS` before the first change, and the restore during an uninstall all follow the Mac design. A change notice from `NetworkChange.NetworkAddressChanged` or from the registry change watch runs a pass within about a second.

### ServiceGuard and the watchdog (`src/SiteBlock.Service/ServiceGuard.cs`)

**Purpose:** Keeps both services installed, set to start automatically and running, so stopping, disabling or deleting one is undone within 5 seconds. It does the Mac's LaunchdGuard job.

**Files:** `ServiceGuard.cs` holds the decisions. `ServiceControl.cs` holds the `IServiceControl` interface and the real implementation, `ScServiceControl`. It reads a service's settings from its registry key `HKLM\SYSTEM\CurrentControlSet\Services\<name>`, where the service control manager keeps them, because those value names (`Start`, `Type`, `ImagePath`, `ObjectName`, `DependOnService`, `DependOnGroup`, `DeleteFlag`) are the same in every Windows language. It changes settings with `sc.exe` (always from `%SystemRoot%\System32`, with a 10-second limit per command) and starts and stops services with `ServiceController`. `ServiceConfigReader`, in the same file, turns the registry values into the settings the guard compares, and has no Windows calls, so its tests run on every platform.

**Key Methods:**
- `EnsureRunning(ServiceJob job)` — runs these steps in order:
  1. **Restore the program files** (see below).
  2. **Read the service's settings** from the registry. A missing key means the service is missing. A service marked for deletion (`DeleteFlag` set, which happens when it is deleted while running) also counts as missing, because Windows removes it as soon as it stops; recreating it fails, and is retried, until Windows has done so. When the key cannot be opened or read, the guard cannot know what the settings are, so it changes none of them, logs "could not read the <name> service's settings" at most once a minute, and still starts the service if it is stopped.
  3. **Recreate a missing service** with `sc create`: own process, start automatically, run as LocalSystem, the program path `"C:\Program Files\SiteBlock\siteblockd.exe" --daemon` or `--watchdog`, then set its recovery actions. When the create fails, the guard logs the failure and does not try to start the service that pass.
  4. **Repair the start settings.** When the start type is not automatic, or the program path is wrong, the guard sets them back and sets the recovery actions again (restart after 5 seconds, three times, reset after 86,400 seconds). It logs "service start type repaired" only when every step worked.
  5. **Repair the run settings.** The guard also checks the service type (own process, code 0x10), the account (LocalSystem, also accepted as `NT AUTHORITY\SYSTEM`) and the dependencies on other services or service groups (none). When any one is wrong, it puts all three back with `sc config <name> type= own obj= LocalSystem depend= /` and logs "service account and dependencies repaired" when that worked. A setting that could not be read is left alone. A made-up dependency can keep a service from ever starting, and an account other than SYSTEM cannot edit the hosts file, which is why these are checked.
  6. **Start the service** when it is stopped, logging "service restarted". A service that is still starting or stopping is left to finish.
- The constructor takes an optional `isCancelled` check, which must return true once an uninstall has begun. `EnsureRunning` asks it before each step that writes, so a pass that began just before an uninstall never recreates or restores what the uninstaller is removing.
- `StopAndDelete(ServiceJob job, TimeSpan timeout)` — used by the uninstaller. It stops the service, waits up to the timeout, deletes it, and then reads the settings again. It reports the service gone only when that fresh read succeeds and shows the service missing; a failed read proves nothing, so it does not count as gone.

**Logging of failures:** a repair is logged only when every step of it worked. A failed repair, a failed create, a failed start and an unreadable service are each logged at most once a minute, with the time kept per message, and a message names the service so one service's lasting problem never hides the other's. The minute is measured with `Environment.TickCount64`, so setting the clock back cannot silence the log.

**Program files:** the programs are published as many files: a small launcher `.exe` plus its `.dll` files and the .NET runtime files. A deleted or renamed `.dll` would stop both services at their next start even when `siteblockd.exe` looks fine, so the guard compares every file in `C:\ProgramData\SiteBlock\backup\app\` with `C:\Program Files\SiteBlock\` by size and copies back each file that is missing or different. When `siteblockd.exe` itself was copied back it logs "siteblockd.exe restored from backup", and when any other file was copied back it logs "program files restored from backup". A backup with no `siteblockd.exe` counts as unusable and nothing is restored from it; that is logged only when the program itself is also gone. A copy that fails, for example because a running program holds the file open, is logged once a minute and tried again on the next pass. Each file is copied to a temporary name beside it and then moved over the target in one step, so a program that starts mid-restore never loads a half-written file, and the up to three guards that restore the same folder (the daemon's two and the watchdog's one) each finish whole files. `ProgramFolder.cs` holds this comparison and copy for both `ServiceGuard` and `AppGuard`.

**Watchdog loop (`siteblockd.exe --watchdog`, `src/SiteBlock.Service/Watchdog.cs`):** every 5 seconds read `state.json`; when `UninstallRule.WatchdogShouldStandDown` says a finished uninstall is recorded, do nothing; otherwise `EnsureRunning(Daemon)`. The watchdog opens `state.json` with read, write and delete sharing, so its read never makes the daemon's save fail (the daemon replaces the file by moving a new one over it, which Windows refuses while another handle lacks delete sharing). A file it cannot read counts as no finished uninstall, so the watchdog keeps guarding. A check that throws is logged as "watchdog check failed (<error type>)" at most once a minute, and the loop goes on, because a stopped watchdog would leave the daemon unguarded. The daemon runs `EnsureRunning(Watchdog)` on its own 5-second guard timer.

**Stopping:** both services accept the stop request, because the installer and the uninstaller must stop them. A person with administrator rights who stops one sees it start again within 5 seconds, because the other restarts it. This matches the Mac, where `launchctl bootout` of one job is undone by the other.

### AppGuard (`src/SiteBlock.Service/AppGuard.cs`)

**Purpose:** Keeps the tray app installed and running for the person at the screen, as [03-daemon-cli-app.md](03-daemon-cli-app.md) § AppGuard does on the Mac. Every 5 seconds:
1. **File check.** Every file in `C:\ProgramData\SiteBlock\backup\app\` is compared with the file of the same name in `C:\Program Files\SiteBlock\` by size, the same whole-folder comparison `ServiceGuard` makes, because the app is a launcher `.exe` plus `.dll` and .NET runtime files and a missing `.dll` breaks it as surely as a missing `.exe`. Each missing or different file is copied back and "tray app restored" is logged. A missing or incomplete backup stops only this restore (logged at most once a minute). The check in step 2 still runs, and an installed app is still kept running; only when there is no app at all is there nothing to start.
2. **Start-at-sign-in check.** The `SiteBlock` value under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` must hold the quoted path of `SiteBlockApp.exe`; it is rewritten when missing or different.
3. **Running check (production only).** When a user is signed in to the console session and the real app is not running in that session, the guard starts it as that user: it gets the user's token with `WTSQueryUserToken`, builds the user's environment with `CreateEnvironmentBlock`, and calls `CreateProcessAsUser` on the `winsta0\default` desktop, with a quoted command line so a path with spaces stays in one piece. The app then runs with the user's normal rights, not SYSTEM's. It logs "tray app restarted", and a failed start is logged with its Win32 error code.
   - **What counts as running:** only a `SiteBlockApp.exe` process in the console session whose full program path, read with `QueryFullProcessImageName`, is `C:\Program Files\SiteBlock\SiteBlockApp.exe`. Another program renamed to `SiteBlockApp.exe` cannot stand in for the app. A process whose path cannot be read counts as running, because starting a second app beside a real one would open its panel.
   - **Start spacing:** starts are at least 5 seconds apart, so the guard does not launch the app again while it is still coming up. A just-restored app skips this wait. After three starts in a row that each came within 30 seconds of the previous one, the app is closing right after it starts, so starts are one minute apart and the guard logs "the tray app keeps closing right after it starts; trying again once a minute" at most once a minute. Starts stay one minute apart until the guard sees the app still running 30 seconds or more after a start, which resets the count.

The once-a-minute log rule applies to each kind of failure separately, and the guard stops at once when an uninstall has begun.

### Uninstaller (`src/SiteBlock.Service/Uninstaller.cs`)

**Steps, in order (production):**
1. Save the state with `uninstalling = true`; stop the uninstall when this save fails.
2. Stop the `SiteBlockWatchdog` service, wait up to 10 seconds, and delete it. When the watchdog cannot be stopped and deleted, the uninstall stops here with exit code 1, and it is tried again after the service restarts.
3. Remove the hosts section, remove every owned browser policy value and list subkey, restore the saved DNS servers, and flush the DNS cache.
4. Stop every `SiteBlockApp.exe` process and delete the `Run` value.
5. Delete the backup folder, the state backup, the folder's entry in the system `PATH`, and the Start menu shortcut.
6. Start a detached, hidden `powershell.exe` (not `cmd.exe`) that waits 2 seconds, stops the `SiteBlock` service, waits up to 30 seconds for `siteblockd.exe` to exit, deletes the service with `sc.exe delete`, and then deletes `C:\Program Files\SiteBlock` and `C:\ProgramData\SiteBlock`, trying each folder up to 10 times with one second between tries. A child started by a service keeps running after the service stops, so it outlives the daemon. Before any deletion, the uninstaller checks that each of the two folder paths is fully qualified (it starts at a drive root and has no relative parts) and that its last part is `SiteBlock`, so a mistaken path can never make it delete another folder.

In sandbox mode steps 2, 4, 5 and 6 are replaced by deleting `<sandbox>/siteblock.pipe`, `<sandbox>/app/SiteBlockApp.exe` and the folder `<sandbox>/backup/app`, then exiting with code 0. The sandbox run never flushes the DNS cache.

---

## siteblock.exe CLI

**Purpose:** The same commands, output, options and exit codes as [03-daemon-cli-app.md](03-daemon-cli-app.md) § siteblock CLI and § Path rules in the app and CLI.

**Differences:**
- Passwords are read with `Console.ReadKey(intercept: true)`, so nothing shows while typing, and from the first line of standard input when input is redirected.
- Piped standard input is read as UTF-8, and a leading byte-order mark (the invisible character some programs put at the very start of text) is dropped. Output is written as UTF-8, and the console's code page (the setting that decides how the console shows characters) is restored when the program exits.
- `siteblock recover` must run from an elevated terminal; from a normal one the daemon answers `notRoot` with the Windows sentence from § SiteBlock.Core.
- The installer adds `C:\Program Files\SiteBlock` to the system `PATH`, so `siteblock` works in any new terminal.
- Exit code 2 means the service cannot be reached: the pipe does not exist or refuses the connection (`NotRunning`), or another program created the pipe and nothing was sent to it (`Untrusted`). In both cases the command line prints the client's sentence and stops, also in the middle of an `add` with several sites. For `Untrusted` it prints a second line, "Nothing was sent to it, so nothing you typed was shared.", because some commands ask for the password before they connect.

---

## Tray App (SiteBlockApp.exe)

### Structure

- `SiteBlock.AppLogic` holds every decision the app makes, with no window code: `StatusModel` (polling once a second while the panel is open and every 30 seconds otherwise, skipping an answer equal to the one shown), the panel state (not running, first block, normal, settings), the row model (which buttons, which line, which tone), the temporary unblock form model, the `Updater` flow and the `TabWatcher` loop. Each talks to the outside through an interface (`IDaemonClient`, `IBrowserTabs`, `IUpdateDownloader`, `IElevatedRunner`, `IClock`), so its tests run on the Mac with test doubles.
- `SiteBlockApp` is the WPF app (Windows Presentation Foundation, Microsoft's toolkit for desktop windows). It shows a tray icon with the Windows Forms `NotifyIcon`, and a panel window that binds to the AppLogic models. It runs as a single instance: the first copy holds the mutex (a named lock that only one program can hold at a time) `Local\SiteBlockApp.SingleInstance`, and a second start finds that the mutex is taken, signals the named event `Local\SiteBlockApp.OpenPanel`, and exits, which makes the first copy open its panel.

The status polling loop and the daily update check each survive a failed iteration: an error in one pass is caught, and the loop runs again at the next interval.

The tray app logs to `%LOCALAPPDATA%\SiteBlock\Logs\app.log`. A log file larger than 1 MB is renamed to `app.log.1` before the next line is written.

### The panel

The panel is a borderless window, 440 pixels wide at 100% scaling, that opens just above the tray icon (or beside it when the taskbar is on another edge, using the work area from `SystemParameters.WorkArea`) and hides when it loses focus, like the Windows clock and volume flyouts. On Windows 11 it uses the Mica backdrop (the frosted, see-through window material Windows 11 uses for its own panels, set with `DwmSetWindowAttribute` and `DWMWA_SYSTEMBACKDROP_TYPE`) and rounded corners; on Windows 10 it uses a solid background in the system's light or dark color. It follows the Windows light or dark app mode (`AppsUseLightTheme` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`) and switches when it changes. Text uses Segoe UI Variable, or Segoe UI on Windows 10. Its scroll bars are thin overlay bars with no track, so the see-through panel shows through.

Every screen, field, button label, message, banner, row line and countdown is the Mac's, from [03-daemon-cli-app.md](03-daemon-cli-app.md) § SiteBlock.app Menu Bar App, with the same `SiteTone` colors (brick red `#9E3A2F` / `#E08A78`, pine green `#3D6B4A` / `#8CC29B`, button fills `#9E3A2F` / `#B04A3D`), the same 7% and 13% fills and 22% and 30% edges, and the same lock icons drawn from the Segoe Fluent Icons font (or Segoe MDL2 Assets on Windows 10). The only differences:
- The "not running" screen tells the person to double-click `Install SiteBlock.cmd` again. Its explanation reads "While the service is stopped, nothing repairs the blocks or carries out unblocks. To start it again:" and its repair step reads "Open the SiteBlock folder you downloaded and double-click Install SiteBlock.cmd again. It asks Windows for administrator rights and repairs the install."
- The "not running" screen has a second form for `Untrusted`, shown when a status request or a command fails with it. Its headline is the client's sentence "Another program is answering in place of the SiteBlock service." Its explanation reads "SiteBlock sent it nothing, so nothing you typed was shared. To get SiteBlock back:" and its repair step reads "Restart the PC. If this message is still here afterwards, a program on this PC is posing as SiteBlock. Remove that program, then double-click Install SiteBlock.cmd again." `StatusModel` records which form applies in `DaemonConnection.AnotherProgramAnswers`, and `PanelModel.UnreachableExplanation` and `PanelModel.UnreachableRepair` give the two lines. A later status answer, or a later failure of the other kind, replaces the form shown. A command that fails with `Untrusted` also shows the client's sentence as an error next to the control that sent it, as a command that fails with `NotRunning` does.
- The row of a site whose permanent unblock is pending reads "Still blocked · unblocks in 29:41", the same wording as the Mac app.
- The note under the parts-of-sites choice reads "Works in Chrome, Firefox, Edge and Brave. Other browsers can only block whole sites."
- There is no Automation-permission banner, because Windows does not ask permission for UI Automation.
- The tray icon is the shield, or a shield with a slash when the service cannot be reached. Its right-click menu has "Open SiteBlock" and "Settings" and no Exit, because the app always stays running, as on the Mac.

### TabWatcher (`src/SiteBlock.AppLogic/TabWatcher.cs` and `src/SiteBlockApp/UiaBrowserTabs.cs`)

**Purpose:** Does the same job as the Mac's [03-daemon-cli-app.md](03-daemon-cli-app.md) § TabWatcher for Chrome, Edge and Brave: it sends a tab that is on a blocked site, or on a blocked part of a site, to SiteBlock's blocked page. That covers a tab that was open when the site was blocked, a tab on a connection the browser already had open, a browser that has not read its new block list yet, and a page that moved onto a blocked part of a site without loading.

**How it reads tabs:** UI Automation can read the address bar of each browser window, which shows the address of that window's visible tab. A page can only change its address without a load while it is the tab being looked at, so reading the visible tab of every window covers that case. `UiaBrowserTabs` (Windows) reads the tabs on each look of the watcher, which comes every 0.5 seconds while a path rule exists and every 4 seconds when only whole sites are blocked (`WatchedPathRule.CheckInterval`), while a rule exists and a browser runs:
1. List the processes named `chrome`, `msedge` and `brave`, and their top-level windows of class `Chrome_WidgetWin_1` that are visible and have a title.
2. In each window, find the address bar: the element whose class name is `OmniboxViewViews` and whose control type is Edit. The element is remembered per window, so the search runs once per window. Class names do not change with the browser's language, while visible names do.
3. Read its text with the Value pattern. Skip the window while the address bar has keyboard focus, because the person may be typing. Browsers hide `https://` and sometimes `www.`, so text with no scheme gets `https://` in front before it is matched.
4. Feed each process's windows to `TabReloadDecider`, with the window handle as the tab ID.
5. To send a tab to the blocked page, `TabWatcher` reads the window's address bar again and checks that the address still matches a rule. It then calls `IBrowserTabs.Open(processId, windowId, BlockedPage.Address(rule.DisplayText))`. `UiaBrowserTabs.Open` does this:
   - It gives the address bar keyboard focus with UI Automation's `SetFocus`. When the bar does not hold the focus afterwards (Windows refused to bring the window forward), it stops and throws without typing or pressing anything, because the Enter key goes to whatever holds the focus in the window and would otherwise reach the page, where it could submit a form.
   - It sets the bar's text with the Value pattern and posts `WM_KEYDOWN` and `WM_KEYUP` for `VK_RETURN` (the Enter key) to the browser window.
   - It waits up to 3 seconds for the bar to lose focus and to show an address that starts with the target's part up to the first comma, which proves the tab moved. The whole call has a 4-second limit.
   - When the tab did not move, it posts Escape to take the typed text back, only while the address bar holds the focus (sent to a page, Escape could close a dialog or leave full screen), logs "tab reader: sending a tab to the blocked page failed (...)" at most once a minute, and throws.
   When `Open` throws, `TabWatcher` presses the window's reload button instead (`IBrowserTabs.Reload`), which shows the browser's own block page once the browser knows the rule. The reload finds the window's toolbar button whose class name is `ReloadButton`. A button that offers UI Automation's Invoke pattern is invoked. Chrome's reload button offers only ExpandCollapse (for its menu) and ScrollItem, so it is pressed the way screen readers press it: the window's own MSAA tree (Microsoft Active Accessibility, the older Windows accessibility interface, read with `AccessibleObjectFromWindow` and `OBJID_CLIENT`) is asked what lies at the button's centre (`accHitTest`), and that object's default action, a press, is run only when its role is a button and its own MSAA position matches the reload button's UI Automation position to within 4 pixels. Asking the window's own tree means a window lying on top never gets the press, and a button marked off screen (a hidden toolbar) is never pressed. The press has a 3-second limit, so a browser that stopped answering cannot stall the watcher, and the MSAA objects it borrows from the browser are released at once.
6. A move that does not happen (the address cannot be read again, `Open` throws and the reload button cannot be found or pressed) is tried again 5 seconds later, with at most 3 tries in all at the same address (the first try and two retries); after that the tab is left alone until its address changes. A tab that is off the blocked part when its retry falls due, or that is missing from a look (for example because its address bar has keyboard focus), has left: its count is dropped, and a later return starts with all 3 tries. So is the count of every tab when no browser runs or no rule exists. The cap keeps a button that cannot be pressed from causing two tree searches every half second, and a move that worked but reported an error from repeating every half second.
7. The reader writes a line to `%LOCALAPPDATA%\SiteBlock\Logs\app.log` whenever what it sees changes (how many browser processes and windows, and how many addresses the last look read, how many address bars were not found and how many were skipped while focused), and, at most once a minute for each kind, a description of a failed search, read or press (with the press's own failure sentence): the class names, control types and UI Automation patterns of the browser's own controls. These lines hold counts and control names only, never an address, a domain or a path rule.

The same `TabRuleMatcher` and `TabReloadDecider` as the Mac are used, with the rule list `WatchedTabRules` from the status snapshot: one whole-site rule for each host of the browsers' block list, then the path rules, leaving out any entry whose own temporary unblock is open. `StatusModel` hands it to the watcher every time it applies a snapshot. `TabWatcher.SetRules` ignores a list equal to the current one. A changed list cuts the current wait short, so a newly blocked site is looked at at once, and the wait is chosen again for the new list.

The watcher writes these lines to the tray app's log: "sent a <browser name> tab to the blocked page" after a successful `Open`, and "reloaded a <browser name> tab on a blocked site or part of a site" after a reload. Neither names a rule or an address, because no site, address or path rule is ever written to a log (§ What Is the Same on Both Systems, item 7). `deniedBrowserNames` is always empty on Windows. A browser whose window exposes no address bar to UI Automation is skipped; its blocks then apply when a page loads.

**Poll timing:** with the panel closed, `StatusModel` polls the service at the smaller of 30 seconds and `SecondsUntilWatchedRulesChange` plus 1 second, so the watcher's rule list changes soon after a temporary unblock opens or closes or a waiting unblock ends. With the panel open it polls every second.

**Limits:** a background tab is caught when it becomes the visible tab. The window is briefly brought forward while its tab is moved, because the address bar can take typed text only in the window in front. Firefox is not watched, as on the Mac. The panel note for parts of sites is unchanged.

### Updater (`src/SiteBlock.AppLogic/Updater.cs`)

**Purpose:** The same job as [03-daemon-cli-app.md](03-daemon-cli-app.md) § Updater, with the same phases, banner sentences, timing (60 seconds after start, then every 24 hours, plus the Settings button) and "Not now" rule. The dismissed build is saved under `HKCU\Software\SiteBlock` as the DWORD `DismissedUpdateBuild`.

**Addresses:** `https://github.com/nokal123/SiteBlock/releases/download/windows-latest/version-windows.json` and `https://github.com/nokal123/SiteBlock/releases/download/windows-latest/SiteBlock-Windows.zip`, held in `UpdateCheck` as `WindowsVersionUrl` and `WindowsPackageUrl`. `UpdateCheck.Parse` takes the expected asset name, which is `SiteBlock-Windows.zip` for Windows.

**Installing:**
1. Download the zip into a new folder under the user's temp folder, with a 5-minute limit.
2. Check its SHA-256 against `version-windows.json`, unzip it, and check that it holds `SiteBlock\bin\siteblockd.exe`, `SiteBlock\bin\siteblock.exe`, `SiteBlock\bin\SiteBlockApp.exe`, `SiteBlock\scripts\install.ps1` and `SiteBlock\Install SiteBlock.cmd`. Any failure gives "The update didn't pass its checks, so nothing was installed." and deletes the folder.
3. Start `powershell.exe` with the `runas` verb, which makes Windows show the UAC prompt "Do you want to allow this app to make changes to your device?". The update step is passed to PowerShell with `-EncodedCommand` (the script given to PowerShell as Base64 text). The script first sets `PSModulePath` (the list of folders Windows PowerShell loads commands from) to Windows PowerShell's own two folders, `%ProgramFiles%\WindowsPowerShell\Modules` and `%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules`, a fixed list rather than the machine's setting, because a process started from PowerShell 7 carries 7's folders there, and Windows PowerShell 5.1 then cannot find commands written in PowerShell, such as `Get-FileHash`; `install.ps1` inherits the corrected list. The elevated PowerShell copies the zip into a fresh folder under `C:\ProgramData\SiteBlock\update-<random>` that only SYSTEM and Administrators can write, checks the SHA-256 of the copy again, unzips it there, and checks the layout again (the same five required files, read from `bin\<arch>\` for this PC's processor) before it runs that copy's `install.ps1`, writing its output to `C:\ProgramData\SiteBlock\Logs\update.log`. Checking again after the copy means a file swapped in the user's temp folder after the first check is never run as administrator. When either of the two checks fails, the elevated step runs nothing and exits with code 3, which the tray app shows as "The update didn't pass its checks, so nothing was installed." Any other non-zero exit code shows "The install didn't finish. Details are in C:\ProgramData\SiteBlock\Logs\update.log." When the elevated step cannot be started at all, the app shows "The installer couldn't be started, so nothing was installed." Pressing "No" in the UAC prompt gives "The update was cancelled." and changes nothing. The elevated PowerShell deletes nothing outside its own protected `update-<random>` folder. The app deletes its download folder in the person's temp folder itself once the update ends, because a recursive delete running as administrator in a folder the person can change could be led through a planted link (a junction, a folder that points to another folder) to other files.
4. `install.ps1` stops the old tray app, replaces the programs and restarts the services; the service's AppGuard then starts the new tray app as the signed-in user within 5 seconds. The elevated PowerShell is its own process, so the install finishes even though the old app is stopped.

**Limits:** the programs are not signed with a code-signing certificate, so the checksum proves the download is complete, not who made it, as on the Mac. Windows SmartScreen (the Windows check that warns about programs downloaded from the internet that few people have run) warns on the first install; the README and `INSTALL.txt` explain "More info" → "Run anyway".

---

## Installed Paths and Permissions

- Programs: `C:\Program Files\SiteBlock\` holding `siteblockd.exe`, `siteblock.exe`, `SiteBlockApp.exe` and the .NET runtime files they share.
- Backup of the programs: `C:\ProgramData\SiteBlock\backup\app\` (a full copy of the program folder).
- State: `C:\ProgramData\SiteBlock\state\state.json`; state backup: `C:\ProgramData\SiteBlock\backup\state.backup.json`.
- Logs: `C:\ProgramData\SiteBlock\Logs\siteblockd.log`, `watchdog.log`, and the update log `update.log`.
- Pipe: `\\.\pipe\siteblock`.
- Hosts file: `%SystemRoot%\System32\drivers\etc\hosts`.
- Browser policies: the four keys in § SiteBlock.Core, Windows browser policy rules.
- Local Group Policy copy of the browser policies: `C:\Windows\System32\GroupPolicy\Machine\Registry.pol` and `C:\Windows\System32\GroupPolicy\gpt.ini` (§ BrowserPolicyEnforcer).
- Services: `SiteBlock` and `SiteBlockWatchdog`.
- Start at sign-in: the `SiteBlock` value under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`.
- Start menu shortcut: `C:\ProgramData\Microsoft\Windows\Start Menu\Programs\SiteBlock.lnk`.

**Access lists:** `C:\ProgramData` lets ordinary users create files in new subfolders, so the installer and the service set an explicit access list on `C:\ProgramData\SiteBlock` that does not inherit from its parent: full control for SYSTEM and Administrators, read and run for Users. The `state` folder gives Users nothing, so other accounts cannot read the password hash. The backup folder `C:\ProgramData\SiteBlock\backup` gets the same list as the state folder, SYSTEM and Administrators only and not inheriting, because it holds `state.backup.json`, a copy of the state with the password hash. `install.ps1` sets all of these and the guard keeps them. `C:\Program Files\SiteBlock` keeps the default Program Files list, which already stops ordinary users from writing.

**The guard pass (`src/SiteBlock.Service/AclGuard.cs`):** on every guard pass the guard does the following, and it never throws; failures are logged at most once a minute, without any path.
1. It recreates any missing folder (the data, state, log, backup and program backup folders). When a file sits at a folder's path, it renames that file to `<name>.siteblock-moved-<random>` first, because a file at the path would make every save into the folder fail.
2. It checks the owner of the data, state and backup folders. An owner may always rewrite a folder's access list, so an owner other than SYSTEM or Administrators, such as an ordinary user who created `C:\ProgramData\SiteBlock` before the install, is replaced by Administrators and "<folder> owner repaired" is logged. `install.ps1` sets the same owner with `icacls /setowner`.
3. It compares the data, state and backup folders' access lists with the wanted ones and rewrites only those that differ, so a healthy system produces no writes and no log lines. Two lists match when both are protected or both are not and they hold the same entries in any order; the auto-inherited flags Windows adds on its own are ignored, so a list read back in a different order is not rewritten on every pass.
4. It checks each file directly in the state folder, and `state.backup.json`. A file that has access-list entries of its own, or that is protected from inheriting, is reset so it holds only what it inherits from its folder. An entry added to one file, such as "Users may read state.json", would otherwise survive any repair of the folder.
5. When SYSTEM is locked out of a folder or file, the guard takes ownership of it, in the same way as the hosts file takeover in § HostsEnforcer, and writes the list again. A file that vanishes mid-check, such as the temporary file the daemon renames into place when it saves the state, is skipped without a log line.

These lists stop ordinary users. An administrator keeps full control, as § Threat Model on Windows says.

**Sandbox:** `Paths.Sandbox(root)` puts every file under the given folder (`root/hosts`, `root/state/state.json`, `root/backup/state.backup.json`, `root/registry.json`, `root/policy-refreshes.log`, `root/GroupPolicy/Machine/Registry.pol`, `root/GroupPolicy/gpt.ini`, `root/network-services.json`, `root/app/SiteBlockApp.exe`, `root/backup/app/SiteBlockApp.exe`, `root/siteblock.pipe`, `root/logs/`), as the Mac's sandbox does.

---

## Install, Package and Release

**build.ps1** runs `dotnet publish` for `siteblockd`, `siteblock` and `SiteBlockApp` in Release mode, self-contained (the .NET runtime ships inside the folder, so the PC needs nothing installed), for one runtime (`win-x64` or `win-arm64`), into one shared output folder `windows/build/<rid>/`.

**package.ps1** builds both runtimes and writes `windows/dist/SiteBlock-Windows.zip` holding:

```
SiteBlock/
├── bin/x64/                 the programs for Intel and AMD PCs
├── bin/arm64/               the programs for Arm PCs
├── scripts/install.ps1
├── scripts/verify-install.ps1
├── Install SiteBlock.cmd
└── INSTALL.txt
```

and `windows/dist/version-windows.json` with the same fields as the Mac's `version.json` (`version` `1.0.<build>`, `build`, `displayVersion`, `commit`, `asset` `SiteBlock-Windows.zip`, `sha256`). The updater's layout check reads `bin\<arch>\` for the PC's own processor.

**Install SiteBlock.cmd** asks Windows for administrator rights (it starts itself again through PowerShell's `Start-Process -Verb RunAs` when it is not elevated), changes into its own folder with `pushd` (which also works for a network folder, because it gives the folder a temporary drive letter) and stops with a message when that fails, removes the "downloaded from the internet" mark (`Unblock-File`) only from the files in its own folder, runs `scripts\install.ps1` with `powershell -ExecutionPolicy Bypass`, then runs `verify-install.ps1`, and waits for a key press so the results can be read.

**install.ps1** (must run elevated; safe to run again for an upgrade or a repair):
1. Refuse to run unless elevated and unless the package holds all three programs for this PC's processor.
2. Stop `SiteBlockWatchdog`, then `SiteBlock`, then every `SiteBlockApp.exe` process. `state.json` is never touched.
3. Create the folders and set their access lists (§ Installed Paths and Permissions).
4. Copy the programs to `C:\Program Files\SiteBlock\` and to the backup folder.
5. Create or update both services with `sc.exe` (start automatically, LocalSystem, recovery actions), add the program folder to the system `PATH`, write the `Run` value, and create the Start menu shortcut.
6. Start `SiteBlock`, then `SiteBlockWatchdog`; wait up to 10 seconds for the pipe; run `siteblock status`; the service's AppGuard starts the tray app for the signed-in user.

**Version numbers:** `version.props` holds `WindowsSeries` (`1.0`), `WindowsSeriesFirstBuild` (`88`, the build number of the first Windows release, `1.0.0`) and `SiteBlockBuildNumber` (the release number, which started at 94, the build already published). `SiteBlockBuildNumber` is kept by hand: to release, raise it by one and push to `master`. It never goes down, because an installed copy takes an update only when the update's build is higher than its own. The version people see is `<WindowsSeries>.<max(0, SiteBlockBuildNumber - WindowsSeriesFirstBuild)>`, so each release raises it by one. `package.ps1` reads the three values from `version.props` and refuses a series that does not look like `1.0`, a first build that is not a whole number, and a release number that is not a whole number above 0. The workflow's "Check the build number" step also fails the run when the packaged `version-windows.json` says build 0, so a build 0 is never published. The programs read these numbers from their assembly metadata, and `siteblockd.exe --version` prints `siteblockd <version> (build <n>)`.

**GitHub workflow (`.github/workflows/windows.yml`):** runs on pushes to the `windows` and `master` branches that touch `windows/` or the workflow itself, on a `windows-2025` runner (a fresh Windows Server 2025 machine GitHub lends for each run, where the job has administrator rights). Each branch has its own concurrency group (a rule that lets only one run of the workflow go at a time for that group). A newer push cancels a run still in progress on the same branch, except on `master`, where a run is never cancelled, because stopping it between the two release steps would leave `windows-latest` out of step with the newest release:
1. Check out the code (only the newest commit, because the release number is read from `version.props`) and set up .NET 10.
2. Run every test project; failed tests become error annotations, as in the Mac workflow. Each annotation carries the whole failure message, with its lines joined with " | " and cut at 1,500 characters.
3. Run `package.ps1`, then check that the packaged `version-windows.json` does not say build 0.
4. Run `e2e.ps1`: a real install from the package on the runner, then the checks in § Testing.
5. Only on `master`, decide whether this is a release. The step downloads `version-windows.json` from the `windows-latest` release and runs `windows/scripts/release-check.ps1 <new> <published>`. The check prints `release` when the new build is higher than the published one and `skip` when the two are equal. It exits with code 1 when the new build is lower, or when either file's `build` is not a JSON whole number (text such as `"95"` and a decimal are refused). The step stops the run, with the reason as an error annotation, when the published file cannot be downloaded or the check fails. On `skip` it adds a notice titled "Not a release" that names the number to raise (`SiteBlockBuildNumber` in `windows/version.props`).
6. Only when the decision is `release`: create a release tagged `windows-v<version>`, not marked latest, with both files, and replace the files of the fixed release tagged `windows-latest` with the same two files, so the download link `https://github.com/nokal123/SiteBlock/releases/download/windows-latest/SiteBlock-Windows.zip` always gives the newest build. On a skipped push `windows-latest` keeps the last release's files. Neither release is marked latest, so the Mac's `releases/latest` links keep pointing at the Mac package.

**Download counts:** `windows/scripts/stats.sh` reads GitHub's public release data (no login) and prints one line per release for both systems, Mac and Windows. Each line shows the release's downloads (`SiteBlock.zip` or `SiteBlock-Windows.zip`, which count installs and updates) and its update checks (`version.json` or `version-windows.json`). Windows rows start with "win", and "win latest" is the fixed `windows-latest` release. The script prints a total for each system. It lives under `windows/` because the Mac package workflow rebuilds and republishes the Mac app whenever anything under `scripts/` changes on `master`, while the Windows workflow reacts only to `windows/` and its own file, so a change to this script never starts a Mac build. `scripts/stats.sh` is the Mac-only report described in [04-infrastructure.md](04-infrastructure.md).

---

## Threat Model on Windows

SiteBlock for Windows defends against the same thing as on the Mac: the PC's owner acting on impulse. Every item in [01-overview-and-data.md](01-overview-and-data.md) § Threat Model and Honest Limits applies, with Windows names: hand edits of the hosts file and moving it with `DataBasePath` are undone within 2 seconds; a stopped, disabled or deleted service comes back within 5 seconds; a deleted or closed tray app comes back within 5 seconds; a deleted or edited state file is rewritten from memory; DNS changes are undone within about a second; policy keys are rewritten on the next pass; the clock cannot shorten a wait; and five wrong passwords lock checks for 15 minutes.

**What SiteBlock cannot stop on Windows:**
- An administrator who stops both services within the same few seconds and then deletes their files or the state file, or who boots into Safe Mode, where the services do not run. The strongest setup is a standard (non-administrator) Windows account for daily use, with the administrator password held by someone else.
- An administrator who changes a service's security descriptor (the list of who may start, stop or change it, set with `sc sdset`). The guard does not check it.
- A VPN or a proxy that looks up names on the remote side, as on the Mac; the browsers' own block lists still apply in Chrome, Edge, Brave and Firefox.
- Chrome, Edge and Brave can ignore registry policies on a PC that is not managed by an organization only for a small set of policies (such as forced extensions); the block list and filter policies SiteBlock writes are not in that set. The end-to-end test checks that Chrome refuses a blocked site on the test machine.
- A blocked part of a site that shows for up to half a second before the tab is sent to the blocked page, a whole blocked site that a person opens after it was blocked, which can show for up to about 4 seconds when no path rule exists, and a background tab, which is caught when it becomes the visible tab.
- A running Chrome, Edge or Brave that has not yet read a changed policy. SiteBlock asks Windows to apply the Local Group Policy file so the browsers read it at once (§ BrowserPolicyEnforcer), but on Windows Home that file may not be applied, and the browsers then read a new list only at start or on their 15-minute timer, until the tab watcher moves the tab.

---

## Testing

The project's testing budget applies (see `CLAUDE.local.md`), and expected values come from the design, never from the code.

1. **SiteBlock.Core.Tests** ports the unit tests listed in [05-testing-and-operations.md](05-testing-and-operations.md) § Unit Tests, with the same expected values (providers-file tests check the rules of `Parse` and that the active provider is CleanBrowsing Family with its four addresses), and the integration tests take the expected family servers from the providers file (`Support/Expected.cs`: `FamilyServers`, `FamilyIpv4Servers`), plus `WindowsBrowserPolicyTests` for the registry contents of each browser, `PeerTests` for the admin rules and `PipeOwnerTests` for which pipe owners the client trusts.
2. **SiteBlock.Integration.Tests** starts the real `siteblockd` in sandbox mode with `--tick 0.2 --policy-fast` and runs the integration tests in [05-testing-and-operations.md](05-testing-and-operations.md) § Integration Tests against the sandbox hosts file, `registry.json` and `network-services.json`, over the real pipe and with the real `siteblock` CLI. It runs on the Mac and on Windows.
3. **SiteBlock.AppLogic.Tests** covers the panel's decisions: which screen shows, which form of the "not running" screen shows after `NotRunning` and after `Untrusted` (from a status request and from a command), each row's buttons, line and tone, the temporary unblock form rules, the update flow phases with a fake downloader and a fake elevated runner (including a checksum failure, a missing file in the package, and a cancelled UAC prompt), and the tab watcher loop with a fake `IBrowserTabs`.
4. **SiteBlock.Windows.Tests** (Windows only) runs `RegistryPolicyStore` against a throwaway key under `HKCU\Software\SiteBlockTest`, the access-list helper on a temp folder, `WindowsDnsBackend` in read-only mode, `UiaBrowserTabs` against a real Chrome window on the test machine, and the pipe owner check against real pipes. `PipeOwner.ReadOwnerSid` returns the Administrators group for a pipe that names it as the owner, the test's own account for a pipe that names that account, and nothing for a client that is not connected or whose connection lacks the "read permissions" right. A pipe that the elevated test process creates with the service's own access list and no owner named has the Administrators group as its owner, which is what lets a client accept a sandbox service. `DaemonClient` is also run against a stand-in pipe named `siteblock`, which is free because these tests run before the install: when the stand-in's owner is the test's own user account, the client reports `Untrusted` and the stand-in receives no bytes, and when its owner is the Administrators group, the stand-in receives the request. The same two outcomes hold for a stand-in pipe with another name that the client is pointed at through `SITEBLOCK_PIPE`, and for one whose name is passed to the client directly. `PipeOwnerTests` in SiteBlock.Core.Tests covers `PipeOwner.Refusal` on every platform: no owner gives `NotRunning`, a trusted owner gives no refusal, and any other owner gives `Untrusted`. On GitHub's Windows machine the tests that need an elevated process fail when the process is not elevated; on any other PC they are skipped.
5. **e2e.ps1** runs on GitHub's Windows machine after a real install from the package and checks (the pass notes of the last three kinds of check below are printed as GitHub notices):
   - both services run, and `siteblock status` answers;
   - `siteblock status` also answers for an account without administrator rights (`Test-StandardUserStatus`): the script creates a throwaway local account, runs `siteblock status` as that account, and deletes the account. Every other check runs as administrator, so this is the check that proves the tray app and an ordinary terminal can reach the service. A probe script run as the same account must read SYSTEM or Administrators as the owner of the service's pipe. The probe also tries to create two pipes of its own, one naming Administrators and one naming SYSTEM as the owner, and the check fails unless Windows refuses each one or gives it an owner the client does not trust. A control pipe that names the account itself as the owner must be created first, which shows that a refusal comes from the owner and not from a broken attempt;
   - `siteblock add youtube.com` with the password piped in puts `0.0.0.0 youtube.com` and `0.0.0.0 www.youtube.com` in the real hosts file, and the name lookup gives no real address for `www.youtube.com`. Windows' resolver (`Resolve-DnsName`) answers `0.0.0.0` and `::` from the hosts file, while the lookup programs use (`[System.Net.Dns]::GetHostAddresses`, behind it `getaddrinfo`) drops those answers and reports "no data"; either result counts as blocked, and `verify-install.ps1` uses the same rule;
   - the four browsers' registry keys hold the documented values;
   - Chrome, started headless on `https://www.youtube.com/`, shows its "blocked by your administrator" error (`ERR_BLOCKED_BY_ADMINISTRATOR`);
   - running Chrome refuses a newly blocked site (`Test-RunningChromeGetsNewBlock`): headless Chrome runs with the DevTools port 9334. A control navigation to `www.youtube.com` must end with `net::ERR_BLOCKED_BY_ADMINISTRATOR`. Then `siteblock add example.org` is run, and navigations through DevTools `Page.navigate` are made about every 2 seconds until one ends with `net::ERR_BLOCKED_BY_ADMINISTRATOR`, which must happen within 30 seconds. This proves the Local Group Policy copy and the refresh reach a browser that is already running;
   - deleting the hosts section is undone within 3 seconds, and pointing `DataBasePath` elsewhere is undone within 3 seconds;
   - stopping `SiteBlock`, setting it to Disabled, and deleting `SiteBlockWatchdog` are each undone within 10 seconds;
   - deleting `state.json` is undone within 3 seconds with the blocks kept;
   - every Ethernet adapter with TCP/IP settings of its own has the active provider's two IPv4 servers, read from the providers file (or the saved ones, logged as "family DNS unreachable", when the runner's network blocks them);
   - `siteblock unblock youtube.com` with a wrong password is refused, and a temporary unblock request shorter than the delay is refused without counting a wrong password;
   - the tray app process starts in the console session when a user is signed in there, and it is restarted within 10 seconds after it is stopped;
   - a second run of `install.ps1` (an upgrade) keeps the blocks, the password and the countdowns.
6. **Live tab-watcher tests** run only when the script itself runs in the console session where the tray app runs, and report a skip otherwise.
   - `Test-LiveTabWatcher` blocks `example.com/sbtabtest`, opens two visible Chrome windows (with the DevTools port 9333, the port Chrome opens so a script can control it) on example.com pages, and marks both pages with a script variable. It then moves the first page onto the blocked path with `history.pushState`. The test passes when the first tab is on a `data:text/html` address (the blocked page), the tray app's log gained exactly one move or reload line, and the second window kept its mark.
   - `Test-LiveWholeSite` opens a visible Chrome on `https://example.com/?whole` and then runs `siteblock add example.com`. The test passes when the tab is on a `data:text/html` address within 45 seconds and exactly one move or reload line was logged.
7. **Live update test** (`Test-LiveUpdate` in `e2e.ps1`): it builds `windows/tests/SiteBlock.UpdateProbe`, a test-only console program that runs the tray app's real `Updater`, `HttpUpdateDownloader` and `UacElevatedRunner` against addresses given on its command line (the shipped tray app never accepts other addresses). The script serves the run's package from a local `HttpListener` on `http://127.0.0.1:18765/` under a version file that claims the installed build plus 1000. It checks two things. A version file with a wrong checksum ends in "The update didn't pass its checks, so nothing was installed." and leaves no `SiteBlockUpdate-*` folder behind. A version file with the correct checksum installs, and afterwards the service still blocks youtube.com and accepts the password.

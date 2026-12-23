# LunaDNS: agent instructions

Windows and macOS tray app (.NET 8, C# 12) that routes selected domains through DoH and an SNI-splitting proxy. This repository is **public**: never commit personal data, machine details, private IPs, keys or unredacted reports.

Read before changing code: `docs/dev/architecture.md`, `CONTRIBUTING.md`. Build, test and packaging details: `docs/dev/building-and-testing.md`.

## Rules that keep users' machines safe

- Every system change goes through `INetworkConfigurator` and the change journal: plan, record, apply. If it cannot be undone from the journal, it does not ship.
- Touch only what LunaDNS created (NRPT comment `LunaDNS …`, `# LunaDNS` markers).
- Do not rename journal op or feature names: old entries on users' machines must stay revertible.
- The proxy refuses every host outside the routed domains. It never decrypts TLS and installs no certificate.

## Layout

- `src/LunaDns.Core`: platform-neutral logic. `src/LunaDns.App`: UI for both platforms. `src/LunaDns.Platform.Windows`, `src/LunaDns.Platform.MacOS`: system changes. `src/LunaDns.MacCli`: macOS command line.
- `data/domain-list.json`: source of the signed domain list.
- `docs/superpowers/`: specs and plans per version.

## Verify

Warnings are errors. Run what matches the change:

- `dotnet build -warnaserror`
- `dotnet test tests/LunaDns.Core.Tests`
- `dotnet test tests/LunaDns.App.Tests -f net8.0-windows` (macOS: `-f net8.0`)
- `dotnet test tests/LunaDns.Platform.Windows.Tests` (Windows) or `dotnet test tests/LunaDns.Platform.MacOS.Tests` (anywhere)

Do not set `LUNADNS_ADMIN_TESTS=1` without asking: those tests change real NRPT rules, hosts and proxy settings. A change to one platform is not verified on the other; say which one was not run.

## Conventions

- UI text is Vietnamese. Code, comments and commit messages are English, in the form `fix(app): … (0.16)`.
- A behaviour change updates both `docs/guide/` (Vietnamese) and `docs/guide/en/`.
- Releases follow `docs/dev/releasing.md`. Do not tag, sign or publish unless asked.

# Releasing

<sub>[Tiếng Việt](releasing.vi.md)</sub>

Releases are built by GitHub Actions from a version tag and land as a **draft**. Nothing is public until a maintainer publishes the draft.

## Steps

1. **Bump the version** in `src/LunaDns.App/LunaDns.App.csproj` (`<Version>x.y.z</Version>`). Every package reads it from there.
2. **Write release notes** at `docs/release-notes/vx.y.z.md`. They become the Release body. Keep them short: what changed, which file to download, known warnings (unsigned exe, SmartScreen, Smart App Control).
3. Commit, then tag and push:

```bash
git tag vx.y.z
git push origin main vx.y.z
```

4. **Wait for the `release` workflow** (`.github/workflows/release.yml`):
   - Job `release-macos` (`macos-latest`): checks the tag is `vX.Y.Z`, builds with `-warnaserror`, runs Core, Platform.MacOS and App (`net8.0`) tests, runs `build/publish-macos.sh`.
   - Job `release` (`windows-latest`): checks the tag matches `<Version>` and that the release notes file exists, builds, runs Core, Platform.Windows and App (`net8.0-windows`) tests, runs `build/publish.ps1`, then creates the draft with `gh release create --draft`.
   - Versions starting with `0.` are marked **prerelease** automatically.
5. **Test the draft assets by hand.** Download them (you are signed in as a maintainer, so you can see the draft), check `SHA256SUMS.txt`, and install on a clean machine. Windows Sandbox (`build/sandbox/LunaDNS.wsb`) works for the Setup exe and the portable zip.
6. **Sign the update manifest.** Check the tag commit is the merged one, then run `./build/sign-release.ps1 -Version X.Y.Z` (needs the key `~/.lunadns/release-2026a.pem`). Without `update-manifest.json` the app only opens the Release page instead of updating itself.
7. **Publish:**

```powershell
./build/publish-release.ps1 -Version X.Y.Z
```

The script does five things, and it stops at the first failure:

1. Downloads `update-manifest.json` from the draft and verifies it for exactly this version (`verify-release`). Then it reads the version the public index names now, shows the repository, the release and the index change (for example `0.17.0 -> 0.17.1`), and asks you to type the version. Anything else stops it before anything is public. It refuses when the index already names a newer version, so that a typo cannot roll every user back; pass `-AllowRollback` only to withdraw a bad release on purpose (see [Withdrawing a release](#withdrawing-a-release)).
2. Publishes the draft (`gh release edit --draft=false`). The Pre-release flag is left as it is.
3. Waits until the Setup exe is really downloadable.
4. Uploads the manifest to the `update-index` release, so the app sees the new version only after its files exist.
5. Downloads the index back the way the app does and verifies it again.

It is safe to run again after a failure in step 3 to 5: the same version as the index is not a rollback. It needs the `update-index` release (see [Update index](#update-index)).

To drop the prerelease flag and mark the release latest, after publishing:

```bash
gh release edit vx.y.z -R lunavo/LunaDNS --prerelease=false --latest
```

## Assets

| File | Built by |
|---|---|
| `LunaDNS-Setup-x.y.z.exe` | `build/publish.ps1` + Inno Setup (`build/installer/LunaDNS.iss`) |
| `LunaDNS-x.y.z-portable.zip` | `build/publish.ps1`; includes `build/HUONG-DAN.txt` with `{VERSION}` filled in |
| `SHA256SUMS.txt` | `build/publish.ps1` |
| `LunaDNS-x.y.z-macos-arm64.dmg`, `…-macos-x64.dmg` | `build/publish-macos.sh`; includes `build/HUONG-DAN-macOS.txt` |
| `SHA256SUMS-macos.txt` | `build/publish-macos.sh` |

GitHub also adds `Source code (zip)` and `Source code (tar.gz)` to every release. They contain no binaries. The [quick start](../guide/en/00-quick-start.md) warns users not to pick them.

## Things that bite

- **Drafts are invisible.** Only maintainers see a draft. Users opening the Releases page see nothing, and the app only sees a new version once the update index points at it (`publish-release.ps1` does that after publishing). If someone reports "no release", check `gh release list -R lunavo/LunaDNS`.
- **Tag and `<Version>` must match**, and `docs/release-notes/vx.y.z.md` must exist, or the Windows job fails before building.
- **A re-run needs a new tag** or deleting the old tag and draft first: `gh release create` fails if the release already exists.
- From 0.17 the in-app checker compares its own version with the one in the signed index, not with the list of releases. Apps up to 0.16.1 still read the GitHub API and ignore the tag `update-index`.

## Update index

The fixed release `update-index` (Pre-release, not an installer) holds one asset, `update-manifest.json`. It is a verbatim copy of the signed manifest of the newest version. Apps from 0.17 read only this file, from `https://github.com/lunavo/LunaDNS/releases/download/update-index/update-manifest.json`. There is no API call and no fallback: when the file cannot be read or verified, the app says it could not check.

Create it once, only when the maintainer decides:

```powershell
gh release create update-index -R lunavo/LunaDNS --prerelease --title "Update index" --notes "Signed pointer to the latest LunaDNS version, read by the app. Not an installer; download LunaDNS from the newest vX.Y.Z release."
```

Order for 0.17.0: create `update-index`, then run `publish-release.ps1` for 0.17.0. That run is the first time the index has content. Until then a 0.17.0 test build says it could not check.

### Withdrawing a release

Put the `update-manifest.json` of the last good version back on the index. Either run the script for that version, which verifies it, asks to confirm and reads the index back:

```powershell
./build/publish-release.ps1 -Version A.B.C -AllowRollback
```

or do it by hand:

```powershell
gh release download vA.B.C -R lunavo/LunaDNS --pattern update-manifest.json
gh release upload update-index update-manifest.json -R lunavo/LunaDNS --clobber
```

Machines on that good version then see "you have the latest". An app that is already showing the update bar for the bad version hides it at its next check (at start, every 24 hours, or "Kiểm tra cập nhật") and can no longer download it. Machines that already moved to the bad version do not go back by themselves.

### Known limit

Whoever keeps an old copy of the index (cache, CDN) can only make a machine miss the new version. They cannot force a fake or older version. The `issued` field is not used yet.
## Domain list (layer 2)

Built-in domain groups get extra domains from a `domains.json` file signed with ECDSA P-256 and attached to the `domain-list` release. The app downloads it 30 seconds after launch and every 24 hours; the privileged side (the app running as Admin on Windows, the background service on macOS) verifies it before applying it. The source is `data/domain-list.json`; CI runs `verify-source` on it.

Once:

1. `dotnet run --project tools/DomainListSigner -- keygen --out ~/.lunadns/domain-list-2026a.pem`
   (run from the repo root; the folder is created with owner-only access. Type a passphrase of at least 12 characters twice, input is hidden; back up the PEM file offline). Paste the printed public key into `DomainListKeys.Production` with keyId `2026a`, commit, merge, and ship an app release with that key. Until then every file is rejected (`UnknownKey`) and the app runs on the built-in list.
2. `gh release create domain-list --prerelease --title "Domain list" --notes "Signed domain list for LunaDNS (layer 2)."`
   Do not mark it *latest*. The tag is not vX.Y.Z, so the app's update checker ignores it.

Every update:

1. Edit `data/domain-list.json`, run `dotnet run --project tools/DomainListSigner -- verify-source data/domain-list.json`, merge.
2. `dotnet run --project tools/DomainListSigner -- sign --key ~/.lunadns/domain-list-2026a.pem --key-id 2026a --in data/domain-list.json --out artifacts/domains.json`
3. `gh release upload domain-list artifacts/domains.json --clobber`
4. Download and check: `gh release download domain-list -p domains.json -D /tmp/dl --clobber && dotnet run --project tools/DomainListSigner -- verify /tmp/dl/domains.json`

Limits: at most 64 KB per file, 200 domains per group, 1000 in total; the app only accepts a `serial` higher than the one it has. Layer 2 only adds to existing groups: it never removes built-in domains, never creates groups, and never touches domains the user added.

- **Withdraw a domain added by mistake:** remove it from `data/domain-list.json`, then sign and upload again (the new serial is higher).
- **Leaked key:** ship an app release that drops the old keyId and adds a new key.

## Signing (not done yet)

- **Windows:** the exe and Setup are not Authenticode-signed, so SmartScreen warns and Smart App Control on Windows 11 blocks them. The workflow has a placeholder for SignPath: sign `LunaDNS.exe` before Inno Setup packages it, then sign the Setup.
- **macOS:** builds are ad-hoc signed, not notarized. With an Apple Developer ID: sign with `codesign --options runtime` plus the .NET JIT entitlements, then `xcrun notarytool submit --wait` and `xcrun stapler staple` on each `.dmg`.

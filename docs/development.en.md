# Development and releases

**English** | [中文](development.md)

The commands to build, run the regression tests and render the screenshots are under [Building from source](../README.en.md#building-from-source) in the README.

## Continuous integration

GitHub Actions builds and runs the regression tests on every push, then cuts the network for real on a throwaway Windows VM (`app\e2e.ps1`, which runs only on a GitHub-hosted runner): with protection on and the core stopped, HTTPS, a plain IP, TCP and DNS must all fail; the core must come back by itself; turning protection off and restoring must leave no task or file behind. A second run installs ClashGuard 0.12.1 first and checks that this version takes it over completely. The screenshots are rendered from sample data too (Chinese and English); running the build workflow by hand with "screenshots" ticked commits that run's screenshots to its branch. Pushing a `v*` tag packages the zip and uploads it to that release. Before publishing, the maintainer runs `app\sign-release.ps1 -Tag vX.Y.Z` with their own private key to sign the zip and upload the signature; the in-app updater installs only releases with a valid signature. With a code-signing certificate, set `EXITLOCK_SIGN_PFX` (the .pfx) and `EXITLOCK_SIGN_PASSWORD` before `build.ps1` to sign ExitLock.exe itself with signtool (Windows SDK), so SmartScreen stops warning; without them the exe stays unsigned.

## Releasing a new version (maintainer)

Raise `<Version>` in `app\ExitLock.csproj`, commit and push it to main, then run in your clone:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File app\release.ps1 -DryRun   # the checks only: no tag, no upload, nothing published
powershell -NoProfile -ExecutionPolicy Bypass -File app\release.ps1           # the release (asks before publishing; -Yes does not ask)
```

`release.ps1` checks first: the GitHub CLI (`gh`, which `sign-release.ps1` uses too) is installed and signed in; you are on main with nothing uncommitted, at the same commit as origin/main; the tag `v<Version>` exists neither here nor on GitHub and no release has it; the version is newer than the latest release; the signing key is there; CI passed for this commit on main (it waits while CI runs and stops if it failed). It then pushes the tag, looks at the tag's CI run every 20 s (40 minutes at most; `-TimeoutMinutes` changes that), waits for the draft release with the zip, runs `app\sign-release.ps1 -Tag v<Version>` to sign it and upload the .sig, checks that the signature is on the release, shows the version, files, sizes and link, and once you confirm publishes the draft as the latest release. If a step fails after the tag is pushed, it says where things are (tag, CI run, draft, zip and signature) and how to go on: fix the cause (for a failed CI run, re-run its failed jobs on GitHub), then `app\release.ps1 -Resume -Tag v<Version>` continues from waiting for CI. Answering N at the question leaves a draft that the same command publishes later.

**Signing and publishing on GitHub:** once the signing key's text is a repository Actions secret (Settings → Secrets and variables → Actions → New repository secret, name `EXITLOCK_SIGNING_KEY`, value the whole text of `release-signing-key.xml`), pushing the tag `v<Version>` is enough: when the build, the tests and both end-to-end runs have passed, CI's release job signs the zip on the draft with that key, uploads the .sig and publishes the release as the latest. The key is only in that one step's environment: it is never written to disk and never appears in the log or an artifact. The release notes come from `docs/releases/v<Version>.md` (else GitHub generates them from the commits; notes already written on the draft are kept). To look a release over and publish it by hand, set the repository variable `EXITLOCK_RELEASE_DRAFT` to `true`: CI then signs and leaves the draft. Without the secret, sign and publish on your PC as above; with it, `release.ps1` still works and stops when it sees that CI has published. A key kept on GitHub can be used to sign a fake update if the GitHub account is taken over: turn on two-factor sign-in for it, and keep an offline copy of the key.

To check the update's rollback (the old version put back when the copy fails or the new version quits right after starting) on your own PC before a release, without publishing anything and without touching the installed program, see [`update-rollback-test.en.md`](update-rollback-test.en.md).

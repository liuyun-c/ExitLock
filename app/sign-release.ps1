<#
  Signs an ExitLock release zip for the in-app updater.

  The updater (app\Updater.cs) downloads <zip>.sig from the same release and checks it with the
  public key compiled into the app (app\ReleaseSignature.cs). A release without a valid .sig is not
  installed automatically. GitHub's SHA-256 alone would not do: anyone who can change the release
  page (push access, a stolen token) can change the zip and its checksum together, but cannot make
  a signature without the private key. The key is used here, on the maintainer's machine, or in CI
  only from a protected GitHub Environment (below), never as a plain repository secret.

    app\sign-release.ps1 -NewKey             # once: make the key pair, print the public key
    app\sign-release.ps1 -Zip <path.zip>     # writes <path.zip>.sig next to it
    app\sign-release.ps1 -Tag v0.6.1         # the zip CI attached to that (draft) release:
                                             # download it, sign it, upload the .sig (needs gh)

  The signed text is "ExitLock release", the zip's file name and its SHA-256 (lower-case hex),
  one per line (LF), as UTF-8; RSA PKCS#1 v1.5 with SHA-256. The file name carries the version,
  so a signed older release cannot be passed off as a newer one.

  The private key stays outside the repo (-KeyFile). Keep an offline copy: without it no later
  release can be installed through the in-app updater, and a new key means a release that people
  update to by hand.

  CI can sign too (.github/workflows/build.yml, job release): the maintainer puts the key file's
  text into the secret EXITLOCK_SIGNING_KEY of the GitHub Environment "release" - not into a
  repository secret, which any workflow run could read - and protects that environment in
  Settings > Environments > release: "Required reviewers" (themselves) and, under "Deployment
  branches and tags", only tags matching v* (the full click path is in the comment on that job and
  in the README). Each CI signing then waits for the maintainer's approval, so push access or a
  stolen token alone does not get a signed update; the maintainer's own account, or a token of
  theirs that may approve deployments, still could. The job runs
    app\sign-release.ps1 -Tag vX.Y.Z -KeyFromEnv -ExpectSha256 <SHA-256 of the zip CI built>
  which reads the key from that environment variable only: it is never written to disk and never
  printed (no message here includes any part of it). -ExpectSha256: the downloaded zip must be
  exactly that file, or nothing is signed.
#>
param(
    [switch]$NewKey,
    [string]$Zip,
    [string]$Tag,
    [string]$KeyFile = (Join-Path $env:USERPROFILE '.exitlock\release-signing-key.xml'),
    # The private key from the environment variable EXITLOCK_SIGNING_KEY (CI), not from -KeyFile.
    [switch]$KeyFromEnv,
    # Skip the check that the key matches the public key in app\ReleaseSignature.cs (tests only).
    [switch]$AnyKey,
    # Sign only if the zip's SHA-256 is this (hex; CI: the zip its build job made).
    [string]$ExpectSha256
)
$ErrorActionPreference = 'Stop'

function New-Rsa {
    $r = New-Object System.Security.Cryptography.RSACryptoServiceProvider
    $r.PersistKeyInCsp = $false
    return $r
}

function Get-PublicParts([string]$xml) {
    $m = [regex]::Match($xml, '<Modulus>([^<]+)</Modulus>')
    $e = [regex]::Match($xml, '<Exponent>([^<]+)</Exponent>')
    if (-not $m.Success -or -not $e.Success) { throw 'not an RSA key in XML form' }
    return @{ Modulus = $m.Groups[1].Value.Trim(); Exponent = $e.Groups[1].Value.Trim() }
}

if ($NewKey) {
    if (Test-Path -LiteralPath $KeyFile) { throw "$KeyFile exists; refusing to replace a signing key" }
    $dir = Split-Path -Parent $KeyFile
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072)
    $rsa.PersistKeyInCsp = $false
    [IO.File]::WriteAllText($KeyFile, $rsa.ToXmlString($true), (New-Object System.Text.UTF8Encoding($false)))
    # Only this user (and SYSTEM / Administrators) may read it.
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls.exe $KeyFile /inheritance:r /grant:r "*${me}:F" '*S-1-5-18:F' '*S-1-5-32-544:F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls failed on $KeyFile" }
    $pub = Get-PublicParts $rsa.ToXmlString($false)
    Write-Host "key written: $KeyFile"
    Write-Host 'Put these into app\ReleaseSignature.cs:'
    Write-Host ('Modulus  = "' + $pub.Modulus + '"')
    Write-Host ('Exponent = "' + $pub.Exponent + '"')
    Write-Host 'Back the key file up offline (a password manager, a USB stick): it cannot be recovered.'
    exit 0
}

if (-not $Zip -and -not $Tag) { throw 'give -Zip <file>, -Tag <vX.Y.Z> or -NewKey' }
if ($ExpectSha256 -and -not ($ExpectSha256 -match '^[0-9A-Fa-f]{64}$')) { throw "-ExpectSha256 should be 64 hex digits: $ExpectSha256" }
if ($KeyFromEnv) {
    $keyXml = $env:EXITLOCK_SIGNING_KEY
    $keyName = 'EXITLOCK_SIGNING_KEY'
    if (-not $keyXml -or -not $keyXml.Trim()) { throw 'the environment variable EXITLOCK_SIGNING_KEY is empty' }
} else {
    if (-not (Test-Path -LiteralPath $KeyFile)) { throw "no signing key at $KeyFile" }
    $keyXml = [IO.File]::ReadAllText($KeyFile)
    $keyName = $KeyFile
}
$key = New-Rsa
# The parser's own message could quote the text: say only that it is not a key.
try { $key.FromXmlString($keyXml.Trim()) } catch { throw "$keyName is not an RSA key in XML form (sign-release.ps1 -NewKey writes one)" }
if ($key.PublicOnly) { throw "$keyName holds no private key" }
$keyXml = $null

if (-not $AnyKey) {
    # The key must be the one the app checks with.
    $src = Join-Path $PSScriptRoot 'ReleaseSignature.cs'
    $cs = [IO.File]::ReadAllText($src)
    $mine = Get-PublicParts $key.ToXmlString($false)
    $m = [regex]::Match($cs, 'Modulus\s*=\s*"([^"]+)"')
    $e = [regex]::Match($cs, 'Exponent\s*=\s*"([^"]+)"')
    if (-not $m.Success -or $m.Groups[1].Value -ne $mine.Modulus -or $e.Groups[1].Value -ne $mine.Exponent) {
        throw "the key in $keyName is not the public key in $src"
    }
}

$work = $null
if ($Tag) {
    if (-not ($Tag -match '^v\d+\.\d+\.\d+$')) { throw "tag should look like v0.6.1: $Tag" }
    $work = Join-Path ([IO.Path]::GetTempPath()) ('exitlock-sign-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $name = "ExitLock-$Tag.zip"
    & gh release download $Tag --pattern $name --dir $work
    if ($LASTEXITCODE -ne 0) { throw "gh release download $Tag failed" }
    $Zip = Join-Path $work $name
}

$Zip = (Resolve-Path -LiteralPath $Zip).Path
$zipName = [IO.Path]::GetFileName($Zip)
if (-not ($zipName -match '^ExitLock-v\d+\.\d+\.\d+\.zip$')) { throw "unexpected zip name: $zipName" }
$sha = (Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($ExpectSha256 -and $sha -ne $ExpectSha256.ToLowerInvariant()) {
    throw "$zipName has SHA-256 $sha, not the expected $($ExpectSha256.ToLowerInvariant()) (the zip that was built): not signed"
}
$message = [Text.Encoding]::UTF8.GetBytes("ExitLock release`n$zipName`n$sha")
$sig = $key.SignData($message, 'SHA256')

# Check it the way the app will (public half only) before anything leaves this machine.
$check = New-Rsa
$check.FromXmlString($key.ToXmlString($false))
if (-not $check.VerifyData($message, 'SHA256', $sig)) { throw 'the new signature does not verify' }

$sigFile = $Zip + '.sig'
[IO.File]::WriteAllText($sigFile, [Convert]::ToBase64String($sig), (New-Object System.Text.ASCIIEncoding))
Write-Host "signed: $zipName"
Write-Host "sha256: $sha"
Write-Host "sig:    $sigFile"

if ($Tag) {
    & gh release upload $Tag $sigFile --clobber
    if ($LASTEXITCODE -ne 0) { throw "gh release upload $Tag failed" }
    Write-Host "uploaded $zipName.sig to $Tag"
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0

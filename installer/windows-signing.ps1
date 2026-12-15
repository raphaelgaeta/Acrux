# Code signing for the Windows release files, dot-sourced by the windows job of
# .github/workflows/release.yml on a "v*" tag (or a manual run with "sign").
#
# The certificate is Certum's Open Source Code Signing, in the SimplySign cloud:
# the private key never leaves Certum, which signs each file's digest. ssign (an
# independent client, MIT; github.com/Le-Syl21/ssign) does the Authenticode
# work and talks only to Certum (cloudsign.webnotarius.pl, time.certum.pl). Its
# login takes the account e-mail and a one-time code from the TOTP seed; both
# live in 1Password, read here by a read-only service account whose token is a
# secret of the "signing" environment, which waits for the maintainer's
# approval. The design, and what to do when something changes, is in CLAUDE.md
# ("A assinatura do Windows").

$ErrorActionPreference = 'Stop'

$OpExe = Join-Path $env:RUNNER_TEMP 'op\op.exe'
$SsignExe = Join-Path $env:RUNNER_TEMP 'ssign\bin\ssign.exe'

# Our own binaries in each publish folder. The rest is .NET's (signed by
# Microsoft) or third parties', and signing it would vouch for code we don't build.
$OwnFiles = [ordered]@{
    'out-setup' = 'Acrux.exe', 'Acrux.dll', 'Acrux.Core.dll'
    'out-cli'   = 'acrux.exe', 'Acrux.Cli.dll', 'Acrux.Core.dll'
    'out'       = , 'Acrux.exe'   # the single file
}

function Install-SigningTools {
    # 1Password CLI: the pinned zip, and the binary signed by AgileBits
    $zip = Join-Path $env:RUNNER_TEMP 'op.zip'
    Invoke-WebRequest $env:OP_CLI_URL -OutFile $zip -UseBasicParsing
    Assert-Sha256 $zip $env:OP_CLI_SHA256
    Expand-Archive $zip (Split-Path $OpExe) -Force
    $sig = Get-AuthenticodeSignature $OpExe
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '\bO=Agilebits\b') {
        throw "op.exe: $($sig.Status), signed by $($sig.SignerCertificate.Subject)"
    }
    & $OpExe --version

    # ssign, built from the crates that were read before they were pinned
    cargo install ssign --version $env:SSIGN_VERSION --locked --root (Split-Path (Split-Path $SsignExe))
    if ($LASTEXITCODE) { throw "cargo install ssign failed ($LASTEXITCODE)" }
    $cache = Join-Path ($env:CARGO_HOME ?? (Join-Path $HOME '.cargo')) 'registry\cache'
    foreach ($crate in @(
            @("ssign-$env:SSIGN_VERSION.crate", $env:SSIGN_CRATE_SHA256),
            @("$env:SSIGN_CORE_CRATE.crate", $env:SSIGN_CORE_CRATE_SHA256))) {
        $file = Get-ChildItem $cache -Recurse -Filter $crate[0] | Select-Object -First 1
        if (-not $file) { throw "$($crate[0]) is not in cargo's cache: did ssign's dependencies change?" }
        Assert-Sha256 $file.FullName $crate[1]
    }
    & $SsignExe --version
}

# The e-mail and the seed, in this step's environment only (ssign reads them
# from there; a later step doesn't see them). Masked, though nothing prints
# them: the log of a public repository is public.
function Enter-SigningSession {
    if (-not $env:OP_SERVICE_ACCOUNT_TOKEN) {
        throw 'OP_SERVICE_ACCOUNT_TOKEN is empty: is the job in the "signing" environment, with the secret set?'
    }
    $email = & $OpExe read $env:OP_EMAIL_REF
    if ($LASTEXITCODE -or -not $email) { throw "1Password: could not read $env:OP_EMAIL_REF" }
    $seed = & $OpExe read $env:OP_SEED_REF
    if ($LASTEXITCODE -or -not $seed) { throw "1Password: could not read $env:OP_SEED_REF" }
    Write-Output "::add-mask::$email"
    Write-Output "::add-mask::$seed"
    if ($seed -match 'secret=([A-Za-z2-7=]+)') { Write-Output "::add-mask::$($Matches[1])" }
    $env:CERTUM_EMAIL = $email
    $env:CERTUM_OTP = $seed
}

# ssign keeps the cloud session (a token good for ~20 min) between runs, so one
# login covers the files and, steps later, Inno Setup's calls: Certum refuses
# a code used twice, and a second login within the same 30 s would reuse it.
# Removed after the last signature; the runner is thrown away anyway.
function Remove-SigningSession {
    foreach ($base in $env:XDG_RUNTIME_DIR, $(if ($env:HOME) { Join-Path $env:HOME '.cache' }), [IO.Path]::GetTempPath()) {
        if ($base) { Remove-Item (Join-Path $base 'ssign') -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

function Get-OwnFiles {
    foreach ($dir in $OwnFiles.Keys) {
        foreach ($name in $OwnFiles[$dir]) {
            $path = Join-Path $dir $name
            if (-not (Test-Path $path)) { throw "$path is missing: did a publish change its files?" }
            (Resolve-Path $path).Path
        }
    }
}

function Invoke-Ssign([string[]] $Files) {
    & $SsignExe -n Acrux -u https://github.com/raphaelgaeta/Acrux @Files
    if ($LASTEXITCODE) { throw "ssign failed ($LASTEXITCODE)" }
}

# What Inno Setup runs to sign setup, the uninstaller and setup's temporary
# self-copies as it compiles ($q is a quote and $f the file, for Inno).
function Get-InnoSignTool {
    'ssign=$q' + $SsignExe + '$q -n Acrux -u https://github.com/raphaelgaeta/Acrux $f'
}

# Valid, by our certificate, and timestamped: the timestamp keeps the
# signature valid after the certificate expires.
function Assert-Signed([string[]] $Files) {
    foreach ($file in $Files) {
        $sig = Get-AuthenticodeSignature $file
        if ($sig.Status -ne 'Valid') { throw "${file}: $($sig.Status), $($sig.StatusMessage)" }
        if ($sig.SignerCertificate.Thumbprint -ne $env:SIGNING_CERT) {
            throw "${file}: signed by $($sig.SignerCertificate.Subject) ($($sig.SignerCertificate.Thumbprint))"
        }
        if (-not $sig.TimeStamperCertificate) { throw "${file}: no timestamp" }
        "signed and timestamped: $file"
    }
}

function Assert-Sha256([string] $Path, [string] $Expected) {
    $hash = (Get-FileHash $Path -Algorithm SHA256).Hash
    if ($hash -ne $Expected) { throw "$(Split-Path $Path -Leaf): sha256 $hash, expected $Expected" }
}

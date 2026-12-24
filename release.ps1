# Signs a release manifest and publishes it with the DMG, and the MSI if there is one, to this repo's releases.
# Needs PowerShell 7 (.NET 8), gh signed in, and the private key at %USERPROFILE%\.agentpulse\release-signing-key.p8.
param(
 [Parameter(Mandatory)][string]$Version,
 [string]$Msi, # leave out for a Mac-only release
 [Parameter(Mandatory)][string]$Dmg,
 [string]$Notes="AgentPulse $Version", # one line, shown inside the apps
 [string]$NotesFile, # Markdown for the release page; defaults to $Notes
 [string]$Key="$env:USERPROFILE\.agentpulse\release-signing-key.p8",
 [switch]$DryRun
)
$ErrorActionPreference='Stop'
$repo='mehedee/agent-pulse'
$base="https://github.com/$repo/releases/download/v$Version/"
function Asset($file){
 $f=Get-Item $file
 [ordered]@{url=$base+$f.Name;sha256=(Get-FileHash $f -Algorithm SHA256).Hash.ToLower();size=$f.Length}
}
$manifest=[ordered]@{version=$Version;notes=$Notes;published=(Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ');mac=Asset $Dmg}
if($Msi){$manifest.win=Asset $Msi}
$dir=Join-Path $PSScriptRoot "out\release-$Version"; New-Item -Force -Type Directory $dir | Out-Null
$json=[Text.Encoding]::UTF8.GetBytes(($manifest|ConvertTo-Json -Depth 4))
[IO.File]::WriteAllBytes("$dir\manifest.json",$json)

$ec=[Security.Cryptography.ECDsa]::Create()
try{
 $ec.ImportPkcs8PrivateKey([IO.File]::ReadAllBytes($Key),[ref]0)
 # IEEE P1363 = raw r||s, the format both apps verify.
 $sig=$ec.SignData($json,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
 $pub=$ec.ExportParameters($false); $raw=[byte[]]($pub.Q.X+$pub.Q.Y)
 if([Convert]::ToBase64String($raw) -ne 'zKEOeKC0RzKxXAjSeq3uxd641vxJrViRP6kgjroD1rFkglVQdoCGbLjD8bw7JwpLoYWg5+lOKSiYPGCtc/0+iQ=='){throw 'Signing key does not match the public key built into the apps.'}
 if(-not $ec.VerifyData($json,$sig,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)){throw 'Signature self-check failed.'}
}finally{$ec.Dispose()}
Set-Content "$dir\manifest.json.sig" ([Convert]::ToBase64String($sig)) -NoNewline -Encoding ascii
Get-Content "$dir\manifest.json"
if($DryRun){"Dry run: not published.";return}
$page=if($NotesFile){@('--notes-file',(Resolve-Path $NotesFile).Path)}else{@('--notes',$Notes)}
$files=@($Msi,$Dmg)|Where-Object{$_}
gh release create "v$Version" @files "$dir\manifest.json" "$dir\manifest.json.sig" --repo $repo --title "AgentPulse $Version" @page
if($LASTEXITCODE){throw 'gh release create failed'}

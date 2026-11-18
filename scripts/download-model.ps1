<#
.SYNOPSIS
    Downloads the local translation model used by Lens (about 870 MB, one time).

.DESCRIPTION
    Model: Helsinki-NLP/opus-mt-tc-big-en-tr (CC-BY-4.0), ONNX int8 export by onnx-community.
    Pinned to a fixed revision; the ONNX files are checked against their SHA256 and the small files
    against their size, so a changed or corrupted download is rejected.

.PARAMETER Destination
    Target folder. Defaults to %APPDATA%\Lens\models\opus-mt-tc-big-en-tr (what Lens expects).
#>
param(
    [string]$Destination = (Join-Path $env:APPDATA 'Lens\models\opus-mt-tc-big-en-tr')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar on.

$Repository = 'onnx-community/opus-mt-tc-big-en-tr'
$Revision = 'ce128ea834a090aca240e4e113e7756e06cc78e0'

$Files = @(
    @{ Path = 'config.json';                         Size = 1099;      Sha256 = $null }
    @{ Path = 'source.spm';                          Size = 796953;    Sha256 = $null }
    @{ Path = 'vocab.json';                          Size = 1501287;   Sha256 = $null }
    @{ Path = 'onnx/encoder_model_int8.onnx';        Size = 135730164; Sha256 = '58bfc076347346049a52a8d53b1f6e4664af74e9737aded374d7d1f78805f46e' }
    @{ Path = 'onnx/decoder_model_merged_int8.onnx'; Size = 395716769; Sha256 = '23223bce303d925b119ec905b9422a2814e7ad5f96275407be1d387b13879147' }
    @{ Path = 'onnx/decoder_with_past_model_int8.onnx'; Size = 382532777; Sha256 = '820a0914ab7178047e89a7e1c4cd76a32acec7afba69c4add2bb197cc3beda99' }
)

function Test-ModelFile([string]$File, $Expected) {
    if (-not (Test-Path $File)) { return $false }
    if ((Get-Item $File).Length -ne $Expected.Size) { return $false }
    if ($Expected.Sha256 -and (Get-FileHash $File -Algorithm SHA256).Hash.ToLowerInvariant() -ne $Expected.Sha256) { return $false }
    return $true
}

foreach ($entry in $Files) {
    $target = Join-Path $Destination $entry.Path
    if (Test-ModelFile $target $entry) {
        Write-Host "ok        $($entry.Path)"
        continue
    }

    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    $url = "https://huggingface.co/$Repository/resolve/$Revision/$($entry.Path)"
    $partial = "$target.partial"
    $mb = [math]::Round($entry.Size / 1MB, 1)
    Write-Host "download  $($entry.Path) ($mb MB)"
    Invoke-WebRequest -Uri $url -OutFile $partial -UseBasicParsing

    if (-not (Test-ModelFile $partial $entry)) {
        Remove-Item $partial -Force
        throw "Verification failed for $($entry.Path): size or SHA256 does not match the pinned revision."
    }

    Move-Item $partial $target -Force
    Write-Host "verified  $($entry.Path)"
}

Write-Host ""
Write-Host "Model ready in $Destination"

param(
  [Parameter(Mandatory=$true)]
  [string]$TexFile
)

$ErrorActionPreference = "Stop"
$plantillasDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = (Resolve-Path "$plantillasDir\..\..").Path.Replace('\', '/')

$texFull = (Resolve-Path $TexFile).Path
$texName = Split-Path -Leaf $texFull

$engine = "-pdf"
if (Select-String -Path $texFull -Pattern "fontspec|estilo_catastro" -Quiet) {
    $engine = "-lualatex"
}

$img = if ($env:TEX_IMAGE) { $env:TEX_IMAGE } else { "texlive/texlive:latest" }

# Ruta relativa desde projectRoot
$relDir = (Split-Path -Parent $texFull).Substring((Resolve-Path "$plantillasDir\..\..").Path.Length).Trim('\/').Replace('\', '/')
$relTex = "$relDir/$texName"

Write-Host "Compilando $relTex con $engine usando $img..."
docker run --rm -v "${projectRoot}:/w" -w /w $img latexmk $engine -outdir="/w/$relDir" -interaction=nonstopmode -halt-on-error "$relTex"
docker run --rm -v "${projectRoot}:/w" -w /w $img latexmk -c -outdir="/w/$relDir" "$relTex"

Write-Host "Compilado con éxito: $($texFull -replace '\.tex$', '.pdf')"

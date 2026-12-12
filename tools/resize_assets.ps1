# Export the source keycap masters in assets-src/ at the exact pixel size the HUD shows them.
# CS2's center panel ignores <img width/height> and draws PNGs at native size, so size is baked in here.
# Uses System.Drawing (built into Windows PowerShell), no extra installs. Windows only.
param(
    [string]$Src = (Join-Path $PSScriptRoot "../assets-src"),
    [string]$Out = (Join-Path $PSScriptRoot "../assets"),
    [int]$Key = 30          # square key edge; wide keys are 2x wide; verdict pills scale to the same height
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null

function Resize-Png([string]$in, [string]$out, [int]$w, [int]$h) {
    $img = [System.Drawing.Image]::FromFile((Resolve-Path $in))
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $attr = New-Object System.Drawing.Imaging.ImageAttributes
    $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)   # no dark fringe at the edges
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, $w, $h), 0, 0, $img.Width, $img.Height, [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $g.Dispose(); $img.Dispose()
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$n = 0
foreach ($f in Get-ChildItem $Src -Filter *.png) {
    $img = [System.Drawing.Image]::FromFile($f.FullName)
    $ratio = $img.Width / $img.Height
    $img.Dispose()
    if ($f.Name -like 'v_*') { $h = [int]($Key * 0.9) } else { $h = $Key }
    $w = [int][math]::Round($h * $ratio)
    Resize-Png $f.FullName (Join-Path $Out $f.Name) $w $h
    $n++
}
Write-Host "resized $n images to height $Key into $Out"

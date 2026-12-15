# Gera assets\b-explorer.ico com o ícone do B.Labs (o mesmo de img/b/explorer.svg no site lbranquinho.com):
# squircle (superelipse n = 5) com o gradiente #2563EB -> #22D3EE a 45 graus, fio de luz branco por dentro (some
# abaixo de 24 px) e o glifo branco: o painel de origem cheio, o de destino vazado e a seta da cópia entre eles.
# Coordenadas no quadro de 100, como no SVG. Cada tamanho é desenhado em 4x e reduzido. Entradas PNG.
#   tools\make-icon.ps1                 grava assets\b-explorer.ico
#   tools\make-icon.ps1 -Preview <pasta> grava também um PNG de cada tamanho na pasta
param([string]$Preview)
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'assets\b-explorer.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-Squircle([single]$x0, [single]$y0, [single]$size) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $n = 5.0; $k = 192
    $pts = New-Object 'System.Drawing.PointF[]' $k
    for ($i = 0; $i -lt $k; $i++) {
        $t = 2 * [Math]::PI * $i / $k
        $c = [Math]::Cos($t); $s = [Math]::Sin($t)
        $x = [Math]::Sign($c) * [Math]::Pow([Math]::Abs($c), 2 / $n)
        $y = [Math]::Sign($s) * [Math]::Pow([Math]::Abs($s), 2 / $n)
        $pts[$i] = New-Object System.Drawing.PointF ([single]($x0 + $size / 2 * (1 + $x))), ([single]($y0 + $size / 2 * (1 + $y)))
    }
    $p.AddPolygon($pts)
    , $p
}

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    , $p
}

function New-Png([int]$size) {
    $ss = 4
    $big = $size * $ss
    $u = [single]($big / 100.0)   # uma unidade do quadro de 100
    $bmp = New-Object System.Drawing.Bitmap $big, $big, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # fundo: gradiente de cima à esquerda para baixo à direita
    $tile = New-Squircle 0 0 $big
    $rect = New-Object System.Drawing.RectangleF 0, 0, $big, $big
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(0x25, 0x63, 0xEB)), ([System.Drawing.Color]::FromArgb(0x22, 0xD3, 0xEE)), ([single]45), $true
    $g.FillPath($grad, $tile)

    # fio de luz: branco 34% em cima, sumindo até a metade
    if ($size -ge 24) {
        $rim = New-Squircle ([single](0.8 * $u)) ([single](0.8 * $u)) ([single](98.4 * $u))
        $lr = New-Object System.Drawing.RectangleF 0, 0, $big, ([single]($big / 2))
        $lb = New-Object System.Drawing.Drawing2D.LinearGradientBrush $lr, ([System.Drawing.Color]::FromArgb(87, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), ([single]90)
        $lb.WrapMode = 'TileFlipX'
        $lpen = New-Object System.Drawing.Pen $lb, ([single](1.6 * $u))
        $g.SetClip($lr)
        $g.DrawPath($lpen, $rim)
        $g.ResetClip()
    }

    # glifo
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single](7.5 * $u))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.FillPath($white, (New-RoundRect (17 * $u) (27 * $u) (22 * $u) (46 * $u) (5 * $u)))
    $g.DrawPath($pen, (New-RoundRect (64.75 * $u) (30.75 * $u) (18.5 * $u) (38.5 * $u) (4 * $u)))
    $chev = New-Object 'System.Drawing.PointF[]' 3
    $chev[0] = New-Object System.Drawing.PointF ([single](47 * $u)), ([single](41 * $u))
    $chev[1] = New-Object System.Drawing.PointF ([single](55 * $u)), ([single](50 * $u))
    $chev[2] = New-Object System.Drawing.PointF ([single](47 * $u)), ([single](59 * $u))
    $g.DrawLines($pen, $chev)
    $g.Dispose()

    # reduz para o tamanho final
    $small = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g2 = [System.Drawing.Graphics]::FromImage($small)
    $g2.InterpolationMode = 'HighQualityBicubic'
    $g2.PixelOffsetMode = 'HighQuality'
    $g2.CompositingQuality = 'HighQuality'
    $g2.Clear([System.Drawing.Color]::Transparent)
    $g2.DrawImage($bmp, 0, 0, $size, $size)
    $g2.Dispose()
    $bmp.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $small.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $small.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = @(); foreach ($s in $sizes) { $pngs += , (New-Png $s) }

if ($Preview) {
    New-Item -ItemType Directory -Force $Preview | Out-Null
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        [System.IO.File]::WriteAllBytes((Join-Path $Preview ("b-explorer-" + $sizes[$i] + ".png")), $pngs[$i])
    }
}

$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Dispose()
Write-Output "OK: $out"

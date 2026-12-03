# Gera assets\hourglass.ico (16/24/32/48/64/256 px, entradas PNG).
# Só precisa rodar de novo se quiser mudar o desenho do ícone.
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$out = Join-Path $root 'assets\hourglass.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-Frame([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 32.0, $size / 32.0)
    $wood = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(110, 70, 35))
    $g.FillRectangle($wood, 5, 1.5, 22, 4.5)
    $g.FillRectangle($wood, 5, 26, 22, 4.5)
    $glass = [Drawing.PointF[]]@(
        (New-Object Drawing.PointF 8, 6), (New-Object Drawing.PointF 24, 6), (New-Object Drawing.PointF 17.4, 16),
        (New-Object Drawing.PointF 24, 26), (New-Object Drawing.PointF 8, 26), (New-Object Drawing.PointF 14.6, 16))
    $g.FillPolygon((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(230, 242, 255))), $glass)
    $sand = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(240, 170, 50))
    $g.FillPolygon($sand, [Drawing.PointF[]]@((New-Object Drawing.PointF 11, 10), (New-Object Drawing.PointF 21, 10), (New-Object Drawing.PointF 16, 15)))
    $g.FillPolygon($sand, [Drawing.PointF[]]@((New-Object Drawing.PointF 16, 19.5), (New-Object Drawing.PointF 22.5, 25.5), (New-Object Drawing.PointF 9.5, 25.5)))
    $g.FillRectangle($sand, 15.4, 15, 1.2, 5)
    $g.DrawPolygon((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(50, 90, 140)), 1.4), $glass)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    if ($size -ge 256) {
        # 256 px: PNG (padrão do Windows Vista+)
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    } else {
        # tamanhos menores: DIB 32 bits clássico (o .NET Framework não lê PNG nesses)
        $bw = New-Object IO.BinaryWriter $ms
        $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
        $bw.Write([uint32]40); $bw.Write([int32]$size); $bw.Write([int32]($size * 2))
        $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
        $bw.Write([uint32]($size * $size * 4 + $maskStride * $size))
        $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
        for ($y = $size - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $size; $x++) {
                $c = $bmp.GetPixel($x, $y)
                $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
            }
        }
        for ($y = $size - 1; $y -ge 0; $y--) {
            $row = New-Object byte[] $maskStride
            for ($x = 0; $x -lt $size; $x++) {
                if ($bmp.GetPixel($x, $y).A -eq 0) { $row[[int][Math]::Floor($x / 8)] = $row[[int][Math]::Floor($x / 8)] -bor (0x80 -shr ($x % 8)) }
            }
            $bw.Write($row)
        }
        $bw.Flush()
    }
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 256
$images = foreach ($s in $sizes) { , (New-Frame $s) }
$fs = [IO.File]::Create($out)
$w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
Write-Host "OK -> $out"

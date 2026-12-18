param([switch]$Additional)

$ErrorActionPreference='Stop'
# Regenerates Assets/Formats icons from the format icon sheet. Requires Windows PowerShell 5.1;
# System.Drawing becomes a compile reference there, while PowerShell 7 needs extra assemblies.
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class FormatIconExtractor
{
    public static int[][] FindIcons(string input)
    {
        using (var source = new Bitmap(input))
        {
            int w = source.Width, h = source.Height;
            var data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buffer = new byte[data.Stride * h];
            Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
            source.UnlockBits(data);
            double r, g, b;
            Background(buffer, data.Stride, w, h, out r, out g, out b);
            var mask = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = y * data.Stride + x * 4;
                    double dr = buffer[p + 2] - r, dg = buffer[p + 1] - g, db = buffer[p] - b;
                    mask[y * w + x] = Math.Sqrt(dr * dr + dg * dg + db * db) > 78;
                }
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            var boxes = new List<int[]>();
            for (int i = 0; i < mask.Length; i++)
            {
                if (!mask[i] || seen[i]) continue;
                int minX = w, minY = h, maxX = -1, maxY = -1, area = 0;
                stack.Push(i); seen[i] = true;
                while (stack.Count > 0)
                {
                    int p = stack.Pop();
                    int x = p % w, y = p / w;
                    area++;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    if (x > 0 && mask[p - 1] && !seen[p - 1]) { seen[p - 1] = true; stack.Push(p - 1); }
                    if (x < w - 1 && mask[p + 1] && !seen[p + 1]) { seen[p + 1] = true; stack.Push(p + 1); }
                    if (y > 0 && mask[p - w] && !seen[p - w]) { seen[p - w] = true; stack.Push(p - w); }
                    if (y < h - 1 && mask[p + w] && !seen[p + w]) { seen[p + w] = true; stack.Push(p + w); }
                }
                if (area > 1500) boxes.Add(new int[] { minX, minY, maxX - minX + 1, maxY - minY + 1, area });
            }
            boxes.Sort((a, c) => c[4].CompareTo(a[4]));
            return boxes.ToArray();
        }
    }

    public static byte[] Extract(string input, int x, int y, int w, int h, double padding, int size, Rectangle? tile = null)
    {
        using (var source = new Bitmap(input))
        {
            double r, g, b;
            SampleCorners(source, out r, out g, out b);
            int content = Math.Max(w, h);
            int side = content + (int)Math.Round(content * padding) * 2;
            int cx = x + w / 2, cy = y + h / 2;
            int x0 = cx - side / 2, y0 = cy - side / 2;
            Rectangle bounds = tile ?? new Rectangle(0, 0, source.Width, source.Height);
            var alphaMap = new double[side * side];
            var colors = new Color[alphaMap.Length];
            double low = tile.HasValue ? 16 : 26, high = tile.HasValue ? 52 : 78;
            for (int j = 0; j < side; j++)
                for (int i = 0; i < side; i++)
                {
                    int sx = x0 + i, sy = y0 + j;
                    if (!bounds.Contains(sx, sy)) continue;
                    Color c = colors[j * side + i] = source.GetPixel(sx, sy);
                    double dr = c.R - r, dg = c.G - g, db = c.B - b;
                    alphaMap[j * side + i] = Math.Max(0, Math.Min(1,
                        (Math.Sqrt(dr * dr + dg * dg + db * db) - low) / (high - low)));
                }
            // Keep dark details inside the icon opaque. Only remove background connected to the exterior.
            if (tile.HasValue)
            {
                var outside = new bool[alphaMap.Length];
                var queue = new Queue<int>();
                for (int i = 0; i < side; i++)
                {
                    VisitBackground(i, alphaMap, outside, queue);
                    VisitBackground((side - 1) * side + i, alphaMap, outside, queue);
                    VisitBackground(i * side, alphaMap, outside, queue);
                    VisitBackground(i * side + side - 1, alphaMap, outside, queue);
                }
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue();
                    if (p % side > 0) VisitBackground(p - 1, alphaMap, outside, queue);
                    if (p % side < side - 1) VisitBackground(p + 1, alphaMap, outside, queue);
                    if (p >= side) VisitBackground(p - side, alphaMap, outside, queue);
                    if (p < alphaMap.Length - side) VisitBackground(p + side, alphaMap, outside, queue);
                }
                for (int p = 0; p < alphaMap.Length; p++)
                    if (!outside[p]) alphaMap[p] = 1;
            }
            using (var square = new Bitmap(side, side, PixelFormat.Format32bppArgb))
            {
                var data = square.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var pixels = new byte[data.Stride * side];
                for (int j = 0; j < side; j++)
                    for (int i = 0; i < side; i++)
                    {
                        int p = j * data.Stride + i * 4;
                        double alpha = alphaMap[j * side + i];
                        if (alpha <= 0) continue;
                        Color c = colors[j * side + i];
                        pixels[p] = (byte)Clamp((c.B - b * (1 - alpha)) / alpha);
                        pixels[p + 1] = (byte)Clamp((c.G - g * (1 - alpha)) / alpha);
                        pixels[p + 2] = (byte)Clamp((c.R - r * (1 - alpha)) / alpha);
                        pixels[p + 3] = (byte)Math.Round(alpha * 255);
                    }
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                square.UnlockBits(data);
                using (var scaled = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                using (var graphics = Graphics.FromImage(scaled))
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    graphics.DrawImage(square, 0, 0, size, size);
                    using (var stream = new MemoryStream())
                    {
                        scaled.Save(stream, ImageFormat.Png);
                        return stream.ToArray();
                    }
                }
            }
        }
    }

    private static void VisitBackground(int p, double[] alpha, bool[] outside, Queue<int> queue)
    {
        if (outside[p] || alpha[p] == 1) return;
        outside[p] = true;
        queue.Enqueue(p);
    }

    public static int[] TileBounds(Bitmap bitmap, Rectangle tile)
    {
        Color background = bitmap.GetPixel(tile.Left, tile.Top);
        int left = tile.Right, top = tile.Bottom, right = tile.Left, bottom = tile.Top;
        for (int y = tile.Top; y < tile.Bottom; y++)
            for (int x = tile.Left; x < tile.Right; x++)
            {
                Color color = bitmap.GetPixel(x, y);
                int r = color.R - background.R, g = color.G - background.G, b = color.B - background.B;
                if (r * r + g * g + b * b <= 48 * 48) continue;
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x); bottom = Math.Max(bottom, y);
            }
        if (right <= left || bottom <= top)
            throw new InvalidDataException("No icon found in tile " + tile);
        return new int[] { left, top, right - left + 1, bottom - top + 1 };
    }

    private static double Clamp(double v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }

    private static void Background(byte[] buffer, int stride, int w, int h, out double r, out double g, out double b)
    {
        r = 0; g = 0; b = 0; int samples = 0;
        int[] xs = { 0, w - 8 }; int[] ys = { 0, h - 8 };
        for (int yi = 0; yi < 2; yi++)
            for (int xi = 0; xi < 2; xi++)
                for (int dy = 0; dy < 8; dy++)
                    for (int dx = 0; dx < 8; dx++)
                    {
                        int i = ys[yi] + dy, j = xs[xi] + dx;
                        if (i >= h) i = h - 1; if (j >= w) j = w - 1;
                        int p = i * stride + j * 4;
                        b += buffer[p]; g += buffer[p + 1]; r += buffer[p + 2]; samples++;
                    }
        r /= samples; g /= samples; b /= samples;
    }

    private static void SampleCorners(Bitmap bitmap, out double r, out double g, out double b)
    {
        r = 0; g = 0; b = 0; int samples = 0;
        int[] xs = { 0, bitmap.Width - 8 }; int[] ys = { 0, bitmap.Height - 8 };
        for (int yi = 0; yi < 2; yi++)
            for (int xi = 0; xi < 2; xi++)
                for (int dy = 0; dy < 8; dy++)
                    for (int dx = 0; dx < 8; dx++)
                    {
                        int i = ys[yi] + dy, j = xs[xi] + dx;
                        if (i >= bitmap.Height) i = bitmap.Height - 1;
                        if (j >= bitmap.Width) j = bitmap.Width - 1;
                        Color c = bitmap.GetPixel(j, i);
                        b += c.B; g += c.G; r += c.R; samples++;
                    }
        r /= samples; g /= samples; b /= samples;
    }
}
'@ -ReferencedAssemblies ([System.Drawing.Bitmap].Assembly.Location)

$projectRoot=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $projectRoot 'src/New7z.App/Assets/Formats'
New-Item -ItemType Directory -Path $folder -Force | Out-Null

function Save-FormatIcon([string]$source,[string]$destination,[string]$name,[int[]]$box,$tile){
 if($null -eq $box){throw "Format icon $name was not found in the sheet."}
 $png=[FormatIconExtractor]::Extract($source,$box[0],$box[1],$box[2],$box[3],0.06,256,$tile)
 $uiPng=[FormatIconExtractor]::Extract($source,$box[0],$box[1],$box[2],$box[3],0.06,128,$tile)
 [IO.File]::WriteAllBytes((Join-Path $destination "$name.png"),$uiPng)
 $sourceStream=[IO.MemoryStream]::new($png)
 $image=[Drawing.Image]::FromStream($sourceStream)
 try {
  $frames=@(foreach($size in @(16,24,32,48,64,128,256)){
   $bitmap=[Drawing.Bitmap]::new($size,$size)
   $graphics=[Drawing.Graphics]::FromImage($bitmap)
   $buffer=[IO.MemoryStream]::new()
   try {
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.DrawImage($image,0,0,$size,$size)
    $bitmap.Save($buffer,[Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{Size=$size;Bytes=$buffer.ToArray()}
   } finally {$buffer.Dispose();$graphics.Dispose();$bitmap.Dispose()}
  })
  $path=Join-Path $destination "$name.ico"
  $writer=[IO.BinaryWriter]::new([IO.File]::Create($path))
  try {
   $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
   $offset=6+16*$frames.Count
   foreach($entry in $frames){
    $dimension=if($entry.Size -eq 256){0}else{$entry.Size}
    $writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([uint16]0)
    $writer.Write([uint16]1);$writer.Write([uint16]32)
    $writer.Write([uint32]$entry.Bytes.Length);$writer.Write([uint32]$offset)
    $offset+=$entry.Bytes.Length
   }
   foreach($entry in $frames){$writer.Write([byte[]]$entry.Bytes)}
  } finally {$writer.Dispose()}
 } finally {$image.Dispose();$sourceStream.Dispose()}
 Write-Host "Generated format icon $name.ico"
}

function Save-Sheet([string]$source,[string]$destination,[int[]]$columns,[int[]]$rows,[string[]]$names){
 $width=$columns.Count-1
 if($names.Count -ne $width*($rows.Count-1)){throw "Invalid tile map for $source"}
 $source=Join-Path $projectRoot $source
 $sheet=[Drawing.Bitmap]::new($source)
 try {
  for($row=0;$row -lt $rows.Count-1;$row++){
   for($column=0;$column -lt $width;$column++){
    $tile=[Drawing.Rectangle]::FromLTRB($columns[$column],$rows[$row],$columns[$column+1],$rows[$row+1])
    $box=[FormatIconExtractor]::TileBounds($sheet,$tile)
    Save-FormatIcon $source $destination $names[$row*$width+$column] $box $tile
   }
  }
 }finally{$sheet.Dispose()}
 # LZH and LHA share the artwork. The standalone installer looks up an ICO for each extension.
 if($names -contains 'lzh'){Copy-Item -LiteralPath (Join-Path $destination 'lzh.ico') -Destination (Join-Path $destination 'lha.ico') -Force}
}

if($Additional){
 $animals=Join-Path $folder 'Animals'
 New-Item -ItemType Directory -Path $animals -Force | Out-Null
 Save-Sheet '图标/基础图标/多彩压缩格式图标网格.png' $folder `
  @(22,200,365,530,690,853,1018,1179,1340,1521) @(52,284,500,716,970) `
  @('lzma','lzma86','wim','apfs','ar','arj','cab','chm','cpio',
    'cramfs','dmg','ext','fat','gpt','hfs','ihex','lzh','mbr',
    'msi','nsis','ntfs','qcow2','rpm','squashfs','udf','uefi','vdi',
    'vhd','vhdx','vmdk','xar','z','zst','zstd','tzst','lz4')
 Save-Sheet '图标/动物图标/可爱动物压缩文件图标合集-1.png' $animals `
  @(122,471,821,1174,1523,1875) @(16,389,785) `
  @('lzma','lzma86','wim','apfs','ar','arj','cab','chm','cpio','cramfs')
 Save-Sheet '图标/动物图标/可爱动物压缩文件图标网格-2.png' $animals `
  @(131,475,819,1164,1510,1860) @(13,383,784) `
  @('dmg','ext','fat','gpt','hfs','ihex','lzh','mbr','msi','nsis')
 Save-Sheet '图标/动物图标/可爱动物文件格式图标合集-3.png' $animals `
  @(140,484,828,1171,1515,1860) @(10,390,786) `
  @('ntfs','qcow2','rpm','squashfs','udf','uefi','vdi','vhd','vhdx','vmdk')
 Save-Sheet '图标/动物图标/六款萌趣动物拉链文件图标-4.png' $animals `
  @(55,369,683,995,1308,1617,1938) @(176,632) `
  @('xar','z','zst','zstd','tzst','lz4')
 return
}

$collection=Join-Path $projectRoot '图标/流畅渐变压缩文件图标合集.png'
$boxes=[FormatIconExtractor]::FindIcons($collection)
if($boxes.Count -lt 10){throw "Format icon sheet has $($boxes.Count) tiles; expected at least 10."}
$grid=@($boxes[1..9] | Sort-Object { [int]($_[1]/200) }, { $_[0] })
$names=@('7z','rar','tar','gz','bz2','xz','iso','zst','xar')
$map=@{ zip=$boxes[0] }
for($i=0;$i -lt $names.Count;$i++){$map[$names[$i]]=$grid[$i]}
foreach($name in @('7z','zip','rar','tar','gz','bz2','xz','iso')){
 Save-FormatIcon $collection $folder $name $map[$name] $null
}

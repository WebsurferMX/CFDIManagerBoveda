<#
.SYNOPSIS
    Genera los logos e íconos de CFDI Manager a partir de CFDIManager.Web\logos\CFDI_Manager.jpg.

.DESCRIPTION
    Quita el fondo blanco (lo vuelve transparente sin halo) y recorta la marca (carpeta con sello) y el logo completo:
      CFDIManager.Web\wwwroot\img\logo-marca.png, logo-cfdi-manager.png, apple-touch-icon.png
      CFDIManager.Web\wwwroot\favicon.png, favicon.ico
      CFDIManager.Web\Services\Correo\logo-correo.png  (encabezado de los correos, 96 px)
      CFDIManager.Escritorio\app.ico                   (16 a 256 px: ejecutable, ventana, bandeja e instalador)
    Los recortes están medidos para la imagen actual (1408 × 768); con otra imagen hay que ajustarlos.
    Corre con Windows PowerShell 5.1 (System.Drawing completo), no con pwsh.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\herramientas\Logo\Generar-Logos.ps1
#>
param([string]$Src)
$raiz = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
if (-not $Src) { $Src = Join-Path $raiz "CFDIManager.Web\logos\CFDI_Manager.jpg" }
$Web = Join-Path $raiz "CFDIManager.Web\wwwroot"
$Esc = Join-Path $raiz "CFDIManager.Escritorio"
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Drawing.Drawing2D; using System.IO; using System.Collections.Generic;
public static class Logos {
    // Fondo blanco -> transparente, des-mezclando el antialias para que los bordes no queden con halo blanco.
    public static Bitmap Transparente(Bitmap src, Rectangle r) {
        var o = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < r.Height; y++) for (int x = 0; x < r.Width; x++) {
            var p = src.GetPixel(r.X + x, r.Y + y);
            int m = Math.Min(p.R, Math.Min(p.G, p.B));
            double a = Math.Max(0, Math.Min(1, (248.0 - m) / 100.0));
            if (a <= 0) { o.SetPixel(x, y, Color.Transparent); continue; }
            Func<int,int> u = c => (int)Math.Max(0, Math.Min(255, Math.Round((c - (1 - a) * 255) / a)));
            o.SetPixel(x, y, Color.FromArgb((int)Math.Round(a * 255), u(p.R), u(p.G), u(p.B)));
        }
        return o;
    }
    public static Bitmap Escalar(Bitmap src, int w, int h) {
        var o = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(o)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingMode = CompositingMode.SourceOver; g.Clear(Color.Transparent);
            double k = Math.Min((double)w / src.Width, (double)h / src.Height);
            int dw = (int)Math.Round(src.Width * k), dh = (int)Math.Round(src.Height * k);
            using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle((w - dw) / 2, (h - dh) / 2, dw, dh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia); }
        }
        return o;
    }
    public static void Ico(Bitmap src, int[] tams, string ruta) {
        var pngs = new List<byte[]>();
        foreach (var t in tams) using (var b = Escalar(src, t, t)) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }
        using (var fs = File.Create(ruta)) using (var w = new BinaryWriter(fs)) {
            w.Write((short)0); w.Write((short)1); w.Write((short)tams.Length);
            int off = 6 + 16 * tams.Length;
            for (int i = 0; i < tams.Length; i++) {
                w.Write((byte)(tams[i] >= 256 ? 0 : tams[i])); w.Write((byte)(tams[i] >= 256 ? 0 : tams[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(off); off += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
    }
}
"@
$b = [System.Drawing.Bitmap]::new($Src)
# Marca (carpeta + sello): cuadrado centrado en el ícono.
$marca = [Logos]::Transparente($b, [System.Drawing.Rectangle]::new(196, 238, 290, 290))
# Logo completo (marca + texto).
$completo = [Logos]::Transparente($b, [System.Drawing.Rectangle]::new(190, 236, 1036, 296))
New-Item -ItemType Directory -Force "$Web\img" | Out-Null
([Logos]::Escalar($marca, 256, 256)).Save("$Web\img\logo-marca.png", [System.Drawing.Imaging.ImageFormat]::Png)
([Logos]::Escalar($completo, 1036, 296)).Save("$Web\img\logo-cfdi-manager.png", [System.Drawing.Imaging.ImageFormat]::Png)
([Logos]::Escalar($marca, 32, 32)).Save("$Web\favicon.png", [System.Drawing.Imaging.ImageFormat]::Png)
([Logos]::Escalar($marca, 180, 180)).Save("$Web\img\apple-touch-icon.png", [System.Drawing.Imaging.ImageFormat]::Png)
[Logos]::Ico($marca, @(16, 20, 24, 32, 40, 48, 64, 128, 256), "$Esc\app.ico")
[Logos]::Ico($marca, @(16, 32, 48), "$Web\favicon.ico")
([Logos]::Escalar($marca, 96, 96)).Save((Join-Path $raiz "CFDIManager.Web\Services\Correo\logo-correo.png"), [System.Drawing.Imaging.ImageFormat]::Png)
"Logos generados."

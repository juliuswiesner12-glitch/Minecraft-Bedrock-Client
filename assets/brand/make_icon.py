"""
Erzeugt das App-Icon (KairoClient.ico) und ein PNG des Kairo-Logos.

Aufruf (aus dem Repo-Ordner, braucht Python mit Pillow: pip install pillow):
    python assets/brand/make_icon.py src/BedrockClient.App/Assets/KairoClient.ico assets/brand/kairo-logo-512.png

Die Form entspricht assets/brand/kairo-logo.svg (64x64-Raster). Wird das Logo geändert,
bitte SVG, Brand.xaml (BedrockClient.UI) und dieses Skript gemeinsam anpassen.
"""
import sys
from PIL import Image, ImageDraw
out_ico, out_png = sys.argv[1], sys.argv[2]
S = 1024; k = S/64
def render(size):
    img = Image.new("RGBA", (S, S), (0,0,0,0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([0,0,S-1,S-1], radius=int(16*k), fill=(0x3D,0xDC,0x84,255))
    fg=(0x0B,0x0D,0x10,255)
    pts=lambda ps:[(x*k,y*k) for x,y in ps]
    d.polygon(pts([(12.5,12),(22.5,12),(22.5,52),(12.5,52)]), fill=fg)
    d.polygon(pts([(25.5,32),(39.5,12),(51.5,12),(37.5,32),(51.5,52),(39.5,52)]), fill=fg)
    return img.resize((size,size), Image.LANCZOS)
sizes=[16,20,24,32,40,48,64,128,256]
imgs=[render(s) for s in sizes]
imgs[-1].save(out_ico, format="ICO", sizes=[(s,s) for s in sizes], append_images=imgs[:-1])
render(512).save(out_png)

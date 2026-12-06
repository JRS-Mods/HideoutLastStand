"""Makes the siege's area icons in the style of the game's own: python tools/icons/make_icons.py [out folder]
(default assets/icons). Needs Pillow.

The game's area icons (read from resources.assets: Sprite "Security", "Library", "icon_security" and so on) are a filled
off-white glyph with no frame (the hexagon around them is the UI's), lit from above: about (236,235,229) at the top to
(186,184,176) at the bottom. They come in two sizes: 28 x 28, glyph only, and about 54 x 54, the same glyph with a soft
black shadow around it about 8 px wide. Holes in a glyph are clear (the shadow shows through them on the big one).

Where there's a picture of the user's in assets/Icons (white art on a black hexagon), the glyph is taken from it: the white
inside the hexagon, without the hexagon. Otherwise it's drawn here. Each icon is written at both sizes:
area_<type>.png (54 px, shadowed) and area_<type>_small.png (28 px). The mod uses whichever is the size of the Security
icon it finds in the game.
"""
import os
import sys
from PIL import Image, ImageDraw, ImageFilter, ImageChops

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
SCALE = 8          # drawn this many times larger, then shrunk, for smooth edges
TOP, BOTTOM = (236, 235, 229), (186, 184, 176)

# The user's pictures each icon is taken from, in assets/Icons, and the part of the art to use (left, top, right, bottom,
# as fractions of it). Surveillance uses only the dome camera at the top of its picture: the control room under it is too
# fine to read at 28 px. Shutter control has no picture, so it's drawn.
PICTURES = {
    50: ('Security Surveillance Control Icon.png', (0, 0, 1, .2)),
    52: ('Glowing Bunk Bed Hexagon Icon.png', (0, 0, 1, 1)),
}


def from_picture(path, part=(0, 0, 1, 1)):
    """The white art inside the black hexagon of one of the user's pictures, as a mask cropped to it."""
    im = Image.open(path).convert('RGBA')
    w, h = im.size
    lum = im.convert('L')
    alpha = im.getchannel('A')
    dark = Image.eval(lum, lambda v: 255 if v < 60 else 0)
    dark = ImageChops.multiply(dark, alpha.point(lambda a: 255 if a > 200 else 0))
    x0, y0, x1, y1 = dark.getbbox()
    # A pointed-top hexagon inside the black one, short of its light rim.
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    rx, ry = (x1 - x0) / 2 * .9, (y1 - y0) / 2 * .9
    inside = Image.new('L', (w, h), 0)
    ImageDraw.Draw(inside).polygon([(cx, cy - ry), (cx + rx, cy - ry / 2), (cx + rx, cy + ry / 2),
                                    (cx, cy + ry), (cx - rx, cy + ry / 2), (cx - rx, cy - ry / 2)], fill=255)
    # Soft edges kept: anything from mid-grey up counts, scaled to full white.
    white = lum.point(lambda v: 0 if v < 90 else min(255, (v - 90) * 2))
    art = ImageChops.multiply(white, inside)
    art = art.crop(art.getbbox())
    w, h = art.size
    art = art.crop((round(part[0] * w), round(part[1] * h), round(part[2] * w), round(part[3] * h)))
    return art.crop(art.getbbox())


def drawn(kind, n):
    """The icon's shape as a mask, drawn in a 100 x 100 box scaled to n px."""
    k = n / 100.0
    mask = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(mask)

    def box(x0, y0, x1, y1, r=0, fill=255):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=r * k, fill=fill)

    if kind == 51:
        # A rolling shutter: the roller box, two rails, the curtain half down with its slats, and the bottom bar.
        box(6, 8, 94, 26, 4)                                    # the roller box
        box(8, 26, 18, 94, 2)                                   # left rail
        box(82, 26, 92, 94, 2)                                  # right rail
        for i in range(5):                                      # the slats
            y = 30 + i * 8.5
            box(21, y, 79, y + 6.5, 1)
        box(19, 73, 81, 80, 2)                                  # the bottom bar
        box(40, 76, 60, 78, 1, 0)                               # its handle slot
    elif kind == 50:
        # A CCTV camera on a wall arm (only if the user's picture is missing).
        box(4, 30, 14, 78, 3)
        d.polygon([(x * k, y * k) for x, y in [(12, 50), (34, 43), (38, 52), (14, 60)]], fill=255)
        d.polygon([(x * k, y * k) for x, y in [(30, 30), (88, 46), (82, 70), (24, 54)]], fill=255)
        d.polygon([(x * k, y * k) for x, y in [(84, 46), (97, 50), (92, 72), (79, 68)]], fill=255)
    else:
        # A bunk bed from the side (only if the user's picture is missing).
        box(6, 6, 15, 96, 2)
        box(85, 6, 94, 96, 2)
        box(15, 30, 85, 38, 1)
        box(17, 20, 83, 29, 4)
        box(15, 76, 85, 84, 1)
        box(17, 66, 83, 75, 4)
    return mask


def shape(kind, inner):
    """The glyph as a mask fitted into an inner x inner square, keeping its proportions."""
    name, part = PICTURES.get(kind, ('', None))
    path = os.path.join(ROOT, 'assets', 'Icons', name)
    art = from_picture(path, part) if name and os.path.isfile(path) else drawn(kind, inner * SCALE)
    w, h = art.size
    f = inner / max(w, h)
    art = art.resize((max(1, round(w * f)), max(1, round(h * f))), Image.LANCZOS)
    out = Image.new('L', (inner, inner), 0)
    out.paste(art, ((inner - art.size[0]) // 2, (inner - art.size[1]) // 2))
    return out


def gradient(size):
    """Light at the top, darker at the bottom, as the game's are."""
    g = Image.new('RGB', (1, size))
    for y in range(size):
        t = y / max(1, size - 1)
        g.putpixel((0, y), tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)))
    return g.resize((size, size))


def icon(kind, size, inner, shadow):
    """An icon of this size with the glyph filling a square of inner px in the middle, shadowed or not."""
    mask = Image.new('L', (size, size), 0)
    off = (size - inner) // 2
    mask.paste(shape(kind, inner), (off, off))
    out = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    if shadow:
        # Black, darkest right at the glyph's edge and fading out over about 8 px, as on icon_security.
        spread = mask.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.GaussianBlur(3.2))
        spread = spread.point(lambda v: min(255, int(v * 1.6)))
        out = Image.merge('RGBA', (Image.new('L', (size, size), 0),) * 3 + (spread,))
    fill = gradient(size).convert('RGBA')
    fill.putalpha(mask)
    out.alpha_composite(fill)
    # A thin lighter line along the top edges, as the game's have.
    top = ImageChops.subtract(mask, ImageChops.offset(mask, 0, 1))
    light = Image.new('RGBA', (size, size), (246, 246, 242, 0))
    light.putalpha(top.point(lambda v: v // 2))
    out.alpha_composite(light)
    return out


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'assets', 'icons')
    os.makedirs(out, exist_ok=True)
    # (51, Shutter control, is part of Surveillance now: its icon isn't made.)
    for kind in (50, 52):
        icon(kind, 54, 42, True).save(os.path.join(out, f'area_{kind}.png'))
        icon(kind, 28, 27, False).save(os.path.join(out, f'area_{kind}_small.png'))
    print('Wrote the area icons to', os.path.abspath(out))


if __name__ == '__main__':
    main()

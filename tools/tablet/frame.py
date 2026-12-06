"""Cuts the screen out of the tablet's picture, so the mod can draw its own screen behind it.
The hole is where SiegeTablet.cs puts the screen: keep the two in step."""
import sys
from PIL import Image, ImageDraw

SCREEN = (.118, .195, .882, .805)  # left, top, right, bottom, as shares of the picture
src, out = sys.argv[1], sys.argv[2]
picture = Image.open(src).convert('RGBA')
w, h = picture.size
hole = Image.new('L', picture.size, 255)
ImageDraw.Draw(hole).rounded_rectangle((SCREEN[0] * w, SCREEN[1] * h, SCREEN[2] * w, SCREEN[3] * h), radius=w * .008, fill=0)
alpha = Image.composite(picture.getchannel('A'), Image.new('L', picture.size, 0), hole)
picture.putalpha(alpha)
picture.save(out, optimize=True)
print('frame', picture.size)

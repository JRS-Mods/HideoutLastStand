# The equipment's textures, drawn here rather than shipped: python textures.py <out folder>
#   shield_base.jpg, shield_metal.png     dark grey armour plate, chipped, with yellow and black hazard bands on the edges
#   cctv_base.jpg, sensor_base.jpg        off-white plastic housings, grimy
#   shutter_base.jpg, shutter_metal.png   galvanised slats going dull, streaked
# Metal maps as the others': metallic in RGB, smoothness in alpha. Every texture tiles.
import os
import sys

import numpy as np
from PIL import Image

out = sys.argv[1]
os.makedirs(out, exist_ok=True)
rng = np.random.default_rng(47)


def noise(size, scale, octaves=4):
    total, weight, amp = np.zeros((size, size)), 0.0, 1.0
    for o in range(octaves):
        cells = max(2, int(scale * 2 ** o))
        grid = np.tile(rng.random((cells, cells)), (3, 3))
        img = Image.fromarray((grid * 255).astype(np.uint8)).resize((size * 3, size * 3), Image.BICUBIC)
        total += amp * np.asarray(img, dtype=np.float64)[size:2 * size, size:2 * size] / 255
        weight += amp
        amp *= .5
    total /= weight
    return (total - total.min()) / (total.max() - total.min() + 1e-9)


def save_rgb(a, name):
    Image.fromarray(np.clip(a * 255, 0, 255).astype(np.uint8), 'RGB').save(os.path.join(out, name), quality=90)


def save_metal(metal, smooth, name):
    m8 = (np.clip(metal, 0, 1) * 255).astype(np.uint8)
    Image.merge('RGBA', [Image.fromarray(m8)] * 3 + [Image.fromarray((np.clip(smooth, 0, 1) * 255).astype(np.uint8))]).save(os.path.join(out, name), optimize=True)


# ---- the shield ------------------------------------------------------------------------------------------------
S = 512
grime = noise(S, 3, 5)
chips = (noise(S, 30, 3) * .7 + noise(S, 6, 2) * .3) > .8
paint = np.array([.2, .21, .21]) * (.85 + .3 * grime[..., None])
yy, xx = np.mgrid[0:S, 0:S]
bands = ((xx + yy) // 24) % 2 == 0
edge = (xx < 40) | (xx > S - 40) | (yy > S - 40)
hazard = np.where(bands[..., None], np.array([.75, .6, .1]), np.array([.06, .06, .06]))
colour = np.where(edge[..., None], hazard * (.8 + .3 * grime[..., None]), paint)
colour = np.where(chips[..., None], np.array([.45, .45, .46]), colour)
save_rgb(colour, 'shield_base.jpg')
save_metal(np.where(chips, .85, .1), np.where(chips, .5, .28 - .1 * grime), 'shield_metal.png')

# ---- plastic housings -----------------------------------------------------------------------------------------
P = 128
for name, tint in (('cctv_base.jpg', np.array([.78, .77, .73])), ('sensor_base.jpg', np.array([.82, .8, .76]))):
    g = noise(P, 4, 3)
    save_rgb(tint * (.8 + .25 * g[..., None]), name)

# ---- the shutter ------------------------------------------------------------------------------------------------
H = 512
streak = noise(H, 2, 3)
streak = np.repeat(np.asarray(Image.fromarray((noise(H, 24, 2) * 255).astype(np.uint8)).resize((H, H), Image.BICUBIC), dtype=np.float64)[:, :1] / 255, H, axis=1) * .5 + streak * .5
zinc = np.array([.52, .53, .53]) * (.78 + .3 * streak[..., None])
save_rgb(zinc, 'shutter_base.jpg')
save_metal(.75 - .2 * streak, .35 - .15 * streak, 'shutter_metal.png')
print('EQUIPMENT textures written')

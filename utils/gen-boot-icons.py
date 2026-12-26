#!/usr/bin/env python3
"""
Generate embedded 64x64 RLE-compressed indexed-color icon & badge pack
(packages/boot-icons.bin) for OpenBIOS interactive graphical boot picker
and firmware password lock screen.

Icons (64x64):
  0: hdd     - Brushed aluminum internal hard disk drive
  1: cdrom   - Iridescent metallic optical CD/DVD disc
  2: usb     - Sleek metallic USB flash stick with connector & LED
  3: net     - Glossy cerulean network boot globe
  4: shell   - Dark graphite OpenBIOS "0 >_" terminal prompt
  5: lock    - Anti-aliased dark-mode firmware padlock
  6: b_efi   - 24x24 corner circular EFI Boot badge overlay
  7: b_linux - 24x24 corner circular Linux Tux badge overlay
  8: b_macos - 24x24 corner circular Mac OS badge overlay
  9: b_bsd   - 24x24 corner circular BSD badge overlay
 10: b_win   - 24x24 corner circular Windows badge overlay
 11: wifi    - Network boot over a wireless card

Binary "OBIC" format:
  Header (12 bytes):
    [0..3]  "OBIC"
    [4..5]  width      (BE u16, 64)
    [6..7]  height     (BE u16, 64)
    [8]     icon_count (u8, 12)
    [9]     ncolors    (u8, 160)
    [10]    base_idx   (u8, 32)   -- palette indices [32..191]
    [11]    reserved   (u8, 0)
  Palette:
    ncolors * 3 bytes (R, G, B)
  Offset table:
    icon_count * 4 bytes (BE u32 offset from file start to icon RLE stream)
  Icon RLE streams (PackBits):
    ctrl < 128 : (ctrl + 1) literal bytes follow (0 = transparent)
    ctrl >= 128: (257 - ctrl) repetitions of the next byte (0 = transparent)
"""

import math
import os
import struct
import sys
from PIL import Image, ImageDraw, ImageFilter

S = 4          # 4x supersampling
W = 64
H = 64
SW = W * S
SH = H * S

BASE_IDX = 32
NCOLORS = 160

ICON_NAMES = [
    "hdd",
    "cdrom",
    "usb",
    "net",
    "shell",
    "lock",
    "b_efi",
    "b_linux",
    "b_macos",
    "b_bsd",
    "b_win",
    "wifi",
    "setup",
    "startup",
    "security",
    "system",
    "log",
    "platform",
    "tpm",
    "secure",
]


def lerp(a, b, t):
    return a + (b - a) * t


def lerp_rgb(c1, c2, t):
    t = max(0.0, min(1.0, t))
    return (
        int(round(lerp(c1[0], c2[0], t))),
        int(round(lerp(c1[1], c2[1], t))),
        int(round(lerp(c1[2], c2[2], t))),
    )


def add_shadow(img, dy=8, blur=9, opacity=92):
    """Add a soft grounded drop shadow behind an RGBA icon."""
    alpha = img.split()[3]
    shadow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    sh_alpha = alpha.point(lambda a: int(a * opacity / 255))
    sh_layer = Image.new("RGBA", img.size, (18, 18, 22, 255))
    sh_layer.putalpha(sh_alpha)
    shadow.paste(sh_layer, (0, dy))
    shadow = shadow.filter(ImageFilter.GaussianBlur(blur))
    return Image.alpha_composite(shadow, img)


def vertical_gradient_rect(size, box, c_top, c_bot, radius=0):
    """Draw a vertical-gradient rounded rectangle on a transparent canvas."""
    x0, y0, x1, y1 = box
    grad = Image.new("RGBA", size, (0, 0, 0, 0))
    px = grad.load()
    h = max(1, y1 - y0)
    for y in range(max(0, y0), min(size[1], y1 + 1)):
        c = lerp_rgb(c_top, c_bot, (y - y0) / h)
        for x in range(max(0, x0), min(size[0], x1 + 1)):
            px[x, y] = (c[0], c[1], c[2], 255)
    mask = Image.new("L", size, 0)
    md = ImageDraw.Draw(mask)
    if radius > 0:
        md.rounded_rectangle(box, radius=radius, fill=255)
    else:
        md.rectangle(box, fill=255)
    grad.putalpha(mask)
    return grad


def horiz_gradient_rect(size, box, c_left, c_right, radius=0):
    """Draw a horizontal-gradient rounded rectangle on a transparent canvas."""
    x0, y0, x1, y1 = box
    grad = Image.new("RGBA", size, (0, 0, 0, 0))
    px = grad.load()
    w = max(1, x1 - x0)
    for x in range(max(0, x0), min(size[0], x1 + 1)):
        t = (x - x0) / w
        # Subtle cylindrical metallic highlight at t=0.32
        sheen = 18 * math.exp(-((t - 0.32) / 0.18) ** 2)
        c = lerp_rgb(c_left, c_right, t)
        c = tuple(min(255, int(v + sheen)) for v in c)
        for y in range(max(0, y0), min(size[1], y1 + 1)):
            px[x, y] = (c[0], c[1], c[2], 255)
    mask = Image.new("L", size, 0)
    md = ImageDraw.Draw(mask)
    if radius > 0:
        md.rounded_rectangle(box, radius=radius, fill=255)
    else:
        md.rectangle(box, fill=255)
    grad.putalpha(mask)
    return grad


def make_hdd():
    """3D perspective brushed-aluminum internal hard disk enclosure."""
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))

    top_poly = [(48, 34), (208, 34), (226, 178), (30, 178)]
    top_mask = Image.new("L", (SW, SH), 0)
    ImageDraw.Draw(top_mask).polygon(top_poly, fill=255)

    top_grad = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))
    px = top_grad.load()
    for y in range(34, 179):
        t = (y - 34) / 144.0
        sheen = 12 * math.exp(-((t - 0.25) / 0.16) ** 2)
        c = lerp_rgb((232, 235, 240), (186, 190, 198), t)
        c = tuple(min(255, int(v + sheen)) for v in c)
        for x in range(28, 228):
            px[x, y] = (c[0], c[1], c[2], 255)
    top_grad.putalpha(top_mask)
    img = Image.alpha_composite(img, top_grad)
    d = ImageDraw.Draw(img)

    d.polygon(top_poly, outline=(118, 122, 130, 255), width=4)
    d.line([(50, 38), (206, 38)], fill=(255, 255, 255, 160), width=3)

    # Platter recess + center hub
    d.ellipse((84, 62, 172, 142), outline=(142, 146, 154, 180), width=5)
    d.ellipse((104, 80, 152, 124), fill=(214, 218, 224, 255), outline=(156, 160, 168, 210), width=4)
    d.ellipse((118, 93, 138, 111), fill=(176, 180, 188, 255))
    d.rounded_rectangle((96, 44, 160, 56), radius=3, fill=(84, 88, 96, 180))
    for sx, sy in [(58, 46), (198, 46), (44, 162), (212, 162)]:
        d.ellipse((sx - 5, sy - 5, sx + 5, sy + 5), fill=(116, 120, 128, 255), outline=(235, 238, 242, 200), width=2)

    # Front bezel
    front = vertical_gradient_rect((SW, SH), (30, 174, 226, 214), (154, 158, 166), (96, 100, 108), radius=10)
    img = Image.alpha_composite(img, front)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((30, 174, 226, 214), radius=10, outline=(62, 65, 72, 255), width=3)
    d.line([(36, 176), (220, 176)], fill=(245, 247, 250, 210), width=4)

    # Vent grille & green LED
    d.rounded_rectangle((112, 188, 212, 206), radius=5, fill=(38, 40, 46, 255))
    for vx in range(122, 206, 10):
        d.line([(vx, 191), (vx, 203)], fill=(78, 82, 90, 255), width=3)
    d.ellipse((46, 191, 58, 203), fill=(92, 224, 122, 255), outline=(40, 42, 48, 255), width=2)

    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_cdrom():
    """Iridescent metallic optical disc (CD/DVD)."""
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))
    px = img.load()
    cx, cy = SW / 2.0, SH / 2.0
    r_outer = 104.0
    r_ring = 36.0
    r_hole = 19.0

    for y in range(SH):
        for x in range(SW):
            dx = x - cx
            dy = y - cy
            r = math.hypot(dx, dy)
            if r > r_outer + 1.5 or r < r_hole - 1.5:
                continue
            a_out = max(0.0, min(1.0, r_outer + 0.5 - r))
            a_in = max(0.0, min(1.0, r - (r_hole - 0.5)))
            alpha = int(round(255 * a_out * a_in))
            if alpha <= 0:
                continue
            ang = math.atan2(dy, dx)
            base = 216 + 22 * math.cos(2 * ang + 0.9) - 18 * ((r - r_ring) / (r_outer - r_ring))
            if r < r_ring:
                cr = int(max(0, min(255, base - 26)))
                cg = int(max(0, min(255, base - 24)))
                cb = int(max(0, min(255, base - 18)))
                if abs(r - r_ring) < 3.0 or abs(r - r_hole) < 3.0:
                    cr, cg, cb = 148, 152, 160
            else:
                band1 = math.exp(-(((ang - 0.72) % math.pi) - 0.55) ** 2 / 0.08)
                band2 = math.exp(-(((ang + 0.85) % math.pi) - 0.55) ** 2 / 0.06)
                cr = int(max(0, min(255, base + 22 * band2 - 18 * band1)))
                cg = int(max(0, min(255, base + 14 * band1 + 4 * band2)))
                cb = int(max(0, min(255, base + 34 * band1 + 26 * band2)))
                if r > r_outer - 3.5:
                    cr, cg, cb = 148, 152, 160
            px[x, y] = (cr, cg, cb, alpha)

    return add_shadow(img, dy=7, blur=9, opacity=90)


def make_usb():
    """Unmistakable sleek metallic USB Flash Stick with steel plug & amber body."""
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))

    # Top steel USB-A connector plug (centered at top)
    plug = horiz_gradient_rect((SW, SH), (94, 22, 162, 82), (186, 192, 200), (222, 228, 236), radius=6)
    img = Image.alpha_composite(img, plug)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((94, 22, 162, 82), radius=6, outline=(104, 108, 118, 255), width=4)
    # Two iconic rectangular USB-A retention holes on the plug
    d.rounded_rectangle((106, 40, 122, 56), radius=2, fill=(56, 60, 68, 255))
    d.rounded_rectangle((134, 40, 150, 56), radius=2, fill=(56, 60, 68, 255))
    # Subtle metallic collar seam
    d.rectangle((92, 74, 164, 86), fill=(116, 120, 130, 255))

    # Sleek warm amber-orange USB flash drive body (classic macOS external drive cue!)
    body = horiz_gradient_rect((SW, SH), (72, 82, 184, 224), (218, 124, 24), (248, 168, 56), radius=22)
    img = Image.alpha_composite(img, body)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((72, 82, 184, 224), radius=22, outline=(146, 78, 16, 255), width=4)
    # Top bevel highlight across shoulder of body
    d.line([(88, 86), (168, 86)], fill=(255, 228, 178, 190), width=4)

    # Dark anodized bottom cap with lanyard loop slot & glowing cyan LED
    cap = horiz_gradient_rect((SW, SH), (76, 198, 180, 222), (48, 52, 60), (74, 78, 88), radius=14)
    img = Image.alpha_composite(img, cap)
    d = ImageDraw.Draw(img)
    # Lanyard cutout
    d.rounded_rectangle((112, 206, 144, 215), radius=4, fill=(184, 184, 184, 255), outline=(36, 38, 44, 255), width=2)
    # Bright activity LED dot above bottom cap
    d.ellipse((121, 182, 135, 196), fill=(110, 232, 255, 255), outline=(140, 82, 20, 255), width=2)

    # Embossed USB trident emblem centered on stick body
    cx = 128
    for dy, col in [(2, (255, 222, 166, 170)), (0, (148, 76, 14, 230))]:
        d.line([(cx, 170 + dy), (cx, 110 + dy)], fill=col, width=6)
        d.polygon([(cx, 96 + dy), (cx - 10, 114 + dy), (cx + 10, 114 + dy)], fill=col)
        d.ellipse((cx - 8, 164 + dy, cx + 8, 180 + dy), fill=col)
        d.line([(cx, 152 + dy), (cx - 20, 138 + dy), (cx - 20, 126 + dy)], fill=col, width=5)
        d.ellipse((cx - 26, 116 + dy, cx - 14, 128 + dy), fill=col)
        d.line([(cx, 144 + dy), (cx + 20, 130 + dy), (cx + 20, 120 + dy)], fill=col, width=5)
        d.rectangle((cx + 14, 112 + dy, cx + 26, 124 + dy), fill=col)

    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_rounded_tile(c_top, c_bot, border_c):
    box = (26, 26, 230, 230)
    img = vertical_gradient_rect((SW, SH), box, c_top, c_bot, radius=44)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle(box, radius=44, outline=border_c, width=4)
    d.arc((34, 32, 222, 118), start=200, end=340, fill=(255, 255, 255, 90), width=4)
    return img


def make_net():
    """Network boot blue globe icon."""
    img = make_rounded_tile((72, 164, 242), (34, 96, 188), (24, 72, 148, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 245)
    d.ellipse((56, 56, 200, 200), outline=white, width=8)
    d.ellipse((90, 56, 166, 200), outline=white, width=7)
    d.line([(128, 56), (128, 200)], fill=white, width=7)
    d.line([(56, 128), (200, 128)], fill=white, width=7)
    d.arc((62, 74, 194, 116), start=10, end=170, fill=white, width=6)
    d.arc((62, 140, 194, 182), start=190, end=350, fill=white, width=6)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_wifi():
    """Network boot over a wireless card: the same tile, with waves."""
    img = make_rounded_tile((72, 164, 242), (34, 96, 188), (24, 72, 148, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 245)
    d.ellipse((114, 170, 142, 198), fill=white)
    for r in (46, 82, 118):
        d.arc((128 - r, 184 - r, 128 + r, 184 + r), start=225, end=315,
              fill=white, width=16)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_shell():
    """OpenBIOS Prompt / Firmware Console dark terminal icon."""
    img = make_rounded_tile((54, 58, 66), (30, 32, 38), (22, 24, 28, 255))
    bar = vertical_gradient_rect((SW, SH), (26, 26, 230, 74), (86, 98, 184), (64, 74, 150), radius=0)
    mask = Image.new("L", (SW, SH), 0)
    md = ImageDraw.Draw(mask)
    md.rounded_rectangle((26, 26, 230, 230), radius=44, fill=255)
    md.rectangle((0, 74, SW, SH), fill=0)
    bar.putalpha(mask)
    img = Image.alpha_composite(img, bar)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((26, 26, 230, 230), radius=44, outline=(28, 30, 36, 255), width=4)
    for ix, col in enumerate([(236, 106, 94, 255), (244, 191, 79, 255), (97, 197, 84, 255)]):
        cx = 54 + ix * 18
        d.ellipse((cx - 5, 45, cx + 5, 55), fill=col)
    fg = (242, 246, 252, 255)
    accent = (130, 214, 255, 255)
    d.rounded_rectangle((56, 108, 92, 168), radius=14, outline=fg, width=10)
    d.line([(114, 114), (148, 138), (114, 162)], fill=accent, width=11, joint="curve")
    d.rounded_rectangle((164, 158, 200, 170), radius=3, fill=fg)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_setup():
    """Three sliders on a graphite tile."""
    img = make_rounded_tile((142, 146, 156), (84, 88, 98), (62, 66, 74, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    for y, knob in ((80, 158), (128, 96), (176, 142)):
        d.rounded_rectangle((60, y - 5, 196, y + 5), radius=5, fill=white)
        d.ellipse((knob - 18, y - 18, knob + 18, y + 18), fill=white)
        d.ellipse((knob - 9, y - 9, knob + 9, y + 9), fill=(96, 100, 110, 255))
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_startup():
    """The symbol of a power switch on a green tile."""
    img = make_rounded_tile((104, 196, 112), (44, 142, 62), (30, 108, 46, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    d.arc((72, 76, 184, 188), start=-52, end=232, fill=white, width=15)
    d.rounded_rectangle((120, 58, 136, 130), radius=8, fill=white)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_security():
    """A padlock on an orange tile."""
    img = make_rounded_tile((250, 176, 64), (222, 118, 24), (170, 86, 14, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    d.arc((94, 60, 162, 144), start=180, end=360, fill=white, width=14)
    d.rectangle((94, 100, 107, 124), fill=white)
    d.rectangle((149, 100, 162, 124), fill=white)
    d.rounded_rectangle((76, 116, 180, 194), radius=14, fill=white)
    d.ellipse((117, 136, 139, 158), fill=(222, 118, 24, 255))
    d.rounded_rectangle((123, 148, 133, 176), radius=4, fill=(222, 118, 24, 255))
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_system():
    """An "i" for information on a blue tile."""
    img = make_rounded_tile((72, 164, 242), (34, 96, 188), (24, 72, 148, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    d.ellipse((114, 60, 142, 88), fill=white)
    d.rounded_rectangle((98, 104, 140, 118), radius=6, fill=white)
    d.rounded_rectangle((118, 104, 140, 190), radius=6, fill=white)
    d.rounded_rectangle((94, 178, 164, 193), radius=6, fill=white)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_log():
    """A sheet of paper with lines of text."""
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((50, 26, 206, 230), radius=16, fill=(250, 250, 252, 255),
                        outline=(120, 124, 132, 255), width=4)
    ink = (96, 100, 110, 255)
    for i, right in enumerate((178, 160, 182, 138, 172, 150, 120)):
        col = (210, 60, 54, 255) if i == 3 else ink
        d.rounded_rectangle((76, 56 + i * 22, right, 64 + i * 22), radius=4, fill=col)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_platform():
    """A chip on a violet tile."""
    img = make_rounded_tile((160, 132, 226), (102, 72, 178), (74, 50, 136, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    for k in (98, 128, 158):
        d.rounded_rectangle((k - 6, 54, k + 6, 202), radius=5, fill=white)
        d.rounded_rectangle((54, k - 6, 202, k + 6), radius=5, fill=white)
    d.rounded_rectangle((76, 76, 180, 180), radius=12, fill=white)
    d.rounded_rectangle((100, 100, 156, 156), radius=8, fill=(112, 82, 188, 255))
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_tpm():
    """A key on a gold tile."""
    img = make_rounded_tile((238, 196, 92), (196, 138, 30), (140, 94, 14, 255))
    d = ImageDraw.Draw(img)
    white = (255, 252, 244, 255)
    d.ellipse((56, 90, 132, 166), fill=white)
    d.ellipse((78, 112, 110, 144), fill=(212, 158, 48, 255))
    d.rounded_rectangle((122, 119, 204, 137), radius=6, fill=white)
    d.rounded_rectangle((184, 128, 202, 166), radius=6, fill=white)
    d.rounded_rectangle((154, 128, 170, 156), radius=6, fill=white)
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_secure():
    """A shield with a check mark on a teal tile."""
    img = make_rounded_tile((84, 196, 192), (22, 130, 134), (12, 96, 100, 255))
    d = ImageDraw.Draw(img)
    white = (244, 248, 255, 255)
    side = [(128 + 64 * math.cos(t), 118 + 84 * math.sin(t))
            for t in (math.pi / 2 * i / 24 for i in range(25))]
    d.polygon([(128, 52), (160, 66), (192, 70)] + side +
              [(256 - x, y) for x, y in reversed(side)] + [(64, 70), (96, 66)],
              fill=white)
    d.line([(96, 124), (120, 150), (162, 100)], fill=(28, 140, 144, 255),
           width=17, joint="curve")
    return add_shadow(img, dy=8, blur=9, opacity=95)


def make_lock():
    """Sleek modern Apple-style firmware padlock on pure black background."""
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 255))
    d = ImageDraw.Draw(img)
    col = (128, 128, 132, 255)
    d.arc((76, 24, 180, 128), start=180, end=360, fill=col, width=15)
    d.rectangle((76, 76, 91, 124), fill=col)
    d.rectangle((165, 76, 180, 124), fill=col)
    d.rounded_rectangle((48, 114, 208, 232), radius=24, fill=col)
    return img


# ---------------------------------------------------------------------------
# 24x24 Corner Circular OS Badges (positioned at bottom-right of 64x64 tile)
# ---------------------------------------------------------------------------

BADGE_BOX = (140, 140, 248, 248)  # 108x108 at 4x -> 27x27 at 1x, crisp & legible!


def badge_base(c_top, c_bot, rim_outer=(255, 255, 255, 255)):
    img = Image.new("RGBA", (SW, SH), (0, 0, 0, 0))
    # Subtle drop ring behind badge
    d = ImageDraw.Draw(img)
    x0, y0, x1, y1 = BADGE_BOX
    d.ellipse((x0 - 4, y0 - 2, x1 + 4, y1 + 6), fill=(24, 26, 32, 110))
    # White outer ring
    d.ellipse((x0 - 4, y0 - 4, x1 + 4, y1 + 4), fill=rim_outer)
    # Gradient disc interior
    grad = vertical_gradient_rect((SW, SH), BADGE_BOX, c_top, c_bot, radius=0)
    mask = Image.new("L", (SW, SH), 0)
    ImageDraw.Draw(mask).ellipse(BADGE_BOX, fill=255)
    grad.putalpha(mask)
    return Image.alpha_composite(img, grad)


def make_badge_efi():
    img = badge_base((62, 188, 246), (22, 108, 204))
    d = ImageDraw.Draw(img)
    # Crisp white "E" monogram inside cyan EFI circle
    w = (255, 255, 255, 255)
    d.rectangle((168, 166, 182, 222), fill=w)
    d.rectangle((168, 166, 220, 178), fill=w)
    d.rectangle((168, 188, 212, 200), fill=w)
    d.rectangle((168, 210, 220, 222), fill=w)
    return img


def make_badge_linux():
    img = badge_base((64, 74, 92), (32, 38, 48))
    d = ImageDraw.Draw(img)
    # Crisp mini penguin badge
    d.ellipse((166, 172, 222, 232), fill=(16, 18, 22, 255))
    d.ellipse((174, 158, 214, 196), fill=(16, 18, 22, 255))
    d.ellipse((174, 184, 214, 228), fill=(248, 250, 255, 255))
    d.ellipse((182, 169, 191, 178), fill=(255, 255, 255, 255))
    d.ellipse((197, 169, 206, 178), fill=(255, 255, 255, 255))
    d.polygon([(185, 181), (203, 181), (194, 192)], fill=(250, 180, 32, 255))
    d.ellipse((168, 222, 192, 234), fill=(250, 172, 32, 255))
    d.ellipse((196, 222, 220, 234), fill=(250, 172, 32, 255))
    return img


def make_badge_macos():
    img = badge_base((98, 182, 248), (44, 118, 212))
    d = ImageDraw.Draw(img)
    # Clean crisp white "X" badge (classic Apple OF Mac OS X badge motif!)
    w = (255, 255, 255, 255)
    d.line([(170, 168), (218, 220)], fill=w, width=14)
    d.line([(218, 168), (170, 220)], fill=w, width=14)
    return img


def make_badge_bsd():
    img = badge_base((224, 68, 68), (166, 30, 36))
    d = ImageDraw.Draw(img)
    # Crisp white "B" monogram inside crimson BSD circle
    w = (255, 255, 255, 255)
    d.rectangle((170, 166, 183, 222), fill=w)
    d.rounded_rectangle((172, 166, 216, 196), radius=14, outline=w, width=11)
    d.rounded_rectangle((172, 190, 220, 222), radius=15, outline=w, width=11)
    return img


def make_badge_win():
    img = badge_base((62, 152, 240), (24, 102, 198))
    d = ImageDraw.Draw(img)
    # Crisp 4-pane white window grid
    w = (255, 255, 255, 255)
    d.rectangle((168, 168, 191, 191), fill=w)
    d.rectangle((197, 168, 220, 191), fill=w)
    d.rectangle((168, 197, 191, 220), fill=w)
    d.rectangle((197, 197, 220, 220), fill=w)
    return img


def composite_for_picker(rgba_64, bg=(188, 188, 190), alpha_thresh=48):
    """Return (rgb_64, mask_bool_64) for transparent-edge blitting on gray UI."""
    px = rgba_64.load()
    rgb = Image.new("RGB", (W, H), bg)
    rpx = rgb.load()
    opaque = [[False] * W for _ in range(H)]
    for y in range(H):
        for x in range(W):
            r, g, b, a = px[x, y]
            if a >= alpha_thresh:
                opaque[y][x] = True
                fa = a / 255.0
                rpx[x, y] = (
                    int(round(r * fa + bg[0] * (1.0 - fa))),
                    int(round(g * fa + bg[1] * (1.0 - fa))),
                    int(round(b * fa + bg[2] * (1.0 - fa))),
                )
    return rgb, opaque


def packbits_encode(data):
    out = bytearray()
    n = len(data)
    i = 0
    while i < n:
        run = 1
        while i + run < n and run < 128 and data[i + run] == data[i]:
            run += 1
        if run >= 3:
            out.append(257 - run)
            out.append(data[i])
            i += run
        else:
            start = i
            lit = 0
            while i < n and lit < 128:
                if i + 2 < n and data[i] == data[i + 1] == data[i + 2]:
                    break
                i += 1
                lit += 1
            out.append(lit - 1)
            out.extend(data[start:start + lit])
    return bytes(out)


def main():
    makers = [
        make_hdd,
        make_cdrom,
        make_usb,
        make_net,
        make_shell,
        make_lock,
        make_badge_efi,
        make_badge_linux,
        make_badge_macos,
        make_badge_bsd,
        make_badge_win,
        make_wifi,
        make_setup,
        make_startup,
        make_security,
        make_system,
        make_log,
        make_platform,
        make_tpm,
        make_secure,
    ]
    raw_icons = [fn().resize((W, H), Image.Resampling.LANCZOS) for fn in makers]

    rgb_list = []
    mask_list = []
    for idx, im in enumerate(raw_icons):
        if idx == 5:  # padlock on pure black
            rgb_list.append(im.convert("RGB"))
            mask_list.append([[True] * W for _ in range(H)])
        elif 6 <= idx <= 10:  # crisp corner badges
            rgb, opq = composite_for_picker(im, bg=(220, 220, 224), alpha_thresh=96)
            rgb_list.append(rgb)
            mask_list.append(opq)
        else:
            rgb, opq = composite_for_picker(im)
            rgb_list.append(rgb)
            mask_list.append(opq)

    # Quantize all picker icons + badges into 144 shared colors,
    # plus 16 exact smooth gray levels for the black-background padlock.
    non_lock = [i for i in range(len(makers)) if i != 5]
    strip = Image.new("RGB", (W * len(non_lock), H))
    for k, i in enumerate(non_lock):
        strip.paste(rgb_list[i], (k * W, 0))
    q_strip = strip.quantize(colors=NCOLORS - 16, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    pal_raw = q_strip.getpalette()[: (NCOLORS - 16) * 3]
    palette = [(pal_raw[i * 3], pal_raw[i * 3 + 1], pal_raw[i * 3 + 2]) for i in range(NCOLORS - 16)]
    for i in range(16):
        t = i / 15.0
        palette.append((int(round(128 * t)), int(round(128 * t)), int(round(132 * t))))
    assert len(palette) == NCOLORS

    pal_img = Image.new("P", (1, 1))
    flat_pal = []
    for r, g, b in palette:
        flat_pal.extend([r, g, b])
    flat_pal.extend([0] * (768 - len(flat_pal)))
    pal_img.putpalette(flat_pal)

    rle_blobs = []
    decoded_bufs = []
    for idx in range(len(makers)):
        if idx == 5:
            rpx = rgb_list[idx].load()
            buf = bytearray(W * H)
            for y in range(H):
                for x in range(W):
                    r, g, b = rpx[x, y]
                    level = int(round(min(1.0, max(0.0, g / 128.0)) * 15))
                    buf[y * W + x] = BASE_IDX + (NCOLORS - 16) + level
        else:
            qim = rgb_list[idx].quantize(palette=pal_img, dither=Image.Dither.NONE)
            qpx = qim.load()
            opq = mask_list[idx]
            buf = bytearray(W * H)
            for y in range(H):
                for x in range(W):
                    buf[y * W + x] = (BASE_IDX + qpx[x, y]) if opq[y][x] else 0
        decoded_bufs.append(buf)
        rle_blobs.append(packbits_encode(buf))

    header_sz = 12
    pal_sz = NCOLORS * 3
    off_sz = len(rle_blobs) * 4
    cur_off = header_sz + pal_sz + off_sz

    out = bytearray()
    out.extend(b"OBIC")
    out.extend(struct.pack(">HHBBBB", W, H, len(rle_blobs), NCOLORS, BASE_IDX, 0))
    for r, g, b in palette:
        out.extend(bytes([r, g, b]))
    for blob in rle_blobs:
        out.extend(struct.pack(">I", cur_off))
        cur_off += len(blob)
    for blob in rle_blobs:
        out.extend(blob)

    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out_path = os.path.join(repo_root, "packages", "boot-icons.bin")
    with open(out_path, "wb") as f:
        f.write(out)

    print(f"Wrote {out_path}: {len(out)} bytes ({len(rle_blobs)} entries, {NCOLORS} colors)")
    for name, blob in zip(ICON_NAMES, rle_blobs):
        print(f"  {name:8s}: {len(blob):4d} bytes")

    if len(sys.argv) > 1:
        # Render realistic composited preview (HDD+Linux, CD+MacOS, USB+EFI, HDD+BSD, USB+Win, Net, Wi-Fi, Shell, Lock)
        combos = [
            (0, 7),   # HDD + Linux
            (1, 8),   # CD + Mac OS
            (2, 6),   # USB stick + EFI
            (0, 9),   # HDD + BSD
            (2, 10),  # USB stick + Windows
            (3, -1),  # Net
            (11, -1), # Wi-Fi
            (4, -1),  # OpenBIOS shell
            (5, -1),  # Lock on black
        ]
        prev = Image.new("RGB", (W * len(combos) + 16 * (len(combos) + 1), H + 32), (184, 184, 184))
        ppx = prev.load()
        for k, (base_i, badge_i) in enumerate(combos):
            ox = 16 + k * (W + 16)
            oy = 16
            if base_i == 5:
                ImageDraw.Draw(prev).rectangle((ox - 8, oy - 8, ox + W + 8, oy + H + 8), fill=(0, 0, 0))
            for y in range(H):
                for x in range(W):
                    v = decoded_bufs[base_i][y * W + x]
                    if badge_i >= 0 and decoded_bufs[badge_i][y * W + x] != 0:
                        v = decoded_bufs[badge_i][y * W + x]
                    if v != 0:
                        ppx[ox + x, oy + y] = palette[v - BASE_IDX]
        prev.save(sys.argv[1])
        print(f"Saved composited preview to {sys.argv[1]}")


if __name__ == "__main__":
    main()

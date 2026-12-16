"""Draws the app icon for both versions. Run it only to change the icon: python tools/make_icons.py"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

DARK, MINT = (22, 24, 27, 255), (61, 220, 151, 255)

def draw(size):
    s = size * 8  # draw big, then shrink, for smooth edges
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    u = s / 32
    d.rounded_rectangle((0, 0, s - 1, s - 1), 7.5 * u, fill=DARK)
    w = (3.4 if size <= 20 else 2.4) * u       # thicker lines at tray size
    a, b, arm = 6 * u, 26 * u, 5.6 * u
    for cx, cy, dx, dy in ((a, a, 1, 1), (b, a, -1, 1), (a, b, 1, -1), (b, b, -1, -1)):
        for x2, y2 in ((cx + dx * arm, cy), (cx, cy + dy * arm)):
            d.line((cx, cy, x2, y2), fill=MINT, width=round(w))
            for x, y in ((cx, cy), (x2, y2)):
                d.ellipse((x - w / 2, y - w / 2, x + w / 2, y + w / 2), fill=MINT)
    r = (5.2 if size <= 20 else 5.4) * u
    moon = Image.new("L", (s, s), 0)
    m = ImageDraw.Draw(moon)
    c = s / 2
    m.ellipse((c - r, c - r, c + r, c + r), fill=255)
    off = 2.9 * u
    m.ellipse((c - r + off, c - r - off * 0.8, c + r + off, c + r - off * 0.8), fill=0)
    img.paste(MINT, (0, 0), moon)
    return img.resize((size, size), Image.LANCZOS)

root = Path(__file__).parent.parent

sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [draw(s) for s in sizes]
images[-1].save(root / "windows/src/Darkshot/Assets/Darkshot.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])

# Mac icons have a margin around them and a bit of shadow
def draw_mac(size):
    inner = round(size * 824 / 1024)
    img, icon = Image.new("RGBA", (size, size), (0, 0, 0, 0)), draw(inner)
    at = ((size - inner) // 2, (size - inner) // 2)
    if size >= 64:
        shadow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        shadow.paste((0, 0, 0, 90), (at[0], at[1] + round(size * 0.012)), icon.getchannel("A"))
        img = shadow.filter(ImageFilter.GaussianBlur(size * 0.012))
    img.alpha_composite(icon, at)
    return img

mac = {s: draw_mac(s) for s in (16, 32, 64, 128, 256, 512, 1024)}
mac[1024].save(root / "mac/Resources/Darkshot.icns", append_images=[mac[s] for s in (16, 32, 64, 128, 256, 512)])

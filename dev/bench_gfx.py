"""Sets the game's Graphics.ini to borderless full screen at the main display's own resolution (for dev/bench.sh).
The rest of the settings are left as they are. Usage: bench_gfx.py <Graphics.ini>"""
import ctypes
import json
import sys

path = sys.argv[1]
user32 = ctypes.windll.user32
user32.SetProcessDPIAware()
width, height = user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)

with open(path, encoding="utf-8-sig") as f:
    settings = json.load(f)


def ratio(w, h):
    a, b = w, h
    while b:
        a, b = b, a % b
    return {"X": w // a, "Y": h // a}


settings["DisplaySettings"] = {"Display": 0, "FullScreenMode": 1, "Resolution": {"Width": width, "Height": height}, "AspectRatio": ratio(width, height)}
for stored in settings.get("Stored", []):
    if stored.get("Index") == 0:
        stored["FullScreenResolution"] = {"Width": width, "Height": height}
        stored["FullScreenAspectRatio"] = ratio(width, height)

with open(path, "w", encoding="utf-8", newline="\r\n") as f:
    json.dump(settings, f, indent=2)
print(f"Graphics: borderless full screen {width}x{height}")

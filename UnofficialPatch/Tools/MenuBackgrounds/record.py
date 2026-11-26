"""Records the main menu's pictures (MenuBackground_Patches) and writes their index. A development aid: it drives a
running game through TOTS_Control (the localhost control server from the separate TOTS_MCP repository, port 8765)
and UnofficialPatch's own control tools (unofficial_patch_menu_record, unofficial_patch_area_floor).

    python record.py preview SLUG [HOUR]   one picture of a location (to tools/previews), at a time of day
    python record.py record [SLUG...]      the pictures of these locations (default: all) at every time of day
    python record.py index                 write ../../UnofficialPatch/MenuBackgrounds/index.json (scans interiors: needs the game)

Every location in locations.json has the spot the player is warped to (the world streams in around it), the camera
(x, y, z, yaw, pitch) and optionally an interior (the game area whose floor makes a save use this location). Pictures
are rendered without hobbits, animals, fish shadows, the guide bird or UI, then saved at the size and quality given.
The clock is set for each time of day; the weather is held dry. Nothing is saved: do not save the game afterwards.
"""
import io
import json
import os
import sys
import time
import urllib.request

from PIL import Image

BASE = "http://127.0.0.1:8765"
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "UnofficialPatch", "MenuBackgrounds"))
PREVIEWS = os.path.join(HERE, "previews")
CONFIG = json.load(open(os.path.join(HERE, "locations.json"), encoding="utf-8"))


def post(path, body, timeout=60):
    request = urllib.request.Request(BASE + path, data=json.dumps(body).encode(), headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.loads(response.read().decode())


def location(slug):
    for entry in CONFIG["locations"]:
        if entry["slug"] == slug:
            return entry
    raise SystemExit(f"no location {slug}")


def go_to(entry):
    x, y, z = entry["player"]
    post("/player/warp", {"x": x, "y": y, "z": z}, timeout=120)
    time.sleep(7)


def set_time(hour, minute):
    post("/time/set", {"hour": hour, "minute": minute})
    post("/debug/weather", {"weather": "Dry"})
    time.sleep(2.5)


def shoot(entry, folder, name):
    x, y, z, yaw, pitch = entry["camera"]
    os.makedirs(folder, exist_ok=True)
    raw = "_raw_" + name
    post("/mods/unofficial_patch/menu_record", {"file": raw, "folder": folder, "quality": 95,
                                                "position": {"x": x, "y": y, "z": z}, "yaw": yaw, "pitch": pitch})
    width, height = CONFIG["size"]
    image = Image.open(os.path.join(folder, raw)).convert("RGB").resize((width, height), Image.Resampling.LANCZOS)
    image.save(os.path.join(folder, name), "JPEG", quality=CONFIG["quality"], optimize=True, progressive=True)
    os.remove(os.path.join(folder, raw))


def main():
    command, args = sys.argv[1], sys.argv[2:]
    if command == "preview":
        entry = location(args[0])
        go_to(entry)
        hour = float(args[1]) if len(args) > 1 else 10.5
        set_time(int(hour), int(round(hour % 1 * 60)))
        shoot(entry, PREVIEWS, f"{entry['slug']}.jpg")
        print(os.path.join(PREVIEWS, f"{entry['slug']}.jpg"))
    elif command == "record":
        for entry in [location(s) for s in args] or CONFIG["locations"]:
            go_to(entry)
            for name, hour, minute in CONFIG["times"]:
                set_time(hour, minute)
                shoot(entry, OUT, f"{entry['slug']}-{name}.jpg")
            print(entry["slug"], "recorded")
    elif command == "index":
        locations = []
        for entry in CONFIG["locations"]:
            item = {"name": entry["name"], "x": entry["player"][0], "y": entry["player"][1], "z": entry["player"][2]}
            interior = entry.get("interior")
            if interior:
                go_to(entry)
                x0, z0, x1, z1, y, cell = interior["scan"]
                scan = post("/mods/unofficial_patch/area_floor", {"area": interior["area"], "x0": x0, "z0": z0, "x1": x1, "z1": z1, "y": y, "cell": cell})
                item["interior"] = {"floor": interior["floor"], "boxes": scan["boxes"] + interior.get("extraBoxes", [])}
            item["pictures"] = [{"file": f"{entry['slug']}-{name}.jpg", "hour": hour + minute / 60}
                                for name, hour, minute in CONFIG["times"] if os.path.exists(os.path.join(OUT, f"{entry['slug']}-{name}.jpg"))]
            locations.append(item)
        comment = ("Main-menu pictures for UnofficialPatch's MenuBackground_Patches, written by Tools/MenuBackgrounds/record.py. Per location: where the "
                   "player stood (x, y, z), an interior's floor boxes if any, and one picture per time of day (hour, 0-24).")
        with open(os.path.join(OUT, "index.json"), "w", encoding="utf-8") as f:
            f.write("{\n \"_comment\": " + json.dumps(comment) + ",\n \"locations\": [\n")
            f.write(",\n".join("  " + json.dumps(l) for l in locations))
            f.write("\n ]\n}\n")
        print(len(locations), "locations")
    else:
        raise SystemExit(__doc__)


if __name__ == "__main__":
    main()

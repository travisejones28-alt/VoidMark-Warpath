# Builds a small WoW-style VoidMarkForever.lua saved-variables layout for the Kill Board tests.
import calendar, datetime, os, sys
root = sys.argv[1]
def ts(s): return calendar.timegm(datetime.datetime.strptime(s, "%Y-%m-%d %H:%M").timetuple())
def lua(v, ind=1):
    t = "\t" * ind
    if isinstance(v, bool): return "true" if v else "false"
    if isinstance(v, (int, float)): return repr(v)
    if isinstance(v, str): return '"' + v.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n") + '"'
    if isinstance(v, list):
        out = "{\n"
        for i, x in enumerate(v, 1): out += t + lua(x, ind + 1) + ", -- [" + str(i) + "]\n"
        return out + "\t" * (ind - 1) + "}"
    out = "{\n"
    for k, x in v.items():
        key = "[" + (str(k) if isinstance(k, int) else lua(k)) + "]"
        out += t + key + " = " + lua(x, ind + 1) + ",\n"
    return out + "\t" * (ind - 1) + "}"
def ev(i, when, victim, killer, zone, cls="WARRIOR"):
    return i, {"id": i, "t": ts(when), "name": victim, "guid": "Player-1-" + i, "zone": zone, "subZone": 'Booty "Bay"\\docks',
               "level": 60, "class": cls, "killer": killer, "faction": "Horde"}
SR, SS = "Voidmark Soulreaver", "Voidmark Shadowstep"
STV, HB = "Stranglethorn Vale", "Hillsbrad Foothills"
a = dict([
    ev("A-1", "2026-11-20 20:00", "Oldguy", SR, "Duskwood"),
    ev("A-2", "2026-11-23 10:00", "Brightblade", SR, "Duskwood"),
    ev("A-3", "2026-11-24 16:00", "Brightblade", SR, STV),
    ev("A-4", "2026-11-24 16:05", "Tankyboi", SR, STV),
    ev("A-5", "2026-11-24 18:00", "BRIGHTBLADE", SR, STV),
    ev("A-6", "2026-11-26 02:00", "Brightblade", SR, STV),
    ev("A-7", "2026-11-27 22:00", "Gnomer", SR, "Tanaris"),
])
b = dict([
    ev("B-1", "2026-11-25 20:00", "Ashvéil", SS, HB, "PALADIN"),
    ev("B-2", "2026-11-25 20:10", "Lightwell", SS, HB, "PRIEST"),
])
acc1 = {"TaliaaGankGlobal": {"Forever": {"GankHistory": {"version": 8, "eventCount": 9,
          "events": {**a, **{k: v for k, v in b.items()}},
          "legacyFloors": {"brightblade": {"legacyGap": 5, "version": 2}, "old one": {"floor": 10, "repoAtCapture": 7}}}}},
        "TaliaaGankPlayerDeaths": {"events": [{"t": ts("2026-11-23 12:00")}, {"t": ts("2026-11-24 19:00")}]},
        "VoidMarkKillEffects": {"enabled": False}, "note": "line1\nline2 -- not a comment"}
acc2 = {"TaliaaGankGlobal": {"Forever": {"GankHistory": {"version": 8,
          "events": {**b, "A-3": a["A-3"], "A-7": a["A-7"], "broken": {"t": 5}},
          "legacyFloors": {"brightblade": {"legacyGap": 4, "version": 2}}}}},
        "TaliaaGankPlayerDeaths": {"events": [{"t": ts("2026-11-28 01:00")}]}}
for name, db in (("ACCOUNT1", acc1), ("ACCOUNT2", acc2)):
    d = os.path.join(root, "WTF", "Account", name, "SavedVariables"); os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, "VoidMarkForever.lua"), "w", encoding="utf-8", newline="\r\n") as f:
        f.write("\nVoidMarkDB = " + lua(db) + "\nTaliaaBoatsDB = nil\nTRD_DB = {\n\t[\"x\"] = -1.5e+3,\n}\n")
d = os.path.join(root, "WTF", "Account", "EMPTYACC", "SavedVariables"); os.makedirs(d, exist_ok=True)
os.makedirs(os.path.join(root, "Interface", "AddOns"), exist_ok=True)
open(os.path.join(root, "Interface", "AddOns", ".keep"), "w").close()

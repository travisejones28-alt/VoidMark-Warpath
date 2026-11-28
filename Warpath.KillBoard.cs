// VoidMark Warpath Kill Board (3.12.0 beta).
// Reads the kill history VoidMark Forever already saves (WTF\Account\*\SavedVariables\
// VoidMarkForever.lua) on this PC and shows it in Warpath: a small card under the addon list
// and a full board that opens in the same window. Read-only: nothing is written to WoW and
// nothing is uploaded. Compiled when Warpath opens, separately from the rest of Warpath, so a
// problem here only hides the Kill Board.
// C# 5 only (Windows PowerShell 5.1 compiles this with the .NET Framework compiler).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Warpath.KillBoard {

    // ---------------------------------------------------------------- Lua saved variables

    public class LuaTable : Dictionary<object, object> {
        public object Get(string key) { object v; return TryGetValue(key, out v) ? v : null; }
        public LuaTable Table(string key) { return Get(key) as LuaTable; }
        public string Str(string key) { var v = Get(key); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
        public double Num(string key) { return Lua.ToNumber(Get(key)); }
    }

    // Reads the files WoW writes for SavedVariables: name = value lines, tables with
    // ["key"] = value / [1] = value / bare values, strings with \" \\ \n and \ddd escapes,
    // numbers, true/false/nil, and -- comments.
    public class Lua {
        readonly string s; int i;
        Lua(string text) { s = text ?? ""; }

        public static double ToNumber(object v) {
            if (v is double) return (double)v;
            double d;
            if (v is string && double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0;
        }

        public static Dictionary<string, object> ParseFile(string text) {
            var p = new Lua(text); var result = new Dictionary<string, object>();
            while (true) {
                p.Skip();
                if (p.i >= p.s.Length) break;
                string name = p.Ident();
                if (name == null) throw p.Fail("expected a name");
                p.Skip();
                if (!p.Eat('=')) throw p.Fail("expected =");
                result[name] = p.Value();
            }
            return result;
        }

        Exception Fail(string what) { return new FormatException("Saved data: " + what + " at character " + i); }

        void Skip() {
            while (i < s.Length) {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '﻿') { i++; continue; }
                if (c == '-' && i + 1 < s.Length && s[i + 1] == '-') {
                    i += 2;
                    if (i + 1 < s.Length && s[i] == '[' && s[i + 1] == '[') {
                        int end = s.IndexOf("]]", i + 2, StringComparison.Ordinal);
                        i = end < 0 ? s.Length : end + 2;
                    } else {
                        while (i < s.Length && s[i] != '\n') i++;
                    }
                    continue;
                }
                break;
            }
        }

        bool Eat(char c) { if (i < s.Length && s[i] == c) { i++; return true; } return false; }

        string Ident() {
            int start = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
            return i > start ? s.Substring(start, i - start) : null;
        }

        object Value() {
            Skip();
            if (i >= s.Length) throw Fail("unexpected end");
            char c = s[i];
            if (c == '{') return Table();
            if (c == '"' || c == '\'') return Str();
            if (c == '-' || c == '.' || char.IsDigit(c)) return Number();
            string word = Ident();
            if (word == "true") return true;
            if (word == "false") return false;
            if (word == "nil") return null;
            if (word == "inf" || word == "nan") return 0.0;
            throw Fail("unexpected value");
        }

        double Number() {
            int start = i;
            if (s[i] == '-') i++;
            if (i + 1 < s.Length && s[i] == '0' && (s[i + 1] == 'x' || s[i + 1] == 'X')) {
                i += 2; int hs = i;
                while (i < s.Length && Uri.IsHexDigit(s[i])) i++;
                double hv = (double)Convert.ToInt64(s.Substring(hs, i - hs), 16);
                return s[start] == '-' ? -hv : hv;
            }
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' ||
                   ((s[i] == '+' || s[i] == '-') && (s[i - 1] == 'e' || s[i - 1] == 'E')))) i++;
            string text = s.Substring(start, i - start);
            if (text == "-") {
                // "-inf" / "-nan" as WoW sometimes writes them.
                Ident(); return 0;
            }
            double d;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw Fail("bad number");
            return d;
        }

        string Str() {
            char quote = s[i++]; var sb = new StringBuilder();
            while (true) {
                if (i >= s.Length) throw Fail("unfinished text");
                char c = s[i++];
                if (c == quote) break;
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw Fail("unfinished text");
                char e = s[i++];
                switch (e) {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '\n': sb.Append('\n'); break;
                    default:
                        if (char.IsDigit(e)) {
                            int n = e - '0', count = 1;
                            while (count < 3 && i < s.Length && char.IsDigit(s[i])) { n = n * 10 + (s[i++] - '0'); count++; }
                            sb.Append((char)(n & 0xFF));
                        } else sb.Append(e);
                        break;
                }
            }
            return FixBytes(sb.ToString());
        }

        // \ddd escapes are raw UTF-8 bytes; turn runs of them back into text.
        static string FixBytes(string text) {
            bool high = false;
            foreach (char c in text) if (c >= 0x80 && c <= 0xFF) { high = true; break; }
            if (!high) return text;
            bool allBytes = true;
            foreach (char c in text) if (c > 0xFF) { allBytes = false; break; }
            if (!allBytes) return text;
            var bytes = new byte[text.Length];
            for (int k = 0; k < text.Length; k++) bytes[k] = (byte)text[k];
            try { return new UTF8Encoding(false, true).GetString(bytes); } catch { return text; }
        }

        LuaTable Table() {
            i++; var t = new LuaTable(); double next = 1;
            while (true) {
                Skip();
                if (i >= s.Length) throw Fail("unfinished table");
                if (s[i] == '}') { i++; break; }
                object key = null, value;
                if (s[i] == '[') {
                    i++; key = Value(); Skip();
                    if (!Eat(']')) throw Fail("expected ]");
                    Skip();
                    if (!Eat('=')) throw Fail("expected =");
                    value = Value();
                } else {
                    int save = i; string word = Ident();
                    if (word != null && word != "true" && word != "false" && word != "nil") {
                        Skip();
                        if (i < s.Length && s[i] == '=' && (i + 1 >= s.Length || s[i + 1] != '=')) { i++; key = word; value = Value(); }
                        else { i = save; value = Value(); }
                    } else { i = save; value = Value(); }
                }
                if (key == null) { key = next; next++; }
                if (value != null) t[key is double || key is string ? key : Convert.ToString(key, CultureInfo.InvariantCulture)] = value;
                Skip();
                if (!Eat(',')) Eat(';');
            }
            return t;
        }
    }

    // ---------------------------------------------------------------- data

    public class KillEvent {
        public string Id, Victim, Zone, Class, Killer, Level;
        public long Time;
    }

    public class KillData {
        public readonly List<KillEvent> Events = new List<KillEvent>();
        public readonly List<long> Deaths = new List<long>();
        public long LegacyKills;          // kills from before VoidMark kept dates; counted in all-time only
        public long OldestDeath;          // deaths are only kept for about two weeks
        public int Accounts;              // accounts with VoidMark Forever data
        public string Error = "";
        public DateTime LoadedAt;

        public static string AccountsFolder(string addOnsFolder) {
            if (string.IsNullOrWhiteSpace(addOnsFolder)) return null;
            string addOns = addOnsFolder.Trim().TrimEnd('\\', '/');
            string iface = Path.GetDirectoryName(addOns);
            if (iface == null) return null;
            string client = Path.GetDirectoryName(iface);
            if (client == null) return null;
            return Path.Combine(Path.Combine(client, "WTF"), "Account");
        }

        public static List<string> Files(string addOnsFolder) {
            var files = new List<string>();
            string accounts = AccountsFolder(addOnsFolder);
            if (accounts == null || !Directory.Exists(accounts)) return files;
            foreach (var dir in Directory.GetDirectories(accounts)) {
                string f = Path.Combine(Path.Combine(dir, "SavedVariables"), "VoidMarkForever.lua");
                if (File.Exists(f)) files.Add(f);
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        public static KillData Load(string addOnsFolder) {
            var data = new KillData { LoadedAt = DateTime.Now };
            var byId = new Dictionary<string, KillEvent>();
            var legacy = new Dictionary<string, double>();
            var errors = new List<string>();
            foreach (var file in Files(addOnsFolder)) {
                try {
                    var vars = Lua.ParseFile(File.ReadAllText(file, Encoding.UTF8));
                    object dbObj; vars.TryGetValue("VoidMarkDB", out dbObj);
                    var db = dbObj as LuaTable;
                    if (db == null) continue;
                    data.Accounts++;
                    AddAccount(data, db, byId, legacy);
                } catch (Exception ex) {
                    errors.Add(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + ": " + ex.Message);
                }
            }
            data.Events.AddRange(byId.Values.OrderBy(e => e.Time));
            data.Deaths.Sort();
            foreach (var v in legacy.Values) data.LegacyKills += (long)Math.Max(0, v);
            data.Error = string.Join("; ", errors.ToArray());
            return data;
        }

        static void AddAccount(KillData data, LuaTable db, Dictionary<string, KillEvent> byId, Dictionary<string, double> legacy) {
            var global = db.Table("TaliaaGankGlobal");
            var forever = global == null ? null : global.Table("Forever");
            var history = forever == null ? null : forever.Table("GankHistory");
            var events = history == null ? null : history.Table("events");
            if (events != null) {
                foreach (var kv in events) {
                    var e = kv.Value as LuaTable;
                    if (e == null) continue;
                    string id = e.Str("id");
                    if (id == "") id = Convert.ToString(kv.Key, CultureInfo.InvariantCulture);
                    long t = (long)e.Num("t");
                    string victim = e.Str("name");
                    if (t <= 0 || victim == "" || byId.ContainsKey(id)) continue;
                    byId[id] = new KillEvent {
                        Id = id, Time = t, Victim = victim, Zone = e.Str("zone"), Class = e.Str("class"),
                        Killer = e.Str("killer"), Level = e.Str("level")
                    };
                }
            }
            var floors = history == null ? null : history.Table("legacyFloors");
            if (floors != null) {
                foreach (var kv in floors) {
                    var f = kv.Value as LuaTable;
                    if (f == null) continue;
                    double gap = f.Get("legacyGap") != null ? f.Num("legacyGap") : Math.Max(0, f.Num("floor") - f.Num("repoAtCapture"));
                    string key = Convert.ToString(kv.Key, CultureInfo.InvariantCulture);
                    double old;
                    if (!legacy.TryGetValue(key, out old) || gap > old) legacy[key] = gap;
                }
            }
            // Deaths are kept per WoW account (not per character) for about two weeks.
            var deaths = db.Table("TaliaaGankPlayerDeaths");
            var list = deaths == null ? null : deaths.Table("events");
            if (list != null) {
                foreach (var v in list.Values) {
                    var d = v as LuaTable;
                    long t = d == null ? 0 : (long)d.Num("t");
                    if (t <= 0) continue;
                    data.Deaths.Add(t);
                    if (data.OldestDeath == 0 || t < data.OldestDeath) data.OldestDeath = t;
                }
            }
        }
    }

    public class CharacterRow {
        public string Name, TopZone;
        public int Kills, Unique;
        public long LastKill;
    }

    public class Stats {
        public bool Week;
        public long Start, End;
        public int Kills, Unique, Deaths, BestStreak;
        public bool DeathsKnown;
        public long LegacyKills;
        public string TopZone = ""; public int TopZoneKills;
        public string FavoriteTarget = ""; public int FavoriteTargetKills;
        public string BestDay = ""; public int BestDayKills;
        public readonly List<CharacterRow> Characters = new List<CharacterRow>();
        public int TotalKills { get { return Kills + (int)LegacyKills; } }
        public string KD {
            get {
                if (!DeathsKnown) return "—";
                if (Deaths == 0) return Kills == 0 ? "—" : Kills.ToString(CultureInfo.InvariantCulture) + ".00";
                return ((double)Kills / Deaths).ToString("0.00", CultureInfo.InvariantCulture);
            }
        }

        public static DateTime UnixToLocal(long t) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime(); }
        public static long ToUnix(DateTime utc) { return (long)(utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        // The weekly reset on US realms: Tuesday 15:00 UTC (8 AM Pacific in summer).
        public static long WeekStart(DateTime nowUtc) {
            nowUtc = nowUtc.ToUniversalTime();
            var d = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, 15, 0, 0, DateTimeKind.Utc);
            int back = ((int)d.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7;
            d = d.AddDays(-back);
            if (d > nowUtc) d = d.AddDays(-7);
            return ToUnix(d);
        }

        public static Stats Build(KillData data, bool week, DateTime nowUtc) {
            var st = new Stats { Week = week };
            long now = ToUnix(nowUtc);
            st.End = now + 60;
            st.Start = week ? WeekStart(nowUtc) : 0;
            var kills = data.Events.Where(e => e.Time >= st.Start && e.Time <= st.End).ToList();
            st.Kills = kills.Count;
            st.Unique = kills.Select(e => e.Victim.ToLowerInvariant()).Distinct().Count();
            if (!week) st.LegacyKills = data.LegacyKills;

            // Deaths only go back about two weeks, so K/D exists for the week only.
            st.DeathsKnown = week;
            st.Deaths = week ? data.Deaths.Count(t => t >= st.Start && t <= st.End) : 0;

            // Longest run of kills without dying. All time can only use the last two weeks.
            long streakFrom = week ? st.Start : (data.OldestDeath > 0 ? data.OldestDeath : now - 15 * 86400);
            var timeline = data.Events.Where(e => e.Time >= streakFrom && e.Time <= st.End).Select(e => new KeyValuePair<long, int>(e.Time, 0))
                .Concat(data.Deaths.Where(t => t >= streakFrom && t <= st.End).Select(t => new KeyValuePair<long, int>(t, 1)))
                .OrderBy(p => p.Key).ThenBy(p => p.Value);
            int run = 0;
            foreach (var p in timeline) { if (p.Value == 0) { run++; if (run > st.BestStreak) st.BestStreak = run; } else run = 0; }

            var zone = kills.Where(e => e.Zone != "").GroupBy(e => e.Zone).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
            if (zone != null) { st.TopZone = zone.Key; st.TopZoneKills = zone.Count(); }
            var fav = kills.GroupBy(e => e.Victim.ToLowerInvariant()).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
            if (fav != null && fav.Count() > 1) { st.FavoriteTarget = fav.First().Victim; st.FavoriteTargetKills = fav.Count(); }
            var day = kills.GroupBy(e => UnixToLocal(e.Time).Date).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).FirstOrDefault();
            if (day != null) { st.BestDay = day.Key.ToString("dddd, MMM d", CultureInfo.CurrentCulture); st.BestDayKills = day.Count(); }

            foreach (var g in kills.GroupBy(e => e.Killer == "" ? "Unknown" : e.Killer)) {
                var z = g.Where(e => e.Zone != "").GroupBy(e => e.Zone).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).FirstOrDefault();
                st.Characters.Add(new CharacterRow {
                    Name = g.Key, Kills = g.Count(), Unique = g.Select(e => e.Victim.ToLowerInvariant()).Distinct().Count(),
                    TopZone = z == null ? "" : z.Key, LastKill = g.Max(e => e.Time)
                });
            }
            st.Characters.Sort((a, b) => b.Kills != a.Kills ? b.Kills.CompareTo(a.Kills) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return st;
        }
    }

    // ---------------------------------------------------------------- drawing helpers

    static class Look {
        public static readonly Color Window = ColorTranslator.FromHtml("#07040C"), Panel = ColorTranslator.FromHtml("#120A1E"),
            Raised = ColorTranslator.FromHtml("#1E1233"), Accent = ColorTranslator.FromHtml("#8B3DFF"), Hover = ColorTranslator.FromHtml("#A35CFF"),
            Highlight = ColorTranslator.FromHtml("#C77DFF"), Text = ColorTranslator.FromHtml("#F3E9FF"), Secondary = ColorTranslator.FromHtml("#B08CE6"),
            Muted = ColorTranslator.FromHtml("#9C88BF"), Border = ColorTranslator.FromHtml("#4B2A7A"), Line = ColorTranslator.FromHtml("#2A1A42"),
            Gold = ColorTranslator.FromHtml("#E8C15A"), Warning = ColorTranslator.FromHtml("#FFC450");

        static string serifName;
        public static Font Serif(float size) {
            if (serifName == null) {
                serifName = "Georgia";
                try {
                    using (var fonts = new System.Drawing.Text.InstalledFontCollection())
                        foreach (var f in fonts.Families) if (f.Name.Equals("Cinzel", StringComparison.OrdinalIgnoreCase)) { serifName = "Cinzel"; break; }
                } catch { }
            }
            return new Font(serifName, size, FontStyle.Bold);
        }

        public static GraphicsPath Round(RectangleF r, float radius) {
            var p = new GraphicsPath(); float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }

        public static void Box(Graphics g, Rectangle r, Color fill, Color border, float radius) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), radius))
            using (var b = new SolidBrush(fill)) {
                g.FillPath(b, path);
                if (border != Color.Empty) using (var pen = new Pen(border, 1)) g.DrawPath(pen, path);
            }
        }

        public static void Draw(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags extra) {
            TextRenderer.DrawText(g, text ?? "", font, r, color, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | extra);
        }

        public static string Ago(long t) {
            if (t <= 0) return "";
            var span = DateTime.Now - Stats.UnixToLocal(t);
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalHours < 1) return ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min ago";
            if (span.TotalDays < 1) return ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + " h ago";
            if (span.TotalDays < 14) return ((int)span.TotalDays).ToString(CultureInfo.InvariantCulture) + " d ago";
            return Stats.UnixToLocal(t).ToString("MMM d", CultureInfo.CurrentCulture);
        }

        // VoidMark stores "First-Last"; show "First Last" like the addon does.
        public static string Name(string n) {
            if (string.IsNullOrEmpty(n)) return "";
            int dash = n.IndexOf('-');
            return dash > 0 ? n.Substring(0, dash) + " " + n.Substring(dash + 1) : n;
        }

        public static string N(long n) { return n.ToString("#,0", CultureInfo.CurrentCulture); }
    }

    // A flat purple button that draws itself (real Button: keyboard and screen readers work).
    public class FlatButton : Button {
        public bool Selected;
        bool hover;
        public FlatButton(string text) {
            Text = text; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 10, FontStyle.Bold); ForeColor = Look.Text; BackColor = Look.Panel;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Look.Panel);
            Color fill = Selected ? Look.Accent : (hover ? Look.Raised : Look.Panel);
            Look.Box(g, ClientRectangle, fill, Selected ? Look.Accent : Look.Border, 7);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Selected ? Color.White : Look.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(4, 4, Width - 8, Height - 8), Look.Text, fill);
        }
    }

    // ---------------------------------------------------------------- the small card

    public class KillCard : Panel {
        readonly Board board;
        public readonly FlatButton Open = new FlatButton("Open board ›");
        public KillCard(Board b) {
            board = b; DoubleBuffered = true; BackColor = Look.Window;
            Open.SetBounds(576, 10, 124, 34); Open.Click += delegate { board.ShowBoard(true); };
            Controls.Add(Open);
            AccessibleName = "Kill Board";
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            Look.Box(g, new Rectangle(0, 0, Width, Height), Color.FromArgb(235, Look.Panel), Look.Border, 8);
            using (var title = Look.Serif(13)) Look.Draw(g, "KILL BOARD", title, new Rectangle(16, 12, 150, 28), Look.Highlight, TextFormatFlags.Left);
            using (var small = new Font("Segoe UI", 9)) Look.Draw(g, "This week · resets Tuesday · your characters", small, new Rectangle(166, 13, 400, 28), Look.Muted, TextFormatFlags.Left);
            var st = board.Week;
            string message = board.Message;
            if (message == null && st == null) message = "Reading your VoidMark data…";
            if (message != null) {
                using (var f = new Font("Segoe UI", 10)) TextRenderer.DrawText(g, message, f, new Rectangle(16, 56, Width - 32, Height - 72), Look.Secondary,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                return;
            }
            // You this week.
            var you = new Rectangle(16, 54, 200, Height - 70);
            Look.Box(g, you, Look.Raised, Color.Empty, 8);
            using (var tiny = new Font("Segoe UI", 8, FontStyle.Bold)) Look.Draw(g, "YOU THIS WEEK", tiny, new Rectangle(you.X + 12, you.Y + 8, 180, 18), Look.Secondary, TextFormatFlags.Left);
            using (var big = new Font("Segoe UI", 22, FontStyle.Bold)) using (var f = new Font("Segoe UI", 10)) {
                string count = Look.N(st.Kills);
                int w = TextRenderer.MeasureText(g, count, big, new Size(200, 40), TextFormatFlags.NoPadding).Width;
                Look.Draw(g, count, big, new Rectangle(you.X + 12, you.Y + 26, w + 8, 40), Look.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding);
                Look.Draw(g, st.Kills == 1 ? "kill" : "kills", f, new Rectangle(you.X + 18 + w, you.Y + 38, 70, 24), Look.Muted, TextFormatFlags.Left);
            }
            using (var f = new Font("Segoe UI", 9)) Look.Draw(g, "K/D " + st.KD + " · " + Look.N(st.Unique) + " unique", f, new Rectangle(you.X + 12, you.Y + 68, 184, 20), Look.Text, TextFormatFlags.Left);

            // Highlights.
            var lines = new List<string[]>();
            lines.Add(new[] { "Best streak", st.BestStreak > 0 ? st.BestStreak + " in a row" : "—" });
            lines.Add(new[] { "Favorite target", st.FavoriteTarget != "" ? Look.Name(st.FavoriteTarget) + " (" + st.FavoriteTargetKills + ")" : "—" });
            lines.Add(new[] { "Hot zone", st.TopZone != "" ? st.TopZone + " (" + st.TopZoneKills + ")" : "—" });
            int y = 58;
            using (var label = new Font("Segoe UI", 9)) using (var value = new Font("Segoe UI", 10, FontStyle.Bold))
                foreach (var l in lines) {
                    Look.Draw(g, l[0], label, new Rectangle(236, y, 120, 26), Look.Muted, TextFormatFlags.Left);
                    Look.Draw(g, l[1], value, new Rectangle(356, y, Width - 372, 26), Look.Text, TextFormatFlags.Left);
                    y += 30;
                }
        }
    }

    // ---------------------------------------------------------------- the full board

    public class BoardPanel : Panel {
        readonly Board board;
        readonly FlatButton back = new FlatButton("‹ Addons"), week = new FlatButton("This week"), all = new FlatButton("All time");
        public bool ShowWeek = true;
        public BoardPanel(Board b) {
            board = b; DoubleBuffered = true; BackColor = Look.Window;
            back.SetBounds(16, 12, 104, 34); back.Click += delegate { board.ShowBoard(false); };
            week.SetBounds(484, 12, 104, 34); week.Click += delegate { ShowWeek = true; Sync(); };
            all.SetBounds(596, 12, 104, 34); all.Click += delegate { ShowWeek = false; Sync(); };
            Controls.AddRange(new Control[] { back, week, all });
            Sync();
        }
        void Sync() { week.Selected = ShowWeek; all.Selected = !ShowWeek; week.Invalidate(); all.Invalidate(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            Look.Box(g, new Rectangle(0, 0, Width, Height), Color.FromArgb(245, Look.Panel), Look.Border, 8);
            using (var title = Look.Serif(16)) Look.Draw(g, "Kill Board", title, new Rectangle(132, 12, 300, 34), Look.Text, TextFormatFlags.Left);
            var st = ShowWeek ? board.Week : board.AllTime;
            using (var small = new Font("Segoe UI", 9)) {
                string period = ShowWeek
                    ? "Week of " + Stats.UnixToLocal(st == null ? 0 : st.Start).ToString("MMM d", CultureInfo.CurrentCulture) + " · resets Tuesday"
                    : "All time";
                string updated = board.Data == null ? "" : " · updated " + board.Data.LoadedAt.ToString("t", CultureInfo.CurrentCulture) + " (reads again after you /reload or log out)";
                Look.Draw(g, period + updated, small, new Rectangle(18, 54, Width - 36, 22), Look.Muted, TextFormatFlags.Left);
            }
            if (board.Message != null || st == null) {
                using (var f = new Font("Segoe UI", 11)) TextRenderer.DrawText(g, board.Message ?? "Reading your VoidMark data…", f, new Rectangle(30, 120, Width - 60, 200), Look.Secondary,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            // Summary tiles.
            var tiles = new List<string[]>();
            tiles.Add(new[] { "KILLS", Look.N(ShowWeek ? st.Kills : st.TotalKills) });
            tiles.Add(new[] { "UNIQUE", Look.N(st.Unique) });
            tiles.Add(new[] { "DEATHS", st.DeathsKnown ? Look.N(st.Deaths) : "—" });
            tiles.Add(new[] { "K/D", st.KD });
            tiles.Add(new[] { ShowWeek ? "BEST STREAK" : "STREAK (2 WK)", st.BestStreak > 0 ? Look.N(st.BestStreak) : "—" });
            int tw = (Width - 32 - 4 * 8) / 5;
            using (var label = new Font("Segoe UI", 8, FontStyle.Bold)) using (var value = new Font("Segoe UI", 17, FontStyle.Bold))
                for (int k = 0; k < tiles.Count; k++) {
                    var r = new Rectangle(16 + k * (tw + 8), 82, tw, 62);
                    Look.Box(g, r, Look.Raised, Color.Empty, 7);
                    Look.Draw(g, tiles[k][0], label, new Rectangle(r.X + 10, r.Y + 6, r.Width - 16, 16), Look.Secondary, TextFormatFlags.Left);
                    Look.Draw(g, tiles[k][1], value, new Rectangle(r.X + 8, r.Y + 22, r.Width - 12, 36), k == 3 ? Look.Highlight : Look.Text, TextFormatFlags.Left);
                }

            // Characters.
            var table = new Rectangle(16, 156, Width - 32, 212);
            Look.Box(g, table, Look.Window, Look.Line, 7);
            int[] cx = { table.X + 12, table.X + 250, table.X + 330, table.X + 410, table.X + 590 };
            int[] cw = { 230, 70, 70, 172, table.Right - 12 - (table.X + 590) };
            using (var head = new Font("Segoe UI", 8, FontStyle.Bold)) {
                string[] heads = { "CHARACTER", "KILLS", "UNIQUE", "TOP ZONE", "LAST KILL" };
                for (int k = 0; k < heads.Length; k++)
                    Look.Draw(g, heads[k], head, new Rectangle(cx[k], table.Y + 4, cw[k], 22), Look.Secondary, (k == 1 || k == 2) ? TextFormatFlags.Right : TextFormatFlags.Left);
            }
            int rowsShown = Math.Min(6, st.Characters.Count);
            using (var name = new Font("Segoe UI", 10, FontStyle.Bold)) using (var cell = new Font("Segoe UI", 10)) using (var pen = new Pen(Look.Line)) {
                for (int k = 0; k < rowsShown; k++) {
                    var c = st.Characters[k]; int y = table.Y + 28 + k * 30;
                    g.DrawLine(pen, table.X + 1, y, table.Right - 2, y);
                    Look.Draw(g, (k + 1) + "  " + Look.Name(c.Name), name, new Rectangle(cx[0], y, cw[0], 30), Look.Text, TextFormatFlags.Left);
                    Look.Draw(g, Look.N(c.Kills), name, new Rectangle(cx[1], y, cw[1], 30), Look.Highlight, TextFormatFlags.Right);
                    Look.Draw(g, Look.N(c.Unique), cell, new Rectangle(cx[2], y, cw[2], 30), Look.Text, TextFormatFlags.Right);
                    Look.Draw(g, c.TopZone, cell, new Rectangle(cx[3] + 14, y, cw[3] - 14, 30), Look.Text, TextFormatFlags.Left);
                    Look.Draw(g, Look.Ago(c.LastKill), cell, new Rectangle(cx[4], y, cw[4], 30), Look.Muted, TextFormatFlags.Left);
                }
                using (var f = new Font("Segoe UI", 9)) {
                    if (st.Characters.Count == 0)
                        Look.Draw(g, ShowWeek ? "No kills yet this week." : "No kills recorded yet.", f, new Rectangle(cx[0], table.Y + 40, 400, 30), Look.Muted, TextFormatFlags.Left);
                    else if (st.Characters.Count > rowsShown)
                        Look.Draw(g, "+" + (st.Characters.Count - rowsShown) + " more characters", f, new Rectangle(cx[0], table.Bottom - 24, 300, 20), Look.Muted, TextFormatFlags.Left);
                    if (!ShowWeek && st.LegacyKills > 0)
                        Look.Draw(g, Look.N(st.LegacyKills) + " older kills have no date or character, so they count in the total only.", f,
                            new Rectangle(cx[0], table.Bottom - 24, table.Width - 24, 20), Look.Muted, TextFormatFlags.Right);
                }
            }

            // Highlights.
            var cards = new List<string[]>();
            cards.Add(new[] { ShowWeek ? "LONGEST STREAK" : "LONGEST STREAK (LAST 2 WEEKS)", st.BestStreak > 0 ? st.BestStreak + " kills without dying" : "—" });
            cards.Add(new[] { "FAVORITE TARGET", st.FavoriteTarget != "" ? Look.Name(st.FavoriteTarget) + " · killed " + st.FavoriteTargetKills + " times" : "—" });
            cards.Add(new[] { "BEST DAY", st.BestDay != "" ? st.BestDay + " · " + st.BestDayKills + " kills" : "—" });
            cards.Add(new[] { "HOT ZONE", st.TopZone != "" ? st.TopZone + " · " + st.TopZoneKills + " kills" : "—" });
            int hw = (Width - 32 - 8) / 2;
            using (var label = new Font("Segoe UI", 8, FontStyle.Bold)) using (var value = new Font("Segoe UI", 10, FontStyle.Bold))
                for (int k = 0; k < cards.Count; k++) {
                    var r = new Rectangle(16 + (k % 2) * (hw + 8), 378 + (k / 2) * 58, hw, 50);
                    Look.Box(g, r, Look.Raised, Color.Empty, 7);
                    Look.Draw(g, cards[k][0], label, new Rectangle(r.X + 12, r.Y + 5, r.Width - 20, 18), Look.Secondary, TextFormatFlags.Left);
                    Look.Draw(g, cards[k][1], value, new Rectangle(r.X + 12, r.Y + 22, r.Width - 20, 24), Look.Text, TextFormatFlags.Left);
                }
            using (var f = new Font("Segoe UI", 8.5f)) {
                string note = "Your own VoidMark data, read from WoW on this PC. Nothing is uploaded.";
                if (!st.DeathsKnown) note = "No all-time K/D: deaths are only kept for 2 weeks. Read from this PC, nothing uploaded.";
                Look.Draw(g, note, f, new Rectangle(18, Height - 24, Width - 36, 20), Look.Muted, TextFormatFlags.Left);
            }
        }
    }

    // ---------------------------------------------------------------- controller

    public class Board {
        public static readonly Rectangle CardBounds = new Rectangle(22, 558, 716, 168);
        public static readonly Rectangle PanelBounds = new Rectangle(22, 206, 716, 520);
        public const int Reserve = 176; // height the card takes under the addon list, gap included

        readonly Form form;
        public readonly KillCard Card;
        public readonly BoardPanel Panel;
        readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
        string folder = "";
        DateTime lastStamp = DateTime.MinValue;
        int loading;
        public KillData Data;
        public Stats Week, AllTime;
        public string Message = "Reading your VoidMark data…";
        bool visible;

        public static Board Attach(Form form) { return new Board(form); }

        Board(Form f) {
            form = f;
            Card = new KillCard(this); Card.Bounds = CardBounds; Card.Visible = false;
            Panel = new BoardPanel(this); Panel.Bounds = PanelBounds; Panel.Visible = false;
            form.Controls.Add(Card); form.Controls.Add(Panel);
            Card.BringToFront(); Panel.BringToFront();
            watch.Interval = 15000; watch.Tick += delegate { if (visible) Reload(false); };
            watch.Start();
            form.FormClosed += delegate { watch.Stop(); watch.Dispose(); };
        }

        public bool Visible { get { return visible; } }

        // Shown only for WoW Forever once setup is done.
        public void SetVisible(bool value) {
            visible = value; Card.Visible = value;
            if (!value) Panel.Visible = false;
            if (value) Reload(false);
        }

        public void SetFolder(string addOnsFolder) {
            addOnsFolder = (addOnsFolder ?? "").Trim();
            if (!string.Equals(addOnsFolder, folder, StringComparison.OrdinalIgnoreCase)) {
                folder = addOnsFolder; lastStamp = DateTime.MinValue; Data = null; Week = AllTime = null;
                Message = "Reading your VoidMark data…"; Repaint();
                if (visible) Reload(true);
            }
        }

        public void ShowBoard(bool open) {
            Panel.Visible = open && visible;
            if (Panel.Visible) { Panel.BringToFront(); Panel.Focus(); Reload(true); } else if (Card.Visible) Card.Open.Focus();
        }

        DateTime Stamp() {
            var newest = DateTime.MinValue;
            try { foreach (var f in KillData.Files(folder)) { var t = File.GetLastWriteTimeUtc(f); if (t > newest) newest = t; } } catch { }
            return newest;
        }

        // Re-reads the saved data when WoW has written it since the last read (or always when forced).
        public void Reload(bool force) {
            string path = folder;
            if (path == "" || Interlocked.CompareExchange(ref loading, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate {
                KillData data = null; Stats w = null, a = null; string message = null; DateTime stamp = DateTime.MinValue;
                bool skip = false;
                try {
                    stamp = Stamp();
                    if (!force && stamp == lastStamp && Data != null) skip = true;
                    else if (stamp == DateTime.MinValue) message = "No VoidMark Forever data found for this WoW folder yet. Play with VoidMark Forever turned on, then /reload or log out.";
                    else {
                        data = KillData.Load(path);
                        if (data.Accounts == 0 && data.Error != "") message = "Couldn't read your VoidMark data. If WoW is saving right now, it will try again in a moment.";
                        else if (data.Events.Count == 0 && data.LegacyKills == 0) message = "No kills recorded yet. Kill an enemy player with VoidMark Forever turned on, then /reload.";
                        var now = DateTime.UtcNow;
                        w = Stats.Build(data, true, now); a = Stats.Build(data, false, now);
                        if (data.Error != "") Log("Kill Board: " + data.Error);
                    }
                } catch (Exception ex) {
                    message = "Couldn't read your VoidMark data. Details are in warpath.log."; Log("Kill Board: " + ex);
                }
                try {
                    if (!skip && form.IsHandleCreated && !form.IsDisposed)
                        form.BeginInvoke((MethodInvoker)delegate {
                            if (path != folder) return;
                            lastStamp = stamp; Message = message;
                            if (data != null) { Data = data; Week = w; AllTime = a; }
                            Repaint();
                        });
                    else if (!skip && !form.IsHandleCreated) {
                        lastStamp = stamp; Message = message;
                        if (data != null) { Data = data; Week = w; AllTime = a; }
                    }
                } catch { }
                finally { Interlocked.Exchange(ref loading, 0); }
            });
        }

        void Repaint() { Card.Invalidate(); Panel.Invalidate(); }

        static void Log(string text) {
            try {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoidMarkWarpath");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "warpath.log"), DateTime.Now.ToString("o") + " " + text + Environment.NewLine);
            } catch { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace QuestShade
{
    // Wrist chat: your live chat on a small card just above your left or right wrist, turned to face you. It comes up by itself when
    // you go live. It's on the layer the in-game camera never draws, so it never shows up on stream or in recordings.
    internal static class WristChat
    {
        public static Func<int, Transform> Hand; // 1 = left, 2 = right
        public static Func<int> HiddenLayer;
        public static Func<(bool on, bool live, float seconds)> Stream;

        private const float W = 420f, H = 300f, Pad = 18f, HeadH = 46f, Width = 0.25f; // the card in its own units, and how wide it is in metres
        private static readonly Color Card = new Color(0.045f, 0.05f, 0.07f, 0.9f), Red = new Color(0.93f, 0.16f, 0.24f), Grey = new Color(0.3f, 0.32f, 0.38f);
        private static readonly string[] Names = { "#ff8f8f", "#ffb868", "#f7dc6f", "#8fe388", "#6fdccb", "#7cc4ff", "#a9a4ff", "#e59bff", "#ff9ccf" };

        private struct Line { public string User, Text, Col; public float At; public bool Paid; }
        private static readonly List<Line> _lines = new List<Line>();
        private static GameObject _go; private static RectTransform _rt;
        private static Image _pill; private static Il2CppTMPro.TextMeshProUGUI _pillT, _clock, _site, _text;
        private static string _shown, _shownHead; private static float _next, _lastMsg = -999f; private static bool _failed;
        private static Sprite _round;

        public static void OnLevel() { _go = null; _shown = _shownHead = null; }

        // For the effects that draw over the world: leave the card alone.
        public static (Transform, Rect)? Panel() => _go != null && _go.activeSelf ? (_go.transform, new Rect(-W / 2, -H / 2, W, H)) : ((Transform, Rect)?)null;

        public static void Tick(Config cfg, Camera head, bool on)
        {
            float now = Time.unscaledTime;
            while (ChatReader.Incoming.TryDequeue(out var m)) // always, so old messages don't pile up while it's hidden
            {
                string user = Clean(m.User, 22).TrimStart('@');
                uint h = 17; foreach (char c in user) h = h * 31 + c;
                _lines.Add(new Line { User = user, Text = Clean(m.Text, 140), Col = Names[h % (uint)Names.Length], At = now, Paid = m.Paid });
                if (_lines.Count > 30) _lines.RemoveAt(0);
                _lastMsg = now;
            }
            var st = Stream != null ? Stream() : default;
            // Live, or someone just wrote something (chat also works when you stream from another app).
            if (_failed || !on || head == null || Hand == null || !(st.on || now - _lastMsg < 60f)) { Hide(); return; }
            Transform hand = null;
            try { hand = Hand(cfg.ChatRightWrist ? 2 : 1); } catch { }
            if (hand == null) { Hide(); return; }
            if (_go == null && !Build()) return;
            if (!_go.activeSelf) _go.SetActive(true);

            // Above the wrist, facing your eyes.
            var pos = hand.position + Vector3.up * 0.13f;
            var to = pos - head.transform.position;
            _go.transform.SetPositionAndRotation(pos, to.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(to, Vector3.up) : hand.rotation);

            if (now < _next) return;
            _next = now + 0.25f;
            int l = HiddenLayer != null ? HiddenLayer() : -1;
            if (l >= 0 && _go.layer != l) foreach (var t in _go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = l;
            Header(st);
            string text = Compose(cfg, now);
            if (text != _shown) { _shown = text; Fit(text); }
        }

        private static void Hide() { if (_go != null && _go.activeSelf) _go.SetActive(false); }

        private static void Header((bool on, bool live, float seconds) st)
        {
            int s = (int)st.seconds;
            string clock = !st.live ? "" : s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
            string site = "";
            if (ChatReader.YouTubeStatus != "off") site = "YouTube";
            if (ChatReader.TwitchStatus != "off") site += (site.Length > 0 ? " + " : "") + "Twitch";
            if (ChatReader.TikTokStatus != "off") site += (site.Length > 0 ? " + " : "") + "TikTok";
            string pill = st.live ? "LIVE" : st.on ? "STARTING" : "CHAT";
            string all = pill + clock + site;
            if (all == _shownHead) return;
            _shownHead = all;
            _pill.color = st.live ? Red : Grey; _pillT.text = pill; _clock.text = clock; _site.text = site;
            var r = _pill.rectTransform; float w = st.live ? 66f : st.on ? 108f : 70f;
            r.sizeDelta = new Vector2(w, 28f); r.anchoredPosition = new Vector2(Pad + w / 2f, -HeadH / 2f - 2f);
            _clock.rectTransform.anchoredPosition = new Vector2(Pad + w + 12f + 60f, -HeadH / 2f - 2f);
        }

        private static string Status(string s, string site) =>
            s == "off" ? null : s.StartsWith("connected") ? null : s.StartsWith("not live") || s.StartsWith("looking") ? "Looking for your " + site + " stream..." : s.StartsWith("stream ended") ? "That " + site + " stream ended" : "Connecting to " + site + "...";

        private static string Compose(Config cfg, float now)
        {
            var sb = new StringBuilder();
            if (_lines.Count == 0)
            {
                string yt = ChatReader.YouTubeStatus, tw = ChatReader.TwitchStatus, tt = ChatReader.TikTokStatus;
                sb.Append("<color=#9aa0ad>");
                if (yt == "off" && tw == "off" && tt == "off") sb.Append("No chat set up yet.\nLivestream > Patch here asks for your channel.");
                else sb.Append(Status(yt, "YouTube") ?? Status(tw, "Twitch") ?? Status(tt, "TikTok") ?? "Chat is connected.\nNew messages show up here.");
                return sb.Append("</color>").ToString();
            }
            for (int i = Math.Max(0, _lines.Count - Mathf.Clamp(cfg.ChatLines, 2, 12)); i < _lines.Count; i++)
            {
                var m = _lines[i];
                if (sb.Length > 0) sb.Append('\n');
                float age = now - m.At;
                string a = age > 90f ? "66" : age > 40f ? "A6" : "FF"; // older lines step back
                sb.Append("<color=").Append(m.Paid ? "#ffd34d" : m.Col).Append(a).Append("><b>").Append(m.User).Append("</b></color>  <color=").Append(m.Paid ? "#ffe9a8" : "#eef0f5").Append(a).Append('>').Append(m.Text).Append("</color>");
            }
            return sb.ToString();
        }

        // Newest at the bottom; what doesn't fit drops off the top.
        private static void Fit(string text)
        {
            float w = W - Pad * 2f, h = H - HeadH - Pad * 1.4f;
            for (int i = 0; i < 12; i++)
            {
                int nl = text.IndexOf('\n');
                if (nl < 0 || _text.GetPreferredValues(text, w, 0f).y <= h) break;
                text = text.Substring(nl + 1);
            }
            _text.text = text;
        }

        // No rich-text tags from chat, and keep lines short.
        private static string Clean(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("<", "‹").Replace(">", "›").Replace("\n", " ").Replace("\r", "");
            return s.Length > max ? s.Substring(0, max - 1) + "…" : s;
        }

        private static bool Build()
        {
            try
            {
                _go = new GameObject("QuestShade_WristChat");
                var cv = _go.AddComponent<Canvas>(); cv.renderMode = RenderMode.WorldSpace;
                _rt = _go.GetComponent<RectTransform>(); _rt.sizeDelta = new Vector2(W, H);
                _go.transform.localScale = Vector3.one * (Width / W);
                Box("Card", Card, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, 1f);
                _pill = Box("Pill", Red, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, 1.5f);
                var line = Box("Line", new Color(1f, 1f, 1f, 0.1f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-Pad * 2f, 1.5f), new Vector2(0f, -HeadH), 1f); line.sprite = null;
                _pillT = Text("PillText", _pill.transform, 17f, Color.white, Il2CppTMPro.TextAlignmentOptions.Center);
                Stretch(_pillT.rectTransform, Vector2.zero, Vector2.zero); _pillT.fontStyle = Il2CppTMPro.FontStyles.Bold;
                _clock = Text("Clock", _go.transform, 19f, Color.white, Il2CppTMPro.TextAlignmentOptions.Left);
                Place(_clock.rectTransform, new Vector2(0f, 1f), new Vector2(120f, 28f), Vector2.zero);
                _site = Text("Site", _go.transform, 17f, new Color(0.6f, 0.63f, 0.69f), Il2CppTMPro.TextAlignmentOptions.Right);
                Place(_site.rectTransform, new Vector2(1f, 1f), new Vector2(180f, 28f), new Vector2(-Pad - 90f, -HeadH / 2f - 2f));
                _text = Text("Messages", _go.transform, 20f, Color.white, Il2CppTMPro.TextAlignmentOptions.BottomLeft);
                _text.enableWordWrapping = true; _text.lineSpacing = 4f;
                Stretch(_text.rectTransform, new Vector2(Pad, Pad * 0.7f), new Vector2(-Pad, -HeadH - Pad * 0.5f));
                _shown = _shownHead = null;
                return true;
            }
            catch (Exception e) { Mod.Log.Warning("Wrist chat unavailable: " + e); _failed = true; if (_go != null) UnityEngine.Object.Destroy(_go); _go = null; return false; }
        }

        private static Image Box(string name, Color c, Vector2 aMin, Vector2 aMax, Vector2 size, Vector2 pos, float perUnit)
        {
            var go = new GameObject(name); go.transform.SetParent(_go.transform, false);
            var img = go.AddComponent<Image>(); img.sprite = Round(); img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = perUnit; img.color = c; img.raycastTarget = false;
            var r = img.rectTransform; r.anchorMin = aMin; r.anchorMax = aMax; r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = size; r.anchoredPosition = pos;
            return img;
        }

        private static Il2CppTMPro.TextMeshProUGUI Text(string name, Transform parent, float size, Color c, Il2CppTMPro.TextAlignmentOptions align)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var t = go.AddComponent<Il2CppTMPro.TextMeshProUGUI>();
            t.fontSize = size; t.color = c; t.alignment = align; t.richText = true; t.enableWordWrapping = false; t.raycastTarget = false; t.text = "";
            return t;
        }

        private static void Place(RectTransform r, Vector2 anchor, Vector2 size, Vector2 pos) { r.anchorMin = r.anchorMax = anchor; r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = size; r.anchoredPosition = pos; }
        private static void Stretch(RectTransform r, Vector2 min, Vector2 max) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = min; r.offsetMax = max; }

        // A white rounded square with soft edges; its corners stay the same size however far it's stretched.
        internal static Sprite Round()
        {
            if (_round != null) return _round;
            const int n = 64; const float rad = 20f;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "QuestShade_Round", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Max(rad - (x + 0.5f), x + 0.5f - (n - rad), 0f), dy = Mathf.Max(rad - (y + 0.5f), y + 0.5f - (n - rad), 0f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(rad - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f) * 255f));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            _round = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(24, 24, 24, 24));
            _round.hideFlags = HideFlags.HideAndDontSave;
            return _round;
        }
    }
}

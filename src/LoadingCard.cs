using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;
using Il2CppTMPro;
using Il2CppSLZ.Marrow.SceneStreaming;

namespace QuestShade
{
    // Between levels: a card with the QuestShade logo and the name of the map you're going to. One floats in front of you, and while you're
    // live a second one fills the stream's picture, so viewers see where you're going instead of a frozen frame.
    // The card only moves when you turn away from it, it never sticks to your head.
    internal static class LoadingCard
    {
        private const float W = 900f, H = 420f;
        private sealed class Card { public GameObject Go; public TextMeshProUGUI Map, Dots; public CanvasGroup Fade; public string Shown; public int DotsIdx = -1, Layer = -1; }
        private static readonly string[] DotStr = { "Loading.", "Loading..", "Loading..." };
        private static Card _eye, _lens;
        private static Texture2D _icon;
        private static bool _failed, _loading, _moving; private static float _since, _nextLook, _alpha, _failCount;
        private static string _map = "";
        private static float _yaw; private static Vector3 _at;

        public static bool Loading => _loading;

        // The game's own loading room (not the level itself).
        public static bool InLoadingRoom(string scene)
        {
            if (!string.IsNullOrEmpty(scene) && scene.IndexOf("loading", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            try { return UnityEngine.Object.FindObjectOfType<Il2CppSLZ.Bonelab.LoadingScene>() != null; } catch { return false; }
        }

        private static void Look(float now)
        {
            if (now < _nextLook) return;
            _nextLook = now + 0.1f;
            bool was = _loading;
            try
            {
                var s = SceneStreamer.Session;
                _loading = s != null && s.Status == StreamStatus.LOADING;
                if (_loading)
                {
                    var level = s.Level;
                    string t = level != null ? level.Title : null;
                    t = Regex.Replace(t ?? "", "<[^>]*>", "").Replace('<', ' ').Replace('>', ' ').Trim();
                    if (t.Length > 48) t = t.Substring(0, 47) + "…";
                    if (t != _map && (t.Length > 0 || !was)) { _map = t; if (t.Length > 0) Mod.Log.Msg("Loading screen: " + t); }
                }
            }
            catch (Exception e) { _loading = false; if (++_failCount > 20) { _failed = true; Mod.Log.Warning("Loading screen: can't read the level (" + e.Message + ")"); } }
            if (_loading && !was) { _since = now; _moving = false; _at = default; }
        }

        public static void Tick(Config cfg, Camera head, Camera lens, bool live, int hiddenLayer, int lensLayer)
        {
            if (_failed) return;
            float now = Time.unscaledTime;
            Look(now);
            bool show = cfg.LoadingScreen && _loading && now - _since < 180f;
            if (!show && _alpha <= 0f)
            {
                if (_eye != null && _eye.Go != null && _eye.Go.activeSelf) _eye.Go.SetActive(false);
                if (_lens != null && _lens.Go != null && _lens.Go.activeSelf) _lens.Go.SetActive(false);
                return;
            }
            _alpha = Mathf.MoveTowards(_alpha, show ? 1f : 0f, Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 4f);
            if (!show && _alpha <= 0f)
            {
                if (_eye != null && _eye.Go != null) _eye.Go.SetActive(false);
                if (_lens != null && _lens.Go != null) _lens.Go.SetActive(false);
                return;
            }
            try
            {
                if (head != null)
                {
                    if (_eye == null && show) { _eye = Build(false); _at = default; }
                    if (_eye != null)
                    {
                        if (_eye.Go == null) { _eye = show ? Build(false) : null; _at = default; }
                        if (_eye != null)
                        {
                            if (!_eye.Go.activeSelf) { _eye.Go.SetActive(true); _at = default; }
                            // Hidden from the stream's lens where possible; the loading room's camera may not draw that layer, then the normal menu one.
                            int mask = head.cullingMask, l = hiddenLayer >= 0 && (mask & 1 << hiddenLayer) != 0 ? hiddenLayer : (mask & 1 << 5) != 0 ? 5 : 0;
                            Layer(_eye, l); Place(_eye, head.transform); Fill(_eye, now);
                        }
                    }
                }
                if (live && lens != null && lensLayer >= 0)
                {
                    if (_lens == null && show) _lens = Build(true);
                    if (_lens != null)
                    {
                        if (_lens.Go == null) _lens = show ? Build(true) : null;
                        if (_lens != null) { if (!_lens.Go.activeSelf) _lens.Go.SetActive(true); Layer(_lens, lensLayer); PlaceLens(_lens, lens); Fill(_lens, now); }
                    }
                }
                else if (_lens != null && _lens.Go != null && _lens.Go.activeSelf) _lens.Go.SetActive(false);
            }
            catch (Exception e) { _failed = true; Mod.Log.Warning("Loading screen unavailable: " + e); Drop(ref _eye); Drop(ref _lens); }
        }

        private static void Fill(Card c, float now)
        {
            c.Fade.alpha = c == _lens ? 1f : _alpha;
            if (c.Shown != _map) { c.Shown = _map; c.Map.text = _map.Length > 0 ? _map : "the next level"; }
            int di = (int)(now * 2f) % 3;
            if (c.DotsIdx != di) { c.DotsIdx = di; c.Dots.text = DotStr[di]; }
        }

        private static void Place(Card c, Transform head)
        {
            float yaw = head.eulerAngles.y;
            bool fresh = _at == default;
            // A level change can move you: the card comes along at once. Turning your head only brings it round when you look well away.
            if (fresh || (head.position - _at).sqrMagnitude > 1f) { _yaw = yaw; _moving = false; _at = head.position; }
            float off = Mathf.DeltaAngle(_yaw, yaw);
            if (Mathf.Abs(off) > 40f) _moving = true; else if (Mathf.Abs(off) < 3f) _moving = false;
            if (_moving) _yaw += off * (1f - Mathf.Exp(-4f * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
            var rot = Quaternion.Euler(0f, _yaw, 0f);
            c.Go.transform.SetPositionAndRotation(_at + rot * new Vector3(0f, -0.05f, 1.4f), rot);
            c.Go.transform.localScale = Vector3.one * (1.15f / W);
        }

        // Fills the lens, upright even when a vertical stream holds it sideways.
        private static void PlaceLens(Card c, Camera lens)
        {
            var t = lens.transform; float dist = Mathf.Max(0.5f, lens.nearClipPlane * 2f);
            Vector3 up = t.up; foreach (var v in new[] { -t.up, t.right, -t.right }) if (v.y > up.y + 0.05f) up = v;
            bool side = Mathf.Abs(Vector3.Dot(up, t.up)) < 0.5f;
            float high = 2f * dist * Mathf.Tan(lens.fieldOfView * 0.5f * Mathf.Deg2Rad), wide = high * lens.aspect;
            if (side) { float k = high; high = wide; wide = k; }
            c.Go.transform.SetPositionAndRotation(t.position + t.forward * dist, Quaternion.LookRotation(t.forward, up));
            c.Go.transform.localScale = Vector3.one * Mathf.Min(wide * 0.85f / W, high * 0.8f / H);
        }

        private static void Layer(Card c, int l) { if (c.Layer != l) { c.Layer = l; foreach (var t in c.Go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = l; } }
        private static void Drop(ref Card c) { if (c != null && c.Go != null) UnityEngine.Object.Destroy(c.Go); c = null; }

        private static Texture2D Icon()
        {
            if (_icon != null) return _icon;
            using var s = typeof(LoadingCard).Assembly.GetManifestResourceStream("QuestShade.Assets.icon.png");
            using var m = new MemoryStream(); s.CopyTo(m);
            _icon = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "QuestShade_Icon", hideFlags = HideFlags.HideAndDontSave };
            ImageConversion.LoadImage(_icon, m.ToArray(), false); _icon.wrapMode = TextureWrapMode.Clamp;
            return _icon;
        }

        private static Card Build(bool fill)
        {
            var c = new Card { Go = new GameObject(fill ? "QuestShade_LoadingStream" : "QuestShade_Loading") };
            UnityEngine.Object.DontDestroyOnLoad(c.Go); // it has to live through the level change
            var cv = c.Go.AddComponent<Canvas>(); cv.renderMode = RenderMode.WorldSpace; cv.sortingOrder = 300;
            c.Go.GetComponent<RectTransform>().sizeDelta = new Vector2(W, H);
            c.Fade = c.Go.AddComponent<CanvasGroup>(); c.Fade.alpha = 0f; c.Fade.blocksRaycasts = false;
            var back = New("Back", c.Go.transform, Vector2.zero, fill ? new Vector2(W * 8f, H * 12f) : new Vector2(W, H)).AddComponent<Image>();
            back.color = new Color(0.035f, 0.04f, 0.06f, fill ? 1f : 0.96f); back.raycastTarget = false;
            if (!fill) { back.sprite = WristChat.Round(); back.type = Image.Type.Sliced; back.pixelsPerUnitMultiplier = 0.6f; }
            var icon = New("Logo", c.Go.transform, new Vector2(-215f, 95f), new Vector2(130f, 130f)).AddComponent<RawImage>(); icon.texture = Icon(); icon.raycastTarget = false;
            Text(c.Go.transform, "Name", new Vector2(80f, 95f), new Vector2(440f, 130f), 76f, Color.white, TextAlignmentOptions.Left, true).text = "QuestShade";
            c.Dots = Text(c.Go.transform, "Loading", new Vector2(0f, -35f), new Vector2(W - 80f, 50f), 32f, new Color(0.62f, 0.66f, 0.74f), TextAlignmentOptions.Center, false);
            c.Map = Text(c.Go.transform, "Map", new Vector2(0f, -110f), new Vector2(W - 80f, 100f), 62f, Color.white, TextAlignmentOptions.Center, true);
            c.Map.enableAutoSizing = true; c.Map.fontSizeMin = 26f; c.Map.fontSizeMax = 62f;
            return c;
        }

        private static GameObject New(string name, Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var r = go.AddComponent<RectTransform>(); r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = size; r.anchoredPosition = pos;
            return go;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, Vector2 pos, Vector2 size, float pt, Color col, TextAlignmentOptions align, bool bold)
        {
            var t = New(name, parent, pos, size).AddComponent<TextMeshProUGUI>();
            t.fontSize = pt; t.color = col; t.alignment = align; t.enableWordWrapping = false; t.raycastTarget = false; if (bold) t.fontStyle = FontStyles.Bold; t.text = "";
            return t;
        }
    }
}

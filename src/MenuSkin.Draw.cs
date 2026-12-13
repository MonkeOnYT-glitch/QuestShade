using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QuestShade
{
    // The look of one menu row. Only adds its own objects next to BoneLib's, never changes BoneLib's, so switching it off leaves nothing behind.
    // (Plain Unity code on purpose: the same file runs in the editor project that renders a picture of the menu.)
    internal sealed class RowSkin
    {
        public enum Kind { Button, Link, Toggle, Slider, Choice, Text }
        private static readonly Color Card = new Color(0.1f, 0.14f, 0.2f, 0.85f), Track = new Color(1f, 1f, 1f, 0.14f);
        public static readonly Color Accent = new Color(0.33f, 0.78f, 1f), On = new Color(0.16f, 0.72f, 0.42f), Off = new Color(0.32f, 0.35f, 0.4f);

        public readonly GameObject Row; public readonly Kind Type;
        private readonly List<GameObject> _mine = new List<GameObject>();
        private Image _card, _bar, _state, _fill;
        private Color _shownColor = new Color(-1, 0, 0); private int _shownOn = -1; private float _shownAt = -1f; private bool _visible = true;

        public RowSkin(GameObject row, Kind type)
        {
            Row = row; Type = type;
            var t = row.transform;
            var src = t.Find("Button/Highlight") ?? t.Find("Increment/Highlight") ?? t.Find("ShowKeyboard/Highlight");
            if (src == null) return;
            bool button = type == Kind.Button || type == Kind.Link;
            if (button)
            {
                var b = t.Find("Button");
                _card = Panel(src, b, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                _bar = Panel(src, b, new Vector2(0f, 0.18f), new Vector2(0f, 0.82f), new Vector2(0.7f, 0f), new Vector2(1.25f, 0f), 1);
                return;
            }
            // Name on the left, control on the right: one card behind both.
            _card = Panel(src, t, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(54.5f, -0.5f), new Vector2(-6.4f, 0f));
            if (type == Kind.Toggle) _state = Panel(src, t.Find("Button"), Vector2.zero, Vector2.one, new Vector2(-0.6f, -0.6f), Vector2.zero);
            if (type == Kind.Slider)
            {
                var track = Panel(src, t, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(14.6f, 0.75f), new Vector2(4.8f, 0.75f), 1);
                track.color = Track;
                _fill = Panel(src, track.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                _fill.color = Accent;
            }
        }

        private Image Panel(Transform src, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 size, Vector2 pos, int index = 0)
        {
            var go = Object.Instantiate(src.gameObject, parent);
            go.name = "QS_Skin"; go.SetActive(true);
            var r = go.GetComponent<RectTransform>();
            r.anchorMin = aMin; r.anchorMax = aMax; r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = size; r.anchoredPosition = pos;
            r.localScale = Vector3.one; r.localRotation = Quaternion.identity;
            go.transform.SetSiblingIndex(index);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            // The copied graphic was faded out by its button.
            go.GetComponent<CanvasRenderer>().SetColor(Color.white);
            _mine.Add(go);
            return img;
        }

        public void Show(bool on)
        {
            if (on == _visible) return;
            _visible = on;
            foreach (var g in _mine) if (g != null) g.SetActive(on);
        }

        public void Set(Color c, bool state, float at)
        {
            if (_card != null && c != _shownColor)
            {
                _shownColor = c;
                bool button = Type == Kind.Button || Type == Kind.Link;
                _card.color = button ? new Color(Mathf.Lerp(Card.r, c.r, 0.13f), Mathf.Lerp(Card.g, c.g, 0.13f), Mathf.Lerp(Card.b, c.b, 0.13f), 0.88f) : Card;
                if (_bar != null) _bar.color = Type == Kind.Link && c == Color.white ? Accent : c;
            }
            if (_state != null && _shownOn != (state ? 1 : 0)) { _shownOn = state ? 1 : 0; _state.color = state ? On : Off; }
            if (_fill != null && Mathf.Abs(at - _shownAt) > 0.0005f)
            {
                _shownAt = at;
                var r = _fill.rectTransform; r.anchorMax = new Vector2(Mathf.Clamp(at, 0.02f, 1f), 1f); r.sizeDelta = Vector2.zero; r.anchoredPosition = Vector2.zero;
            }
        }
    }
}

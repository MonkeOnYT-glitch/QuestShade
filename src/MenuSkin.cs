using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using BoneLib.BoneMenu.UI;
using UnityEngine;

namespace QuestShade
{
    // Nicer rows on QuestShade's own BoneMenu pages (and those of QS Extras): cards, green / grey switches and bars that show where a slider is.
    // Listens to BoneLib's own page events and paints after it has drawn (no code patching: patching managed code is risky on Quest).
    // Other mods' pages keep the normal look.
    internal static class MenuSkin
    {
        private static readonly Dictionary<int, RowSkin> _rows = new Dictionary<int, RowSkin>();
        private static readonly List<(RowSkin skin, Element e)> _live = new List<(RowSkin, Element)>();
        private static Page _root; private static Config _cfg; private static float _next; private static bool _broken, _dirty;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Install(Page root, Config cfg)
        {
            _root = root; _cfg = cfg;
            try
            {
                Menu.OnPageOpened += _ => _dirty = true;
                Menu.OnPageUpdated += _ => _dirty = true;
                Mod.Log.Msg("Menu skin ready");
            }
            catch (Exception e) { _broken = true; Mod.Log.Warning("Menu skin off, normal BoneMenu look instead: " + e.Message); }
        }

        public static void OnLevel() { _rows.Clear(); _live.Clear(); }

        private static bool Ours(Page p)
        {
            for (int i = 0; p != null && i < 12; i++) { if (ReferenceEquals(p, _root) || (ExtrasLink.MenuRoot != null && ReferenceEquals(p, ExtrasLink.MenuRoot))) return true; p = p.Parent; }
            return false;
        }

        private static void Drawn(Page page)
        {
            if (_broken) return;
            try
            {
                _live.Clear();
                // Rows are shared between all mods' pages: take our paint off first.
                List<int> dead = null;
                foreach (var kv in _rows) if (kv.Value.Row == null) (dead ??= new List<int>()).Add(kv.Key); else kv.Value.Show(false);
                if (dead != null) foreach (var k in dead) _rows.Remove(k);
                if (!Mod.BetaOn || !_cfg.MenuSkin || !Ours(page)) return;
                var view = GUIMenu.Instance?.ActiveView;
                if (view == null) return;
                for (int i = 0; i < view.childCount; i++)
                {
                    var go = view.GetChild(i).gameObject;
                    if (!go.activeSelf || !Find(go, out var e, out var kind)) continue;
                    if (kind == RowSkin.Kind.Button && (e.Properties & ElementProperties.NoBorder) != 0) continue; // plain text, not a button
                    int id = go.GetInstanceID();
                    if (!_rows.TryGetValue(id, out var s)) _rows[id] = s = new RowSkin(go, kind);
                    s.Show(true);
                    _live.Add((s, e));
                }
                if (!_said && _live.Count > 0) { _said = true; Mod.Log.Msg($"Menu skin: painted {_live.Count} rows, {_live.FindAll(x => x.skin.Type == RowSkin.Kind.Slider).Count} of them sliders"); }
                Sync();
            }
            catch (Exception e) { Break(e); }
        }
        private static bool _said;

        private static bool Find(GameObject go, out Element e, out RowSkin.Kind kind)
        {
            e = null; kind = RowSkin.Kind.Button;
            var fn = go.GetComponent<GUIFunctionElement>(); if (fn != null) { e = fn.BackingElement; return e != null; }
            var b = go.GetComponent<GUIBoolElement>(); if (b != null) { e = b.BackingElement; kind = RowSkin.Kind.Toggle; return e != null; }
            var f = go.GetComponent<GUIFloatElement>(); if (f != null) { e = f.BackingElement; kind = RowSkin.Kind.Slider; return e != null; }
            var n = go.GetComponent<GUIIntElement>(); if (n != null) { e = n.BackingElement; kind = RowSkin.Kind.Slider; return e != null; }
            var en = go.GetComponent<GUIEnumElement>(); if (en != null) { e = en.BackingElement; kind = RowSkin.Kind.Choice; return e != null; }
            var st = go.GetComponent<GUIStringElement>(); if (st != null) { e = st.BackingElement; kind = RowSkin.Kind.Text; return e != null; }
            return false;
        }

        // Keeps switches and bars in step with what you press.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Tick()
        {
            if (_broken) return;
            if (_dirty) { _dirty = false; Drawn(Menu.CurrentPage); }
            if (_live.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.08f;
            try { if (GUIMenu.Instance == null || !GUIMenu.Instance.gameObject.activeInHierarchy) return; Sync(); }
            catch (Exception e) { Break(e); }
        }

        private static void Sync()
        {
            foreach (var (s, e) in _live)
            {
                if (s.Row == null) continue;
                bool on = e is BoolElement b && b.Value;
                float at = e is FloatElement f ? Mathf.InverseLerp(f.MinValue, f.MaxValue, f.Value) : e is IntElement n ? Mathf.InverseLerp(n.MinValue, n.MaxValue, n.Value) : 0f;
                s.Set(e.ElementColor, on, at);
            }
        }

        private static void Break(Exception e)
        {
            _broken = true; _live.Clear();
            foreach (var r in _rows.Values) { try { r.Show(false); } catch { } }
            Mod.Log.Warning("Menu skin stopped, normal BoneMenu look from here: " + e);
        }
    }
}

using BoneLib.BoneMenu;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using System;
using System.Collections.Generic;
using Timeline.Logging;
using UnityEngine;

namespace Timeline.Menu
{
    // The pictures of the menu, drawn by tools\menuart. Without one the menu shows its normal text instead.
    public static class MenuArt
    {
        static readonly Dictionary<string, Texture2D> loaded = new Dictionary<string, Texture2D>();

        public static readonly Color Text = new Color(0.9f, 1f, 0.93f);
        public static readonly Color Accent = new Color(0.36f, 0.95f, 0.52f);
        public static readonly Color Bright = new Color(0.16f, 1f, 0.42f);
        public static readonly Color Quiet = new Color(0.5f, 0.68f, 0.56f);

        public static Texture2D Get(string name) {
            if (loaded.TryGetValue(name, out var known)) {
                return known;
            }

            Texture2D texture = null;

            try {
                byte[] bytes = EmbeddedResourceHelper.GetResourceBytes("menu." + name + ".png");

                if (bytes != null) {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    texture.hideFlags = HideFlags.HideAndDontSave;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Trilinear;

                    if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes), true)) {
                        texture = null;
                    }
                }
            }
            catch (Exception ex) {
                TimelineLogger.Error($"Menu picture {name}: {ex.Message}");
                texture = null;
            }

            loaded[name] = texture;
            return texture;
        }

        public static void Style(Page page, string header) {
            Texture2D background = Get("background");
            if (background != null) {
                page.Background = background;
                page.BackgroundOpacity = 1f;
            }

            Texture2D logo = Get("header_" + header);
            if (logo != null) {
                page.Logo = logo;
            }

            // Elements are drawn 8 times bigger than the list thinks they are, so this has to be more than their height of 55.
            page.ElementSpacing = 60f;
        }

        public static void Style(FunctionElement element, string picture) {
            Texture2D texture = Get("button_" + picture);
            if (texture != null) {
                element.Logo = texture;
                element.SetProperty(ElementProperties.NoBorder);
            }
        }
    }
}

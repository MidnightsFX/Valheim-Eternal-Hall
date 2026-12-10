using Jotunn.Managers;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    // A filterable "pick one of these" overlay, which the Rune of Returning uses to choose where it goes.
    //
    // Not a Unity Dropdown: a dropdown builds its option list as a child of its own root, so inside a scroll
    // view the viewport's Mask clips the list and the popup is invisible. This parents to CustomGUIFront,
    // above everything and clipped by nothing.
    //
    // Rects use a top-left origin: anchorMin = anchorMax = pivot = (0,1) and anchoredPosition = (x, -y).
    internal static class ConfigUIPicker {
        private const float PanelW = 420f;
        private const float PanelH = 520f;
        private const float RowH = 30f;
        private const int MaxRows = 400;

        private static GameObject overlay;

        internal static bool IsOpen {
            get { return overlay != null; }
        }

        // A group of options under a heading of its own, kept in the order given.
        internal sealed class Section {
            internal readonly string Header;
            internal readonly List<string> Options;

            internal Section(string header, List<string> options) {
                Header = header;
                Options = options ?? new List<string>();
            }
        }

        // The options in sections, each under its heading. A heading shows while any of its options do.
        internal static void ShowPicker(string title, IList<Section> sections, Action<string> onPick) {
            List<Section> kept = new List<Section>();
            if (sections != null) {
                foreach (Section section in sections) {
                    List<string> options = section.Options.FindAll(o => string.IsNullOrEmpty(o) == false);
                    if (options.Count > 0) { kept.Add(new Section(section.Header, options)); }
                }
            }
            Show(title, kept, onPick);
        }

        private static void Show(string title, List<Section> sections, Action<string> onPick) {
            Close();
            if (GUIManager.Instance == null || GUIManager.CustomGUIFront == null) { return; }

            int total = 0;
            foreach (Section section in sections) { total += section.Options.Count; }

            // A full-screen catcher behind the panel: a click outside dismisses the picker, and clicks cannot
            // fall through to the game beneath.
            overlay = NewUI("ConfigUIPickerOverlay", GUIManager.CustomGUIFront.transform, typeof(Image));
            RectTransform overlayRT = (RectTransform)overlay.transform;
            overlayRT.anchorMin = Vector2.zero;
            overlayRT.anchorMax = Vector2.one;
            overlayRT.offsetMin = Vector2.zero;
            overlayRT.offsetMax = Vector2.zero;
            overlay.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
            Button catcherButton = overlay.AddComponent<Button>();
            catcherButton.transition = Selectable.Transition.None;
            catcherButton.onClick.AddListener(Close);
            overlay.AddComponent<InputGuard>().Hold();

            GameObject panel = GUIManager.Instance.CreateWoodpanel(
                parent: overlay.transform,
                anchorMin: new Vector2(0.5f, 0.5f), anchorMax: new Vector2(0.5f, 0.5f),
                position: new Vector2(0f, 0f), width: PanelW, height: PanelH, draggable: true);

            AddText(panel.transform, 0f, 14f, PanelW, 30f, title, 18, TextAnchor.MiddleCenter,
                GUIManager.Instance.ValheimYellow);

            InputField filter = AddTextField(panel.transform, 16f, 52f, PanelW - 100f, L("$menu_filter", "Filter") + "...");
            AddButton(panel.transform, PanelW - 76f, 52f, 60f, L("$menu_close", "Close"), Close, 28f);

            Transform content = CreateScroll(panel.transform, 16f, 92f, PanelW - 32f, PanelH - 116f, out float contentW);
            if (content == null) { return; }

            Action<string> rebuild = needle => {
                foreach (Transform child in content) { UnityEngine.Object.Destroy(child.gameObject); }

                int shown = 0;
                foreach (Section section in sections) {
                    bool headed = string.IsNullOrEmpty(section.Header);
                    foreach (string option in section.Options) {
                        if (string.IsNullOrEmpty(needle) == false
                            && option.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0) { continue; }
                        if (shown >= MaxRows) { break; }
                        shown++;

                        if (headed == false) {
                            headed = true;
                            GameObject header = NewLayoutRow(content, contentW, RowH);
                            AddText(header.transform, 4f, 0f, contentW, RowH, section.Header, 15,
                                TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
                        }
                        string picked = option;
                        GameObject row = NewLayoutRow(content, contentW, RowH);
                        AddButton(row.transform, 0f, 0f, contentW, picked, () => {
                            Close();
                            onPick?.Invoke(picked);
                        }, RowH - 2f);
                    }
                }

                if (shown == 0) {
                    GameObject row = NewLayoutRow(content, contentW, RowH);
                    AddText(row.transform, 4f, 0f, contentW, RowH, L("$eh_picker_no_matches"), 14, TextAnchor.MiddleLeft);
                } else if (shown >= MaxRows) {
                    GameObject row = NewLayoutRow(content, contentW, RowH);
                    AddText(row.transform, 4f, 0f, contentW, RowH,
                        Localization.instance.Localize("$eh_picker_more_matches", (total - shown).ToString()), 13, TextAnchor.MiddleLeft);
                }
            };

            filter.onValueChanged.AddListener(needle => rebuild(needle));
            rebuild("");
        }

        internal static void Close() {
            if (overlay == null) { return; }
            UnityEngine.Object.Destroy(overlay);
            overlay = null;
        }

        // An InputField leaks keystrokes into the game, so the picker blocks input while it is open. The block is
        // counted, because Show destroys the previous overlay (at the end of the frame) after the new one holds
        // its block, and is released from OnDestroy so an exception or a scene change cannot leave the player
        // stuck.
        private static int inputBlockDepth;

        private class InputGuard : MonoBehaviour {
            private bool held;

            internal void Hold() {
                // In the main menu there is no player to block, and BlockInput there fights the menu's own handling.
                if (held || Player.m_localPlayer == null) { return; }
                held = true;
                if (++inputBlockDepth == 1) { GUIManager.BlockInput(true); }
            }

            public void OnDestroy() {
                if (held == false) { return; }
                held = false;
                if (--inputBlockDepth == 0) { GUIManager.BlockInput(false); }
            }
        }

        private static GameObject NewUI(string name, Transform parent, params Type[] components) {
            GameObject go = new GameObject(name, components) { layer = GUIManager.UILayer };
            if (go.GetComponent<RectTransform>() == null) { go.AddComponent<RectTransform>(); }
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void PlaceTopLeft(RectTransform rt, float x, float y) {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        // Jotunn's scroll content carries a VerticalLayoutGroup, which overwrites anchoredPosition, so a row in
        // it sizes itself through a LayoutElement.
        private static GameObject NewLayoutRow(Transform content, float width, float height) {
            GameObject row = NewUI("LayoutRow", content, typeof(RectTransform), typeof(LayoutElement));
            RectTransform rt = (RectTransform)row.transform;
            PlaceTopLeft(rt, 0f, 0f);
            rt.sizeDelta = new Vector2(width, height);
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            le.minWidth = width;
            le.preferredWidth = width;
            return row;
        }

        // Jotunn's scroll view hides its content behind a fixed child path, and the usable width is the
        // requested width minus the scrollbar and its border (handleSize 8 + 2 * border 4).
        private static Transform CreateScroll(Transform parent, float x, float y, float w, float h, out float contentWidth) {
            GameObject holder = NewUI("ScrollHolder", parent, typeof(RectTransform));
            RectTransform rt = (RectTransform)holder.transform;
            PlaceTopLeft(rt, x, y);
            rt.sizeDelta = new Vector2(w, h);
            GameObject canvas = GUIManager.Instance.CreateScrollView(
                holder.transform, false, true, 8f, 4f,
                GUIManager.Instance.ValheimScrollbarHandleColorBlock, new Color(0f, 0f, 0f, 0.5f), w, h);
            contentWidth = w - 16f;
            ScrollRect rect = canvas.GetComponentInChildren<ScrollRect>();
            if (rect != null) { rect.scrollSensitivity = 200f; }
            return canvas.transform.Find("Scroll View/Viewport/Content");
        }

        private static string L(string text) {
            if (string.IsNullOrEmpty(text)) { return ""; }
            return Localization.instance != null ? Localization.instance.Localize(text) : text;
        }

        // A vanilla token, with the English to show should a game update drop it.
        private static string L(string token, string english) {
            string text = L(token);
            // Valheim answers an unknown token with "[token]"; before Localization exists it is the token itself.
            if (text.Length == 0 || text == token || text == "[" + token.TrimStart('$') + "]") { return english; }
            return text;
        }

        private static void AddText(Transform parent, float x, float y, float w, float h, string text,
            int fontSize, TextAnchor anchor, Color? color = null) {
            GameObject go = GUIManager.Instance.CreateText(
                text: L(text), parent: parent,
                anchorMin: new Vector2(0f, 1f), anchorMax: new Vector2(0f, 1f),
                position: new Vector2(x, -y),
                font: GUIManager.Instance.AveriaSerifBold, fontSize: fontSize,
                color: color ?? GUIManager.Instance.ValheimBeige,
                outline: true, outlineColor: Color.black,
                width: w, height: h, addContentSizeFitter: false);
            PlaceTopLeft((RectTransform)go.transform, x, y);

            Text component = go.GetComponent<Text>();
            component.alignment = anchor;
            component.horizontalOverflow = HorizontalWrapMode.Wrap;
            component.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private static void AddButton(Transform parent, float x, float y, float w, string text, UnityAction onClick, float h) {
            GameObject go = GUIManager.Instance.CreateButton(L(text), parent,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), w, h);
            // Jotunn gives a button a select sound as well as its click, so one mouse press played both. Valheim's
            // own buttons have only the click.
            ButtonSfx sounds = go.GetComponent<ButtonSfx>();
            if (sounds != null) { sounds.m_selectSfxPrefab = null; }
            PlaceTopLeft((RectTransform)go.transform, x, y);
            go.GetComponent<Button>().onClick.AddListener(onClick);
        }

        private static InputField AddTextField(Transform parent, float x, float y, float w, string placeholder) {
            GameObject go = GUIManager.Instance.CreateInputField(
                parent: parent,
                anchorMin: new Vector2(0f, 1f), anchorMax: new Vector2(0f, 1f),
                position: new Vector2(x, -y),
                contentType: InputField.ContentType.Standard, placeholderText: placeholder, fontSize: 15,
                width: w, height: 28f);
            PlaceTopLeft((RectTransform)go.transform, x, y);
            return go.GetComponent<InputField>();
        }
    }
}

using UnityEngine;

namespace EternalHall.modules.Anchors {
    // An anchor stone in the main world. Using it attunes the player to it, which the server decides
    // (AnchorRegistry); from then on the stone glows for them, and their Rune of Returning can bring them here.
    public class Anchor : MonoBehaviour, Hoverable, Interactable {
        internal static readonly int KeyAnchorKey = "EH_AnchorKey".GetStableHashCode();

        // Its light and glow: a faint glimmer for a player who has not attuned to it, bright for one who has.
        private const float DimIntensity = 0.5f;
        private const float DimRange = 3f;
        private const float DimGlow = 0.12f;
        private const float LitIntensity = 2.5f;
        private const float LitRange = 9f;
        private const float LitGlow = 0.75f;
        private static readonly int TintColor = Shader.PropertyToID("_TintColor");

        private ZNetView m_nview;
        private Light m_light;
        private Renderer m_glow;
        private MaterialPropertyBlock m_block;
        private string m_key;
        private string m_name;
        private int m_seenVersion = -1;
        private bool m_seenEnabled;
        private float m_lastRequest = -10f;

        // The stone's key, as saved in its ZDO by whoever placed it, so every machine reads the same one.
        internal static string KeyOf(ZDO zdo) {
            string key = zdo.GetString(KeyAnchorKey);
            return string.IsNullOrEmpty(key) ? AnchorNames.KeyFor(zdo.GetPosition()) : key;
        }

        public void Awake() {
            m_nview = GetComponent<ZNetView>();
            m_light = GetComponentInChildren<Light>(true);
            Transform quad = transform.Find("AnchorGlow/AnchorGlowQuad");
            m_glow = quad != null ? quad.GetComponent<Renderer>() : null;
            if (m_nview != null && m_nview.IsValid()) {
                ZDO zdo = m_nview.GetZDO();
                if (m_nview.IsOwner() && string.IsNullOrEmpty(zdo.GetString(KeyAnchorKey))) {
                    zdo.Set(KeyAnchorKey, AnchorNames.KeyFor(transform.position));
                }
            }
            Refresh();
        }

        public void Update() {
            if (m_seenVersion != AnchorClient.Version || m_seenEnabled != ValConfig.AnchorsEnabled.Value) { Refresh(); }
        }

        private string Key {
            get {
                if (m_key == null) {
                    m_key = m_nview != null && m_nview.IsValid() ? KeyOf(m_nview.GetZDO()) : AnchorNames.KeyFor(transform.position);
                }
                return m_key;
            }
        }

        private string Name => m_name ??= AnchorNames.Name(Key, transform.position);

        private bool Attuned => ValConfig.AnchorsEnabled.Value && AnchorClient.IsAttuned(Key);

        private void Refresh() {
            m_seenVersion = AnchorClient.Version;
            m_seenEnabled = ValConfig.AnchorsEnabled.Value;
            bool attuned = Attuned;
            if (m_light != null) {
                m_light.enabled = m_seenEnabled;
                m_light.intensity = attuned ? LitIntensity : DimIntensity;
                m_light.range = attuned ? LitRange : DimRange;
            }
            if (m_glow != null) {
                m_glow.enabled = m_seenEnabled;
                m_block ??= new MaterialPropertyBlock();
                Color tint = AnchorLocation.GlowColor;
                tint.a = attuned ? LitGlow : DimGlow;
                m_glow.GetPropertyBlock(m_block);
                m_block.SetColor(TintColor, tint);
                m_glow.SetPropertyBlock(m_block);
            }
        }

        public string GetHoverText() {
            string text;
            if (ValConfig.AnchorsEnabled.Value == false) {
                text = Name + "\n$eh_anchor_silent";
            } else if (Attuned) {
                text = Name + "\n<color=#7FE8D8>$eh_anchor_attuned</color>";
            } else {
                text = Name + "\n[<color=yellow><b>$KEY_Use</b></color>] $eh_anchor_attune";
            }
            return Localization.instance.Localize(text);
        }

        public string GetHoverName() {
            return Name;
        }

        public bool Interact(Humanoid user, bool hold, bool alt) {
            if (hold || user != Player.m_localPlayer) { return false; }
            Player player = Player.m_localPlayer;
            if (ValConfig.AnchorsEnabled.Value == false) {
                player.Message(MessageHud.MessageType.Center, "$eh_anchor_msg_silent");
                return true;
            }
            if (Attuned) {
                player.Message(MessageHud.MessageType.Center, Localization.instance.Localize("$eh_anchor_msg_already", Name));
                return true;
            }
            if (Time.time - m_lastRequest < 1f) { return true; }
            m_lastRequest = Time.time;
            AnchorNetwork.RequestAttune();
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) {
            return false;
        }

        public float GetHoverOffset() {
            return 0f;
        }
    }
}

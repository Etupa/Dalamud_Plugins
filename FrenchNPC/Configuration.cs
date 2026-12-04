using System;
using Dalamud.Configuration;

namespace FrenchNPC;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Master toggle for switching NPC dialogue to French.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Translate standard NPC dialogue (Talk, TalkSubtitle, SelectString, CutSceneSelectString).</summary>
    public bool TranslateTalk { get; set; } = true;

    /// <summary>Translate in-duty / FATE battle dialogue popups (_BattleTalk).</summary>
    public bool TranslateBattleTalk { get; set; } = true;

    /// <summary>Translate overhead NPC speech bubbles (NpcYell / Balloon).</summary>
    public bool TranslateBalloons { get; set; } = true;

    /// <summary>Also translate NPC speaker names in dialogue boxes (off by default to keep names English).</summary>
    public bool TranslateNpcNames { get; set; } = false;

    /// <summary>Log untranslated strings encountered in dialogue hooks for diagnostics.</summary>
    public bool LogUntranslated { get; set; } = false;

    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}

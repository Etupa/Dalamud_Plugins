using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace FrenchNPC;

public sealed class PluginWindow : Window, IDisposable
{
    private readonly Configuration config;
    private readonly DialogueIndex index;
    private readonly DialogueHooks hooks;

    public PluginWindow(Configuration config, DialogueIndex index, DialogueHooks hooks)
        : base("FrenchNPC##MainWindow", ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.config = config;
        this.index = index;
        this.hooks = hooks;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360, 0),
            MaximumSize = new Vector2(520, 600),
        };
    }

    public override void Draw()
    {
        var enabled = config.Enabled;
        if (ImGui.Checkbox("Enable French NPC Dialogue", ref enabled))
        {
            config.Enabled = enabled;
            config.Save();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("(/fnpc toggle)");

        ImGui.Separator();

        if (!string.IsNullOrEmpty(index.BuildError))
        {
            ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), $"Index error: {index.BuildError}");
        }
        else if (!index.IsReady)
        {
            var progress = index.TotalSheetsToIndex > 0
                ? (float)index.SheetsIndexed / index.TotalSheetsToIndex
                : 0f;
            ImGui.ProgressBar(progress, new Vector2(-1, 0),
                $"Indexing dialogue sheets... {index.SheetsIndexed}/{index.TotalSheetsToIndex} ({index.IndexedCount:N0} lines)");
        }
        else
        {
            ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.5f, 1f),
                $"Ready: {index.IndexedCount:N0} dialogue lines indexed across {index.SheetsIndexed:N0} sheets.");
        }

        ImGui.TextDisabled($"Lines translated this session: {hooks.TranslatedCount:N0}");

        ImGui.Separator();
        ImGui.TextUnformatted("Dialogue Categories");

        var talk = config.TranslateTalk;
        if (ImGui.Checkbox("NPC Dialogue Boxes & Choices (Talk, Subtitles, Choices)", ref talk))
        {
            config.TranslateTalk = talk;
            config.Save();
        }

        var battleTalk = config.TranslateBattleTalk;
        if (ImGui.Checkbox("Battle Dialogue Popups (_BattleTalk)", ref battleTalk))
        {
            config.TranslateBattleTalk = battleTalk;
            config.Save();
        }

        var balloons = config.TranslateBalloons;
        if (ImGui.Checkbox("Overhead NPC Speech Bubbles (NpcYell / Balloon)", ref balloons))
        {
            config.TranslateBalloons = balloons;
            config.Save();
        }

        ImGui.Separator();
        ImGui.TextUnformatted("Optional");

        var npcNames = config.TranslateNpcNames;
        if (ImGui.Checkbox("Also translate NPC speaker names", ref npcNames))
        {
            config.TranslateNpcNames = npcNames;
            config.Save();
        }

        var logUntranslated = config.LogUntranslated;
        if (ImGui.Checkbox("Log untranslated dialogue (debug)", ref logUntranslated))
        {
            config.LogUntranslated = logUntranslated;
            config.Save();
        }
    }

    public void Dispose()
    {
    }
}

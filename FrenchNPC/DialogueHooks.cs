using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Common.Component.Excel;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.FFXIV.Component.Text;
using FFXIVClientStructs.STD;
using InteropGenerator.Runtime;

namespace FrenchNPC;

public sealed unsafe class DialogueHooks : IDisposable
{
    private readonly DialogueIndex index;
    private readonly Configuration config;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IPluginLog log;

    private Hook<RaptureTextModule.Delegates.FormatSheetValue>? formatSheetValueHook;
    private Hook<RaptureTextModule.Delegates.FormatString>? formatStringHook;
    private Hook<RaptureTextModule.Delegates.FormatUtf8String>? formatUtf8StringHook;

    private Hook<UIModule.Delegates.ShowBattleTalk>? showBattleTalkHook;
    private Hook<UIModule.Delegates.ShowBattleTalkImage>? showBattleTalkImageHook;
    private Hook<UIModule.Delegates.ShowBattleTalkSound>? showBattleTalkSoundHook;
    private Hook<UIModule.Delegates.ShowTalkSubtitle>? showTalkSubtitleHook;

    private Hook<NpcYellBalloon.Delegates.OpenBalloon>? openBalloonHook;

    private long translatedCount;
    public long TranslatedCount => Interlocked.Read(ref translatedCount);

    public DialogueHooks(
        DialogueIndex index,
        Configuration config,
        IGameInteropProvider interop,
        IAddonLifecycle addonLifecycle,
        IPluginLog log)
    {
        this.index = index;
        this.config = config;
        this.addonLifecycle = addonLifecycle;
        this.log = log;

        var rtm = RaptureTextModule.Instance();
        if (rtm != null && rtm->VirtualTable != null)
        {
            formatSheetValueHook = interop.HookFromAddress<RaptureTextModule.Delegates.FormatSheetValue>(
                (nint)rtm->VirtualTable->FormatSheetValue, FormatSheetValueDetour);
            formatStringHook = interop.HookFromAddress<RaptureTextModule.Delegates.FormatString>(
                (nint)rtm->VirtualTable->FormatString, FormatStringDetour);
            formatUtf8StringHook = interop.HookFromAddress<RaptureTextModule.Delegates.FormatUtf8String>(
                (nint)rtm->VirtualTable->FormatUtf8String, FormatUtf8StringDetour);

            formatSheetValueHook.Enable();
            formatStringHook.Enable();
            formatUtf8StringHook.Enable();
        }
        else
        {
            log.Warning("RaptureTextModule instance was null during initialization.");
        }

        var ui = UIModule.Instance();
        if (ui != null && ui->VirtualTable != null)
        {
            showBattleTalkHook = interop.HookFromAddress<UIModule.Delegates.ShowBattleTalk>(
                (nint)ui->VirtualTable->ShowBattleTalk, ShowBattleTalkDetour);
            showBattleTalkImageHook = interop.HookFromAddress<UIModule.Delegates.ShowBattleTalkImage>(
                (nint)ui->VirtualTable->ShowBattleTalkImage, ShowBattleTalkImageDetour);
            showBattleTalkSoundHook = interop.HookFromAddress<UIModule.Delegates.ShowBattleTalkSound>(
                (nint)ui->VirtualTable->ShowBattleTalkSound, ShowBattleTalkSoundDetour);
            showTalkSubtitleHook = interop.HookFromAddress<UIModule.Delegates.ShowTalkSubtitle>(
                (nint)ui->VirtualTable->ShowTalkSubtitle, ShowTalkSubtitleDetour);

            showBattleTalkHook.Enable();
            showBattleTalkImageHook.Enable();
            showBattleTalkSoundHook.Enable();
            showTalkSubtitleHook.Enable();
        }
        else
        {
            log.Warning("UIModule instance was null during initialization.");
        }

        var openBalloonAddr = (nint)NpcYellBalloon.Addresses.OpenBalloon.Value;
        if (openBalloonAddr != 0)
        {
            openBalloonHook = interop.HookFromAddress<NpcYellBalloon.Delegates.OpenBalloon>(
                openBalloonAddr, OpenBalloonDetour);
            openBalloonHook.Enable();
        }

        string[] talkAddons = ["Talk", "_BattleTalk", "SelectString", "CutSceneSelectString", "SelectIconString"];
        foreach (var addonName in talkAddons)
        {
            this.addonLifecycle.RegisterListener(AddonEvent.PreSetup, addonName, OnAddonPreSetup);
            this.addonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, addonName, OnAddonPreRequestedUpdate);
        }
    }

    private int FormatSheetValueDetour(
        RaptureTextModule* thisPtr,
        ExcelSheet* sheet,
        int rowId,
        int colIndex,
        StdDeque<TextParameter>* localParameters,
        Utf8String* output,
        bool isRowIndex)
    {
        var ret = formatSheetValueHook!.Original(thisPtr, sheet, rowId, colIndex, localParameters, output, isRowIndex);

        if (!config.Enabled || !config.TranslateTalk || sheet == null || output == null || rowId < 0)
            return ret;

        var sheetName = ReadSpanString(sheet->SheetNameVar.SheetName);
        if (string.IsNullOrEmpty(sheetName))
            return ret;

        if (index.TryGetFrenchBySheetRow(
                sheetName,
                (uint)rowId,
                colIndex,
                isRowIndex,
                config.TranslateNpcNames,
                out var frBytes))
        {
            output->Clear();
            fixed (byte* frPtr = frBytes)
            {
                formatStringHook!.Original(thisPtr, new CStringPointer(frPtr), localParameters, output);
            }
            Interlocked.Increment(ref translatedCount);
        }

        return ret;
    }

    private bool FormatStringDetour(
        RaptureTextModule* thisPtr,
        CStringPointer input,
        StdDeque<TextParameter>* localParameters,
        Utf8String* output)
    {
        if (config.Enabled && config.TranslateTalk && input.Value != null)
        {
            var span = ReadCStringSpan(input);
            if (!span.IsEmpty &&
                index.TryGetFrenchBytes(span, config.TranslateNpcNames, applyShortFilter: true, out var frBytes))
            {
                fixed (byte* frPtr = frBytes)
                {
                    Interlocked.Increment(ref translatedCount);
                    return formatStringHook!.Original(thisPtr, new CStringPointer(frPtr), localParameters, output);
                }
            }
        }

        return formatStringHook!.Original(thisPtr, input, localParameters, output);
    }

    private bool FormatUtf8StringDetour(
        RaptureTextModule* thisPtr,
        Utf8String* input,
        StdDeque<TextParameter>* localParameters,
        Utf8String* output)
    {
        if (config.Enabled && config.TranslateTalk && input != null)
        {
            var span = input->AsSpan();
            if (!span.IsEmpty &&
                index.TryGetFrenchBytes(span, config.TranslateNpcNames, applyShortFilter: true, out var frBytes))
            {
                fixed (byte* frPtr = frBytes)
                {
                    Interlocked.Increment(ref translatedCount);
                    return formatStringHook!.Original(thisPtr, new CStringPointer(frPtr), localParameters, output);
                }
            }
        }

        return formatUtf8StringHook!.Original(thisPtr, input, localParameters, output);
    }

    private void ShowBattleTalkDetour(
        UIModule* thisPtr,
        CStringPointer name,
        CStringPointer text,
        float duration,
        byte style)
    {
        if (!config.Enabled || !config.TranslateBattleTalk)
        {
            showBattleTalkHook!.Original(thisPtr, name, text, duration, style);
            return;
        }

        var nameBytes = TryTranslateCString(name, config.TranslateNpcNames, applyShortFilter: false);
        var textBytes = TryTranslateCString(text, false, applyShortFilter: false);

        if (nameBytes == null && textBytes == null)
        {
            if (config.LogUntranslated && text.Value != null)
                LogMissed("BattleTalk", ReadCStringSpan(text));
            showBattleTalkHook!.Original(thisPtr, name, text, duration, style);
            return;
        }

        if (textBytes != null)
            Interlocked.Increment(ref translatedCount);

        fixed (byte* nPtr = nameBytes)
        fixed (byte* tPtr = textBytes)
        {
            showBattleTalkHook!.Original(
                thisPtr,
                nameBytes != null ? new CStringPointer(nPtr) : name,
                textBytes != null ? new CStringPointer(tPtr) : text,
                duration,
                style);
        }
    }

    private void ShowBattleTalkImageDetour(
        UIModule* thisPtr,
        CStringPointer name,
        CStringPointer text,
        float duration,
        uint image,
        byte style,
        int sound,
        uint entityId)
    {
        if (!config.Enabled || !config.TranslateBattleTalk)
        {
            showBattleTalkImageHook!.Original(thisPtr, name, text, duration, image, style, sound, entityId);
            return;
        }

        var nameBytes = TryTranslateCString(name, config.TranslateNpcNames, applyShortFilter: false);
        var textBytes = TryTranslateCString(text, false, applyShortFilter: false);

        if (nameBytes == null && textBytes == null)
        {
            if (config.LogUntranslated && text.Value != null)
                LogMissed("BattleTalkImage", ReadCStringSpan(text));
            showBattleTalkImageHook!.Original(thisPtr, name, text, duration, image, style, sound, entityId);
            return;
        }

        if (textBytes != null)
            Interlocked.Increment(ref translatedCount);

        fixed (byte* nPtr = nameBytes)
        fixed (byte* tPtr = textBytes)
        {
            showBattleTalkImageHook!.Original(
                thisPtr,
                nameBytes != null ? new CStringPointer(nPtr) : name,
                textBytes != null ? new CStringPointer(tPtr) : text,
                duration,
                image,
                style,
                sound,
                entityId);
        }
    }

    private void ShowBattleTalkSoundDetour(
        UIModule* thisPtr,
        CStringPointer name,
        CStringPointer text,
        float duration,
        int sound,
        byte style)
    {
        if (!config.Enabled || !config.TranslateBattleTalk)
        {
            showBattleTalkSoundHook!.Original(thisPtr, name, text, duration, sound, style);
            return;
        }

        var nameBytes = TryTranslateCString(name, config.TranslateNpcNames, applyShortFilter: false);
        var textBytes = TryTranslateCString(text, false, applyShortFilter: false);

        if (nameBytes == null && textBytes == null)
        {
            if (config.LogUntranslated && text.Value != null)
                LogMissed("BattleTalkSound", ReadCStringSpan(text));
            showBattleTalkSoundHook!.Original(thisPtr, name, text, duration, sound, style);
            return;
        }

        if (textBytes != null)
            Interlocked.Increment(ref translatedCount);

        fixed (byte* nPtr = nameBytes)
        fixed (byte* tPtr = textBytes)
        {
            showBattleTalkSoundHook!.Original(
                thisPtr,
                nameBytes != null ? new CStringPointer(nPtr) : name,
                textBytes != null ? new CStringPointer(tPtr) : text,
                duration,
                sound,
                style);
        }
    }

    private void ShowTalkSubtitleDetour(UIModule* thisPtr, Utf8String* text, float duration)
    {
        if (config.Enabled && config.TranslateTalk && text != null)
        {
            var span = text->AsSpan();
            if (!span.IsEmpty &&
                index.TryGetFrenchBytes(span, false, applyShortFilter: false, out var frBytes))
            {
                Utf8String frUtf8 = default;
                frUtf8.Ctor();
                try
                {
                    frUtf8.SetString(frBytes.AsSpan()[..^1]);
                    Interlocked.Increment(ref translatedCount);
                    showTalkSubtitleHook!.Original(thisPtr, &frUtf8, duration);
                    return;
                }
                finally
                {
                    frUtf8.Dtor();
                }
            }
            else if (config.LogUntranslated && !span.IsEmpty)
            {
                LogMissed("TalkSubtitle", span);
            }
        }

        showTalkSubtitleHook!.Original(thisPtr, text, duration);
    }

    private void OpenBalloonDetour(
        NpcYellBalloon* thisPtr,
        CStringPointer str,
        float playTime,
        bool softOpen,
        float openDelay,
        bool printToLog,
        bool reducedCloseChecks,
        bool ignoreRangeCheck,
        byte parentBone)
    {
        if (config.Enabled && config.TranslateBalloons && str.Value != null)
        {
            var frBytes = TryTranslateCString(str, false, applyShortFilter: false);
            if (frBytes != null)
            {
                Interlocked.Increment(ref translatedCount);
                fixed (byte* frPtr = frBytes)
                {
                    openBalloonHook!.Original(
                        thisPtr,
                        new CStringPointer(frPtr),
                        playTime,
                        softOpen,
                        openDelay,
                        printToLog,
                        reducedCloseChecks,
                        ignoreRangeCheck,
                        parentBone);
                    return;
                }
            }
            else if (config.LogUntranslated)
            {
                LogMissed("Balloon", ReadCStringSpan(str));
            }
        }

        openBalloonHook!.Original(
            thisPtr,
            str,
            playTime,
            softOpen,
            openDelay,
            printToLog,
            reducedCloseChecks,
            ignoreRangeCheck,
            parentBone);
    }

    private void OnAddonPreSetup(AddonEvent type, AddonArgs args)
    {
        if (args is AddonSetupArgs setupArgs)
            TranslateAddonAtkValues(args.AddonName, setupArgs.AtkValues, setupArgs.AtkValueCount);
    }

    private void OnAddonPreRequestedUpdate(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon != null && addon->AtkValues != null && addon->AtkValuesCount > 0)
            TranslateAddonAtkValues(args.AddonName, (nint)addon->AtkValues, addon->AtkValuesCount);
    }

    private void TranslateAddonAtkValues(string addonName, nint atkValuesPtr, uint count)
    {
        if (!config.Enabled || atkValuesPtr == 0 || count == 0)
            return;

        var isBattleTalk = addonName == "_BattleTalk";
        if (isBattleTalk && !config.TranslateBattleTalk)
            return;
        if (!isBattleTalk && !config.TranslateTalk)
            return;

        var isTalk = addonName == "Talk";
        var isSelect = addonName is "SelectString" or "CutSceneSelectString" or "SelectIconString";
        var atkValues = (AtkValue*)atkValuesPtr;

        for (var i = 0; i < count; i++)
        {
            ref var val = ref atkValues[i];
            if (val.Type != AtkValueType.String &&
                val.Type != AtkValueType.ManagedString &&
                val.Type != AtkValueType.ConstString)
                continue;

            var cstr = val.String;
            if (cstr.Value == null)
                continue;

            var includeNpcNames = isTalk && i == 0 ? config.TranslateNpcNames : false;
            if (isTalk && i == 0 && !config.TranslateNpcNames)
                continue;

            var span = ReadCStringSpan(cstr);
            if (span.IsEmpty)
                continue;

            if (index.TryGetFrenchBytes(span, includeNpcNames, applyShortFilter: isSelect, out var frBytes))
            {
                val.SetManagedString(frBytes.AsSpan()[..^1]);
                Interlocked.Increment(ref translatedCount);
            }
        }
    }

    private byte[]? TryTranslateCString(CStringPointer ptr, bool includeNpcNames, bool applyShortFilter)
    {
        if (ptr.Value == null)
            return null;

        var span = ReadCStringSpan(ptr);
        if (span.IsEmpty)
            return null;

        return index.TryGetFrenchBytes(span, includeNpcNames, applyShortFilter, out var frBytes)
            ? frBytes
            : null;
    }

    private void LogMissed(string source, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return;
        var text = Encoding.UTF8.GetString(bytes);
        log.Debug($"[FrenchNPC] Untranslated ({source}): {text}");
    }

    private static ReadOnlySpan<byte> ReadCStringSpan(CStringPointer ptr)
    {
        if (ptr.Value == null)
            return ReadOnlySpan<byte>.Empty;

        return MemoryMarshal.CreateReadOnlySpanFromNullTerminated(ptr.Value);
    }

    private static string? ReadSpanString(ReadOnlySpan<byte> span)
    {
        var nullIdx = span.IndexOf((byte)0);
        if (nullIdx >= 0)
            span = span[..nullIdx];
        return span.IsEmpty ? null : Encoding.UTF8.GetString(span);
    }

    public void Dispose()
    {
        addonLifecycle.UnregisterListener(OnAddonPreSetup);
        addonLifecycle.UnregisterListener(OnAddonPreRequestedUpdate);

        formatSheetValueHook?.Dispose();
        formatStringHook?.Dispose();
        formatUtf8StringHook?.Dispose();
        showBattleTalkHook?.Dispose();
        showBattleTalkImageHook?.Dispose();
        showBattleTalkSoundHook?.Dispose();
        showTalkSubtitleHook?.Dispose();
        openBalloonHook?.Dispose();
    }
}

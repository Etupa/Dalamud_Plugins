using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Lumina.Data;
using Lumina.Data.Structs.Excel;
using Lumina.Excel;

namespace FrenchNPC;

public sealed class DialogueIndex : IDisposable
{
    private readonly IDataManager dataManager;
    private readonly IPluginLog log;
    private readonly CancellationTokenSource cts = new();

    private readonly List<string> sheetNames = [];
    private volatile Dictionary<BytesKey, CellRef> index = new();
    private readonly ConcurrentDictionary<BytesKey, byte[]?> translationCache = new();
    private readonly ConcurrentDictionary<string, object?> frenchSheetCache = new(StringComparer.OrdinalIgnoreCase);

    public bool IsReady { get; private set; }
    public int IndexedCount { get; private set; }
    public int TotalSheetsToIndex { get; private set; }
    public int SheetsIndexed { get; private set; }
    public string? BuildError { get; private set; }

    private static readonly string[] DialoguePrefixes =
    [
        "quest/",
        "cut_scene/",
        "custom/",
        "opening/",
        "story/",
    ];

    private static readonly HashSet<string> DialogueExactSheets = new(StringComparer.OrdinalIgnoreCase)
    {
        "NpcYell",
        "Balloon",
        "DefaultTalk",
        "CustomTalk",
        "ContentTalk",
        "ContentNpcTalk",
        "ContentDirectorBattleTalk",
        "SwitchTalk",
        "TopicSelect",
        "CraftLeveTalk",
        "AnimaWeapon5SpiritTalk",
        "AnimaWeaponFUITalk",
        "InstanceContentTextData",
    };

    private static readonly HashSet<string> NpcNameSheets = new(StringComparer.OrdinalIgnoreCase)
    {
        "ENpcResident",
        "BNpcName",
    };

    private static readonly HashSet<string> AmbiguousUiWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Yes", "No", "OK", "Cancel", "Close", "Back", "Next", "Previous",
        "None", "All", "Confirm", "Accept", "Decline", "Reset", "Default",
        "Apply", "Save", "Delete", "Edit", "Open", "Exit", "Quit", "Help",
        "Settings", "Options", "Yes.", "No.", "...", "?!", "!?",
    };

    private readonly record struct BytesKey(ulong Hash, int Length);

    private readonly record struct CellRef(
        int SheetId,
        uint RowId,
        ushort SubrowId,
        ushort ColIndex,
        bool IsSubrow,
        bool IsNpcName);

    public DialogueIndex(IDataManager dataManager, IPluginLog log)
    {
        this.dataManager = dataManager;
        this.log = log;
        Task.Run(() => BuildIndex(cts.Token), cts.Token);
    }

    public static bool IsDialogueSheet(string sheetName)
    {
        if (DialogueExactSheets.Contains(sheetName))
            return true;

        foreach (var prefix in DialoguePrefixes)
        {
            if (sheetName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsNpcNameSheet(string sheetName) => NpcNameSheets.Contains(sheetName);

    private void BuildIndex(CancellationToken token)
    {
        try
        {
            var prioritized = new List<(string Name, bool IsNpcName)>();
            var secondary = new List<(string Name, bool IsNpcName)>();

            foreach (var name in dataManager.Excel.SheetNames)
            {
                if (token.IsCancellationRequested)
                    return;

                if (DialogueExactSheets.Contains(name))
                    prioritized.Add((name, false));
                else if (IsDialogueSheet(name))
                    secondary.Add((name, false));
                else if (IsNpcNameSheet(name))
                    prioritized.Add((name, true));
            }

            var allSheets = new List<(string Name, bool IsNpcName)>(prioritized.Count + secondary.Count);
            allSheets.AddRange(prioritized);
            allSheets.AddRange(secondary);
            TotalSheetsToIndex = allSheets.Count;

            var tempIndex = new Dictionary<BytesKey, CellRef>(262144);
            var localSheetNames = new List<string>(allSheets.Count);

            foreach (var (name, isNpcName) in allSheets)
            {
                if (token.IsCancellationRequested)
                    return;

                var sheetId = localSheetNames.Count;
                localSheetNames.Add(name);

                IndexSheet(name, sheetId, isNpcName, tempIndex);
                SheetsIndexed++;
                IndexedCount = tempIndex.Count;
            }

            sheetNames.Clear();
            sheetNames.AddRange(localSheetNames);
            index = tempIndex;
            IsReady = true;
            log.Information($"FrenchNPC indexed {IndexedCount} lines across {SheetsIndexed} sheets.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            BuildError = ex.Message;
            log.Error(ex, "Failed to build FrenchNPC dialogue index.");
        }
    }

    private void IndexSheet(string sheetName, int sheetId, bool isNpcName, Dictionary<BytesKey, CellRef> target)
    {
        var rawEn = dataManager.Excel.GetRawSheet(sheetName, Language.English);
        if (rawEn == null)
            return;

        var stringCols = new List<int>();
        for (var i = 0; i < rawEn.Columns.Count; i++)
        {
            if (rawEn.Columns[i].Type == ExcelColumnDataType.String)
                stringCols.Add(i);
        }

        if (stringCols.Count == 0)
            return;

        if (rawEn is RawSubrowExcelSheet)
        {
            var subSheet = dataManager.Excel.GetSubrowSheet<RawSubrow>(Language.English, sheetName);
            foreach (var row in subSheet.Flatten())
            {
                foreach (var col in stringCols)
                {
                    var data = TrimNull(row.ReadStringColumn(col).Data.Span);
                    if (data.Length < 2)
                        continue;

                    var key = new BytesKey(ComputeFnv1a64(data), data.Length);
                    target.TryAdd(key, new CellRef(sheetId, row.RowId, row.SubrowId, (ushort)col, true, isNpcName));
                }
            }
        }
        else
        {
            var sheet = dataManager.Excel.GetSheet<RawRow>(Language.English, sheetName);
            foreach (var row in sheet)
            {
                foreach (var col in stringCols)
                {
                    var data = TrimNull(row.ReadStringColumn(col).Data.Span);
                    if (data.Length < 2)
                        continue;

                    var key = new BytesKey(ComputeFnv1a64(data), data.Length);
                    target.TryAdd(key, new CellRef(sheetId, row.RowId, 0, (ushort)col, false, isNpcName));
                }
            }
        }
    }

    public bool TryGetFrenchBytes(
        ReadOnlySpan<byte> englishBytes,
        bool includeNpcNames,
        bool applyShortFilter,
        out byte[] frenchNullTerminated)
    {
        frenchNullTerminated = [];
        var trimmed = TrimNull(englishBytes);
        if (trimmed.IsEmpty)
            return false;

        if (applyShortFilter && IsAmbiguousUiString(trimmed))
            return false;

        var currentIndex = index;
        if (currentIndex.Count == 0)
            return false;

        var key = new BytesKey(ComputeFnv1a64(trimmed), trimmed.Length);
        if (!currentIndex.TryGetValue(key, out var cell))
            return false;

        if (cell.IsNpcName && !includeNpcNames)
            return false;

        if (translationCache.TryGetValue(key, out var cached))
        {
            if (cached == null)
                return false;

            frenchNullTerminated = cached;
            return true;
        }

        var sheetName = sheetNames[cell.SheetId];
        var enData = ReadCellBytes(sheetName, Language.English, cell.RowId, cell.SubrowId, cell.ColIndex, cell.IsSubrow);
        if (!trimmed.SequenceEqual(enData))
            return false;

        var frData = ReadCellBytes(sheetName, Language.French, cell.RowId, cell.SubrowId, cell.ColIndex, cell.IsSubrow);
        if (frData.IsEmpty)
            return false;

        var result = new byte[frData.Length + 1];
        frData.CopyTo(result);
        result[^1] = 0;

        if (translationCache.Count > 8192)
            translationCache.Clear();
        translationCache.TryAdd(key, result);

        frenchNullTerminated = result;
        return true;
    }

    public bool TryGetFrenchBySheetRow(
        string sheetName,
        uint rowId,
        int colIndex,
        bool isRowIndex,
        bool includeNpcNames,
        out byte[] frenchNullTerminated)
    {
        frenchNullTerminated = [];

        var isNpcName = IsNpcNameSheet(sheetName);
        if (isNpcName && !includeNpcNames)
            return false;
        if (!isNpcName && !IsDialogueSheet(sheetName))
            return false;

        var rawFr = dataManager.Excel.GetRawSheet(sheetName, Language.French);
        if (rawFr == null || colIndex < 0 || colIndex >= rawFr.Columns.Count)
            return false;

        if (rawFr.Columns[colIndex].Type != ExcelColumnDataType.String)
            return false;

        ReadOnlySpan<byte> frData;
        if (rawFr is RawSubrowExcelSheet)
        {
            var subSheet = GetCachedSubrowSheet(sheetName);
            if (subSheet == null)
                return false;

            if (isRowIndex)
            {
                var col = subSheet.GetRowAt((int)rowId);
                if (col.Count == 0)
                    return false;
                frData = TrimNull(col[0].ReadStringColumn(colIndex).Data.Span);
            }
            else if (subSheet.TryGetSubrow(rowId, 0, out var subRow))
            {
                frData = TrimNull(subRow.ReadStringColumn(colIndex).Data.Span);
            }
            else
            {
                return false;
            }
        }
        else
        {
            var sheet = GetCachedSheet(sheetName);
            if (sheet == null)
                return false;

            RawRow row;
            if (isRowIndex)
            {
                if ((int)rowId < 0 || (int)rowId >= sheet.Count)
                    return false;
                row = sheet.GetRowAt((int)rowId);
            }
            else if (!sheet.TryGetRow(rowId, out row))
            {
                return false;
            }

            frData = TrimNull(row.ReadStringColumn(colIndex).Data.Span);
        }

        if (frData.IsEmpty)
            return false;

        var result = new byte[frData.Length + 1];
        frData.CopyTo(result);
        result[^1] = 0;
        frenchNullTerminated = result;
        return true;
    }

    private ReadOnlySpan<byte> ReadCellBytes(
        string sheetName,
        Language language,
        uint rowId,
        ushort subrowId,
        ushort colIndex,
        bool isSubrow)
    {
        if (isSubrow)
        {
            var subSheet = language == Language.French
                ? GetCachedSubrowSheet(sheetName)
                : dataManager.Excel.GetSubrowSheet<RawSubrow>(language, sheetName);
            if (subSheet != null && subSheet.TryGetSubrow(rowId, subrowId, out var row))
                return TrimNull(row.ReadStringColumn(colIndex).Data.Span);
        }
        else
        {
            var sheet = language == Language.French
                ? GetCachedSheet(sheetName)
                : dataManager.Excel.GetSheet<RawRow>(language, sheetName);
            if (sheet != null && sheet.TryGetRow(rowId, out var row))
                return TrimNull(row.ReadStringColumn(colIndex).Data.Span);
        }

        return ReadOnlySpan<byte>.Empty;
    }

    private ExcelSheet<RawRow>? GetCachedSheet(string sheetName)
    {
        if (frenchSheetCache.TryGetValue(sheetName, out var cached))
            return cached as ExcelSheet<RawRow>;

        var sheet = dataManager.Excel.GetSheet<RawRow>(Language.French, sheetName);
        if (frenchSheetCache.Count > 512)
            frenchSheetCache.Clear();
        frenchSheetCache.TryAdd(sheetName, sheet);
        return sheet;
    }

    private SubrowExcelSheet<RawSubrow>? GetCachedSubrowSheet(string sheetName)
    {
        if (frenchSheetCache.TryGetValue(sheetName, out var cached))
            return cached as SubrowExcelSheet<RawSubrow>;

        var sheet = dataManager.Excel.GetSubrowSheet<RawSubrow>(Language.French, sheetName);
        if (frenchSheetCache.Count > 512)
            frenchSheetCache.Clear();
        frenchSheetCache.TryAdd(sheetName, sheet);
        return sheet;
    }

    private static bool IsAmbiguousUiString(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4)
            return true;

        if (bytes.Length <= 16)
        {
            var str = Encoding.UTF8.GetString(bytes);
            if (AmbiguousUiWords.Contains(str))
                return true;
        }

        return false;
    }

    private static ReadOnlySpan<byte> TrimNull(ReadOnlySpan<byte> span)
    {
        while (span.Length > 0 && span[^1] == 0)
            span = span[..^1];
        return span;
    }

    private static ulong ComputeFnv1a64(ReadOnlySpan<byte> data)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offsetBasis;
        foreach (var b in data)
        {
            hash ^= b;
            hash *= prime;
        }

        return hash;
    }

    public void Dispose()
    {
        cts.Cancel();
        cts.Dispose();
        translationCache.Clear();
        frenchSheetCache.Clear();
    }
}

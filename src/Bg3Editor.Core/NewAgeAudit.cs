using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Walks a whole character block and records every structural problem it finds.
/// The checks cover the header, every table, every owner list, every known
/// pointer, and the entity indexes those tables use.
/// </summary>
public static class NewAgeAudit
{
    private const ulong None = ulong.MaxValue;

    public static List<string> Validate(NewAgeBlob blob)
    {
        var problems = new List<string>();
        CheckHeader(blob, problems);
        CheckTables(blob, problems);
        CheckEntities(blob, problems);
        CheckOwnerMaps(blob, problems);
        CheckBounds(blob, problems);
        CheckIdentifierPointers(blob, problems);
        CheckText(blob, problems);
        CheckRecords(blob, problems, "game.icons.v2.Component", "game.icons.v1.Icon", "icon");
        CheckUniqueIconSpans(blob, problems);
        CheckRecords(blob, problems, "game.display_names.v2.Component", "game.display_names.v0.DisplayNameTS", "display name");
        CheckDisplayHandles(blob, problems);
        CheckTranslatedStrings(blob, problems);
        CheckTemplates(blob, problems);
        CheckContainers(blob, problems);
        try { blob.VerifyOwnerLists(); }
        catch (SaveFormatException ex) { problems.Add(ex.Message); }
        try { blob.VerifyChecksum(); }
        catch (SaveFormatException ex) { problems.Add(ex.Message); }
        return problems;
    }

    public static string DiffReport(NewAgeBlob left, LsfDocument leftGlobals, NewAgeBlob right, LsfDocument rightGlobals)
    {
        var text = new StringBuilder();
        text.AppendLine($"entities {left.Entities.Count} -> {right.Entities.Count}");
        text.AppendLine($"tables {left.Tables.Count} -> {right.Tables.Count}");
        text.AppendLine($"data {left.DataSize} -> {right.DataSize}");

        var leftNames = left.Tables.Select(table => table.Name).ToHashSet(StringComparer.Ordinal);
        var rightNames = right.Tables.Select(table => table.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string name in leftNames.Except(rightNames).OrderBy(name => name, StringComparer.Ordinal))
            text.AppendLine($"table removed {name}");
        foreach (string name in rightNames.Except(leftNames).OrderBy(name => name, StringComparer.Ordinal))
            text.AppendLine($"table added {name}");

        foreach (var table in right.Tables)
        {
            if (!left.ByName.TryGetValue(table.Name, out var other)) continue;
            if (other.RowCount != table.RowCount || other.RowLength != table.RowLength)
                text.AppendLine($"table {table.Name} {other.RowCount}x{other.RowLength} -> {table.RowCount}x{table.RowLength}");
        }

        var leftIds = left.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightIds = right.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string id in leftIds.Except(rightIds).OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            text.AppendLine($"entity removed {id}");
        foreach (string id in rightIds.Except(leftIds).OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            text.AppendLine($"entity added {id}");

        foreach (string id in leftIds.Intersect(rightIds).OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
        {
            var before = Components(left, left.EntityIndex[id]);
            var after = Components(right, right.EntityIndex[id]);
            foreach (string name in before.Except(after).OrderBy(name => name, StringComparer.Ordinal))
                text.AppendLine($"entity {id} lost {name}");
            foreach (string name in after.Except(before).OrderBy(name => name, StringComparer.Ordinal))
                text.AppendLine($"entity {id} gained {name}");
        }

        foreach (var table in left.Tables)
        {
            if (table.Owners == null || !right.ByName.TryGetValue(table.Name, out var other) || other.Owners == null) continue;
            int changed = 0;
            for (int row = 0; row < table.RowCount; row++)
            {
                string id = left.Entities[table.Owners[row]].ToText();
                if (!right.EntityIndex.TryGetValue(id, out int entity)) continue;
                if (!right.TryOwnerRow(table.Name, entity, out int otherRow)) continue;
                if (!left.Row(table.Name, row).SequenceEqual(right.Row(table.Name, otherRow)))
                    changed++;
            }
            if (changed > 0)
                text.AppendLine($"rows changed {table.Name} {changed}");
        }

        DiffGlobals(text, leftGlobals, rightGlobals);
        DiffResolved(text, left, right);
        return text.ToString();
    }

    private static void DiffResolved(StringBuilder text, NewAgeBlob left, NewAgeBlob right)
    {
        var leftOwners = left.OwnerListKeys();
        var rightOwners = right.OwnerListKeys();
        int ownerMismatch = 0;
        foreach (var pair in leftOwners)
        {
            if (!rightOwners.TryGetValue(pair.Key, out string? now) || now != pair.Value)
                ownerMismatch++;
        }
        text.AppendLine($"resolved owner lists changed {ownerMismatch}/{leftOwners.Count}");

        DiffResolvedField(text, left, right, "game.templates.v0.TemplateComponent", (blob, row) =>
            ReadAscii(blob, blob.ReadU64("game.templates.v0.TemplateComponent", row, 0), 36));
        DiffResolvedField(text, left, right, "game.icons.v2.Component", (blob, row) =>
        {
            ulong begin = blob.ReadU64("game.icons.v2.Component", row, 0);
            ulong end = blob.ReadU64("game.icons.v2.Component", row, 8);
            if (end < begin + 12 || end > blob.DataSize) return "";
            var record = blob.ReadData(begin, (int)(end - begin));
            return ReadAscii(blob, BinaryUtil.U64(record, 0), (int)BinaryUtil.U32(record, 8));
        });
        DiffResolvedField(text, left, right, "game.inventory.v0.MemberComponent", (blob, row) =>
        {
            ulong memberAt = blob.ReadU64("game.inventory.v0.MemberComponent", row, 0);
            if (memberAt + 16 > blob.DataSize) return "";
            var member = blob.ReadData(memberAt, 16);
            return ReadGuid(blob, BinaryUtil.U64(member, 0)) + ":" + BinaryUtil.U32(member, 8);
        });
    }

    private static void DiffResolvedField(StringBuilder text, NewAgeBlob left, NewAgeBlob right, string tableName, Func<NewAgeBlob, int, string> read)
    {
        if (!left.ByName.TryGetValue(tableName, out var table) || table.Owners == null) return;
        int changed = 0;
        int compared = 0;
        for (int row = 0; row < table.RowCount; row++)
        {
            string id = left.Entities[table.Owners[row]].ToText();
            if (!right.EntityIndex.TryGetValue(id, out int entity) || !right.TryOwnerRow(tableName, entity, out int other))
                continue;
            compared++;
            if (read(left, row) != read(right, other)) changed++;
        }
        text.AppendLine($"resolved {tableName} changed {changed}/{compared}");
    }

    private static string ReadAscii(NewAgeBlob blob, ulong at, int length)
    {
        if (length <= 0 || at + (ulong)length > blob.DataSize) return "";
        return System.Text.Encoding.ASCII.GetString(blob.ReadData(at, length));
    }

    private static string ReadGuid(NewAgeBlob blob, ulong pointer)
    {
        var ids = blob.Require("core.v0.EntityId");
        ulong start = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
        ulong end = start + (ulong)ids.RowCount * 16;
        if (pointer < start || pointer + 16 > end || (pointer - start) % 16 != 0) return pointer.ToString("X");
        return new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
    }

    private static void CheckHeader(NewAgeBlob blob, List<string> problems)
    {
        if (blob.BlobLength < NewAgeBlob.HeaderLength)
        {
            problems.Add("character block is shorter than its header");
            return;
        }
        ulong dataSize = BinaryUtil.U64(blob.Bytes, 16);
        ulong directorySize = BinaryUtil.U64(blob.Bytes, 24);
        uint nameSize = BinaryUtil.U32(blob.Bytes, 32);
        ushort tableCount = BinaryUtil.U16(blob.Bytes, 36);
        if (NewAgeBlob.HeaderLength + dataSize + directorySize != (ulong)blob.BlobLength)
            problems.Add("character block size does not add up");
        if (nameSize + (ulong)tableCount * 48 != directorySize)
            problems.Add("character directory size does not add up");
        if (tableCount != blob.Tables.Count)
            problems.Add("character directory table count does not match the parsed tables");
        if (blob.Bytes[0] != (byte)'L' || blob.Bytes[1] != (byte)'S' || blob.Bytes[2] != (byte)'M' || blob.Bytes[3] != (byte)'F')
            problems.Add("character block magic is not LSMF");
    }

    private static void CheckTables(NewAgeBlob blob, List<string> problems)
    {
        var ranges = new List<(ulong Start, ulong End, string Name)>();
        foreach (var table in blob.Tables)
        {
            if (table.RowLength <= 0)
                problems.Add($"{table.Name} has a zero row length");
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            ulong end = start + (ulong)table.RowCount * (ulong)Math.Max(table.RowLength, 0);
            if (table.Start < NewAgeBlob.HeaderLength || end > blob.DataSize)
                problems.Add($"{table.Name} runs past the character data");
            ulong storedCount = BinaryUtil.U64(blob.Bytes, table.DirectoryOffset + 32);
            ulong storedStart = BinaryUtil.U64(blob.Bytes, table.DirectoryOffset + 40);
            if (storedCount != (ulong)table.RowCount)
                problems.Add($"{table.Name} directory count {storedCount} does not match {table.RowCount}");
            if (storedStart != start)
                problems.Add($"{table.Name} directory start does not match the parsed start");
            ranges.Add((start, end, table.Name));
        }

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = 1; i < ranges.Count; i++)
        {
            if (ranges[i].Start < ranges[i - 1].End)
                problems.Add($"{ranges[i - 1].Name} overlaps {ranges[i].Name}");
        }
    }

    private static void CheckEntities(NewAgeBlob blob, List<string> problems)
    {
        var level = blob.Require("core.v0.Level");
        var ids = blob.Require("core.v0.EntityId");
        ulong entityStart = BinaryUtil.U64(blob.Bytes, level.Start);
        ulong entityEnd = BinaryUtil.U64(blob.Bytes, level.Start + 8);
        ulong idStart = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
        if (entityStart != idStart || entityEnd != idStart + (ulong)blob.Entities.Count * 16)
            problems.Add("live entity list is not the start of the identifier table");
        if (ids.RowCount < blob.Entities.Count)
            problems.Add("identifier table is shorter than the live entity list");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < blob.Entities.Count; i++)
        {
            string id = blob.Entities[i].ToText();
            if (!seen.Add(id))
                problems.Add($"live entity {id} is listed twice");
            if (!blob.Row(ids.Name, i).SequenceEqual(blob.Entities[i].Bytes))
                problems.Add($"live entity {id} does not match identifier row {i}");
        }
    }

    private static void CheckOwnerMaps(NewAgeBlob blob, List<string> problems)
    {
        var level = blob.Require("core.v0.Level");
        ulong mapStart = BinaryUtil.U64(blob.Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(blob.Bytes, level.Start + 24);
        if (mapEnd < mapStart || mapEnd > blob.DataSize || (mapEnd - mapStart) % 32 != 0)
        {
            problems.Add("owner map bounds are damaged");
            return;
        }

        foreach (var table in blob.Tables)
        {
            if (table.Owners == null)
            {
                if (table.OwnerMapOffset >= 0)
                    problems.Add($"{table.Name} has an owner map offset without owners");
                continue;
            }
            if (table.Owners.Length != table.RowCount)
                problems.Add($"{table.Name} owner count {table.Owners.Length} does not match {table.RowCount} rows");
            var seen = new HashSet<int>();
            for (int row = 0; row < table.Owners.Length; row++)
            {
                int owner = table.Owners[row];
                if (owner < 0 || owner >= blob.Entities.Count)
                    problems.Add($"{table.Name} row {row} owner {owner} is not a live entity");
                else if (!seen.Add(owner))
                    problems.Add($"{table.Name} lists entity {owner} twice");
            }
            if (table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset + 8);
            if (begin < mapStart && end > mapStart)
                problems.Add($"{table.Name} owner list overlaps the owner map");
            if (end < begin || end > blob.DataSize || end - begin != (ulong)table.Owners.Length * 4)
                problems.Add($"{table.Name} owner list bounds do not match its rows");
        }
    }

    private static void CheckBounds(NewAgeBlob blob, List<string> problems)
    {
        foreach (var (tableName, offset) in new[]
        {
            ("game.inventory.v1.ContainerComponent", 0),
            ("game.inventory.v1.ContainerComponent", 16),
            ("game.inventory.v0.OwnerComponent", 0),
            ("game.v0.IsCurrentOwnerComponent", 0),
            ("game.v0.IsLatestOwnerComponent", 0),
            ("game.v0.IsOriginalOwnerComponent", 0),
            ("game.inventory.v0.Stack", 0),
            ("game.inventory.v0.Stack", 16),
            ("game.icons.v2.Component", 0),
            ("game.display_names.v2.Component", 0),
            ("game.display_names.v2.Component", 16)
        })
        {
            if (!blob.ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong begin = blob.ReadU64(tableName, row, offset);
                ulong end = blob.ReadU64(tableName, row, offset + 8);
                if (begin == None && end == None) continue;
                if (end < begin || end > blob.DataSize)
                    problems.Add($"{tableName} row {row} span {begin:X}-{end:X} is outside the character data");
            }
        }
    }

    private static void CheckIdentifierPointers(NewAgeBlob blob, List<string> problems)
    {
        try { blob.VerifyEntityLayout(); }
        catch (SaveFormatException ex) { problems.Add(ex.Message); }

        foreach (ulong site in blob.LivePointerSites())
        {
            if (site + 8 > blob.DataSize)
                problems.Add($"pointer site {site:X} runs past the character data");
        }
    }

    private static void CheckText(NewAgeBlob blob, List<string> problems)
    {
        foreach (var (begin, end) in blob.TextRanges())
        {
            if (end < begin || end > blob.DataSize)
                problems.Add($"text span {begin:X}-{end:X} is outside the character data");
        }
    }

    private static void CheckRecords(NewAgeBlob blob, List<string> problems, string componentName, string tableName, string label)
    {
        if (!blob.ByName.TryGetValue(componentName, out var component) || component.RowCount == 0) return;
        if (!blob.ByName.TryGetValue(tableName, out var table) || table.RowLength == 0)
        {
            problems.Add($"{label} table is missing");
            return;
        }
        ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        for (int row = 0; row < component.RowCount; row++)
        {
            ulong begin = blob.ReadU64(componentName, row, 0);
            ulong end = blob.ReadU64(componentName, row, 8);
            if (end <= begin || begin < start || end > stop || (begin - start) % (ulong)table.RowLength != 0 || (end - begin) % (ulong)table.RowLength != 0)
                problems.Add($"{label} record {row} sits outside the {label} table");
        }
    }

    /// <summary>
    /// Game saves give every item its own icon-table span. Two items that
    /// point at the same span load, and session teardown then frees that
    /// record twice.
    /// </summary>
    private static void CheckUniqueIconSpans(NewAgeBlob blob, List<string> problems)
    {
        if (!blob.ByName.TryGetValue("game.icons.v2.Component", out var icons)) return;
        var seen = new Dictionary<ulong, int>();
        for (int row = 0; row < icons.RowCount; row++)
        {
            ulong begin = blob.ReadU64(icons.Name, row, 0);
            if (begin == None) continue;
            if (seen.TryGetValue(begin, out int first))
                problems.Add($"icon rows {first} and {row} share the same icon record");
            else
                seen[begin] = row;
        }
    }

    private static void CheckDisplayHandles(NewAgeBlob blob, List<string> problems)
    {
        if (!blob.ByName.TryGetValue("game.display_names.v2.Component", out var names)) return;
        if (!blob.ByName.TryGetValue("core.v0.TranslatedString", out var translated)) return;
        ulong start = (ulong)(translated.Start - NewAgeBlob.HeaderLength);
        ulong stop = start + (ulong)(translated.RowCount * translated.RowLength);
        for (int row = 0; row < names.RowCount; row++)
        {
            ulong begin = blob.ReadU64(names.Name, row, 0);
            ulong end = blob.ReadU64(names.Name, row, 8);
            if (end <= begin || end > blob.DataSize) continue;
            var record = blob.ReadData(begin, (int)(end - begin));
            for (int off = 0; off + 32 <= record.Length; off += 32)
            {
                ulong handle = BinaryUtil.U64(record, off);
                if (handle == None) continue;
                if (handle < start || handle + 32 > stop || (handle - start) % 32 != 0)
                    problems.Add($"display handle in row {row} does not name a translated-string row");
            }
        }
    }

    private static void CheckTranslatedStrings(NewAgeBlob blob, List<string> problems)
    {
        if (!blob.ByName.TryGetValue("core.v0.TranslatedString", out var table) || table.RowLength < 32) return;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong text = blob.ReadU64(table.Name, row, 0);
            uint length = blob.ReadU32(table.Name, row, 8);
            if (text != None && text + length > blob.DataSize)
                problems.Add($"translated string {row} text runs past the character data");
            ulong second = blob.ReadU64(table.Name, row, 16);
            uint secondLength = blob.ReadU32(table.Name, row, 24);
            if (second != None && second + secondLength > blob.DataSize)
                problems.Add($"translated string {row} second text runs past the character data");
        }
    }

    private static void CheckTemplates(NewAgeBlob blob, List<string> problems)
    {
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            if (!blob.ByName.TryGetValue(tableName, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong at = blob.ReadU64(tableName, row, 0);
                if (at == None) continue;
                if (at + 36 > blob.DataSize)
                {
                    problems.Add($"{tableName} row {row} template pointer is outside the character data");
                    continue;
                }
                string text = Encoding.ASCII.GetString(blob.ReadData(at, 36));
                if (!Guid.TryParse(text, out _))
                    problems.Add($"{tableName} row {row} template is not a GUID");
            }
        }
    }

    private static void CheckContainers(NewAgeBlob blob, List<string> problems)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var table)) return;
        var ids = blob.Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(table.Name, row, 16);
            ulong end = blob.ReadU64(table.Name, row, 24);
            if (begin == None && end == None) continue;
            if (end < begin || end > blob.DataSize || (end - begin) % 8 != 0)
            {
                problems.Add($"container row {row} slot list is damaged");
                continue;
            }
            for (ulong at = begin; at + 8 <= end; at += 8)
            {
                ulong slotAt = BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)at);
                if (slotAt + 16 > blob.DataSize)
                {
                    problems.Add($"container row {row} slot pointer is outside the character data");
                    continue;
                }
                ulong item = BinaryUtil.U64(blob.ReadData(slotAt, 16), 0);
                if (item < idStart || item + 16 > idEnd || (item - idStart) % 16 != 0)
                    problems.Add($"container row {row} slot does not name an identifier row");
            }
        }
    }

    private static HashSet<string> Components(NewAgeBlob blob, int entity)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in blob.Tables)
        {
            if (table.Owners != null && Array.IndexOf(table.Owners, entity) >= 0)
                names.Add(table.Name);
        }
        return names;
    }

    private static void DiffGlobals(StringBuilder text, LsfDocument left, LsfDocument right)
    {
        var leftNodes = left.Nodes.GroupBy(node => node.Name).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var rightNodes = right.Nodes.GroupBy(node => node.Name).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        foreach (string name in leftNodes.Keys.Union(rightNodes.Keys).OrderBy(name => name, StringComparer.Ordinal))
        {
            leftNodes.TryGetValue(name, out int before);
            rightNodes.TryGetValue(name, out int after);
            if (before != after)
                text.AppendLine($"globals node {name} {before} -> {after}");
        }
    }
}

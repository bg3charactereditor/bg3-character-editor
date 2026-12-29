using System.Text;
using K4os.Compression.LZ4;
using K4os.Compression.LZ4.Streams;

namespace Bg3Editor.Core;

public sealed class LsfAttribute
{
    public required string Name { get; init; }
    public required int Type { get; init; }
    public required int NodeIndex { get; set; }
    public required int ValueOffset { get; init; }
    public uint NameIndex { get; set; }
    public required byte[] Value { get; set; }
}

public sealed class LsfNode
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required int ParentIndex { get; init; }
    public uint NameIndex { get; set; }
    public int FirstAttribute { get; set; } = -1;
    public List<LsfAttribute> Attributes { get; } = new();
    public List<LsfNode> Children { get; } = new();
}

/// <summary>
/// Larian LSF resource, versions 6 and 7. Unchanged sections keep their original
/// compressed bytes. A replaced ScratchBuffer is written back into the values section.
/// </summary>
public sealed class LsfDocument
{
    private static readonly byte[] FrameMagic = { 0x04, 0x22, 0x4d, 0x18 };

    public uint Version { get; private set; }
    public byte CompressionFlags { get; private set; }
    public List<LsfNode> Nodes { get; } = new();
    public List<LsfAttribute> Attributes { get; } = new();

    private byte[] _header = Array.Empty<byte>();
    private readonly Dictionary<string, byte[]> _originalCompressed = new();
    private readonly Dictionary<string, byte[]> _uncompressed = new();
    private bool _valuesDirty;
    private bool _structureDirty;
    internal int FactoryRevision { get; private set; }
    private Dictionary<string, int>? _factoryIndex;
    private int _factoryIndexStamp = -1;
    private List<LsfNode>? _creatorNodes;
    private List<LsfNode>? _itemNodes;
    private int _factoryNodesStamp = -1;

    public static LsfDocument Read(byte[] data)
    {
        if (data.Length < 64 || data[0] != (byte)'L' || data[1] != (byte)'S' || data[2] != (byte)'O' || data[3] != (byte)'F')
            throw new SaveFormatException("A resource inside the save is not an LSF file.");

        var doc = new LsfDocument
        {
            Version = BinaryUtil.U32(data, 4),
            CompressionFlags = data[56],
            _header = data.AsSpan(0, 64).ToArray()
        };
        if (doc.Version is not (6 or 7))
            throw new SaveFormatException($"This save uses LSF version {doc.Version}, which this editor does not support.");

        var sizes = new (string Name, uint Uncompressed, uint OnDisk)[5];
        string[] headerOrder = { "strings", "keys", "nodes", "attributes", "values" };
        for (int i = 0; i < 5; i++)
        {
            sizes[i] = (headerOrder[i], BinaryUtil.U32(data, 16 + i * 8), BinaryUtil.U32(data, 20 + i * 8));
        }
        var sizeMap = sizes.ToDictionary(s => s.Name, s => s);

        int pos = 64;
        string[] diskOrder = { "strings", "nodes", "attributes", "values", "keys" };
        foreach (var name in diskOrder)
        {
            var (uncompressedSize, onDisk) = (sizeMap[name].Uncompressed, sizeMap[name].OnDisk);
            int stored = onDisk == 0 ? (int)uncompressedSize : (int)onDisk;
            if (pos + stored > data.Length)
                throw new SaveFormatException("An LSF section runs past the end of the file.");
            var compressed = data.AsSpan(pos, stored).ToArray();
            doc._originalCompressed[name] = compressed;
            doc._uncompressed[name] = DecompressSection(name, compressed, (int)uncompressedSize, onDisk == 0, doc.CompressionFlags);
            pos += stored;
        }

        doc.ParseTree();
        return doc;
    }

    public LsfNode? FindRoot(string name) =>
        Nodes.FirstOrDefault(n => n.ParentIndex < 0 && n.Name == name);

    public LsfAttribute? FindAttribute(LsfNode node, string name) =>
        node.Attributes.FirstOrDefault(a => a.Name == name);

    public string? ReadString(LsfNode node, string attribute)
    {
        var attr = FindAttribute(node, attribute);
        if (attr == null) return null;
        return BinaryUtil.ReadCString(attr.Value);
    }

    public LsfNode? FindNode(string name) =>
        Nodes.FirstOrDefault(n => n.Name == name);

    public uint? ReadUInt(LsfNode node, string attribute)
    {
        var attr = FindAttribute(node, attribute);
        if (attr == null || attr.Value.Length != 4) return null;
        return BinaryUtil.U32(attr.Value, 0);
    }

    public void SetUInt(LsfNode node, string attribute, uint value)
    {
        var attr = FindAttribute(node, attribute)
            ?? throw new SaveFormatException($"The save header has no {attribute} field.");
        if (attr.Value.Length != 4)
            throw new SaveFormatException($"The {attribute} field is not a 4-byte number, so it was left unchanged.");
        var bytes = new byte[4];
        BinaryUtil.WriteU32(bytes, 0, value);
        var values = _uncompressed["values"];
        Buffer.BlockCopy(bytes, 0, values, attr.ValueOffset, 4);
        attr.Value = bytes;
        _valuesDirty = true;
    }

    public void ReplaceScratchBuffer(LsfAttribute attribute, byte[] value)
    {
        if (attribute.Type != 33 && attribute.Type != 25)
            throw new SaveFormatException("The character data field is not a scratch buffer.");
        if (value.Length != attribute.Value.Length && !_structureDirty)
        {
            // Item additions grow the character block. Other edits keep the original size.
        }
        if (value.Length != attribute.Value.Length)
        {
            var values = _uncompressed["values"];
            var rebuilt = new byte[values.Length - attribute.Value.Length + value.Length];
            Buffer.BlockCopy(values, 0, rebuilt, 0, attribute.ValueOffset);
            Buffer.BlockCopy(value, 0, rebuilt, attribute.ValueOffset, value.Length);
            Buffer.BlockCopy(values, attribute.ValueOffset + attribute.Value.Length, rebuilt, attribute.ValueOffset + value.Length, values.Length - attribute.ValueOffset - attribute.Value.Length);
            _uncompressed["values"] = rebuilt;
            attribute.Value = value;
            _valuesDirty = true;
            _structureDirty = true;
            return;
        }

        var valueBytes = _uncompressed["values"];
        Buffer.BlockCopy(value, 0, valueBytes, attribute.ValueOffset, value.Length);
        attribute.Value = value;
        _valuesDirty = true;
    }

    public byte[] Write()
    {
        if (!_valuesDirty)
        {
            // Rebuild from original pieces so an untouched document stays identical
            // when the caller asks for the original bytes separately. This path still
            // writes a valid file if something marked values dirty and then restored them.
        }

        var header = (byte[])_header.Clone();
        using var output = new MemoryStream();
        output.Write(header);

        string[] diskOrder = { "strings", "nodes", "attributes", "values", "keys" };
        var headerIndex = new Dictionary<string, int>
        {
            ["strings"] = 0,
            ["keys"] = 1,
            ["nodes"] = 2,
            ["attributes"] = 3,
            ["values"] = 4
        };

        foreach (var name in diskOrder)
        {
            byte[] compressed;
            uint uncompressedSize = (uint)_uncompressed[name].Length;
            uint onDisk;
            if (_structureDirty && name is "nodes" or "attributes" or "values")
            {
                var plain = name switch
                {
                    "nodes" => BuildNodes(),
                    "attributes" => BuildAttributes(),
                    _ => BuildValues()
                };
                _uncompressed[name] = plain;
                compressed = CompressSection(plain, CompressionFlags, frame: true);
                onDisk = (uint)compressed.Length;
                uncompressedSize = (uint)plain.Length;
            }
            else if (name == "values" && _valuesDirty)
            {
                compressed = CompressSection(_uncompressed[name], CompressionFlags, frame: true);
                onDisk = (uint)compressed.Length;
            }
            else
            {
                compressed = _originalCompressed[name];
                onDisk = BinaryUtil.U32(_header, 20 + headerIndex[name] * 8);
                uncompressedSize = BinaryUtil.U32(_header, 16 + headerIndex[name] * 8);
            }

            int hi = headerIndex[name];
            BinaryUtil.WriteU32(header, 16 + hi * 8, uncompressedSize);
            BinaryUtil.WriteU32(header, 20 + hi * 8, onDisk);
            output.Write(compressed);
        }

        var result = output.ToArray();
        Buffer.BlockCopy(header, 0, result, 0, 64);
        return result;
    }

    private void ParseTree()
    {
        var names = ReadNames(_uncompressed["strings"]);
        var nodeBytes = _uncompressed["nodes"];
        var attrBytes = _uncompressed["attributes"];
        var values = _uncompressed["values"];
        if (nodeBytes.Length % 12 != 0 || attrBytes.Length % 12 != 0)
            throw new SaveFormatException("An LSF node or attribute table is damaged.");

        int nodeCount = nodeBytes.Length / 12;
        for (int i = 0; i < nodeCount; i++)
        {
            uint nameIndex = BinaryUtil.U32(nodeBytes, i * 12);
            int parent = BinaryUtil.I32(nodeBytes, i * 12 + 8);
            Nodes.Add(new LsfNode
            {
                Index = i,
                Name = NameOf(names, nameIndex),
                ParentIndex = parent,
                NameIndex = nameIndex,
                FirstAttribute = BinaryUtil.I32(nodeBytes, i * 12 + 4)
            });
        }
        foreach (var node in Nodes)
        {
            if (node.ParentIndex >= 0)
            {
                if (node.ParentIndex >= Nodes.Count)
                    throw new SaveFormatException("An LSF node has a missing parent.");
                Nodes[node.ParentIndex].Children.Add(node);
            }
        }

        int valuePos = 0;
        int attrCount = attrBytes.Length / 12;
        for (int i = 0; i < attrCount; i++)
        {
            uint nameIndex = BinaryUtil.U32(attrBytes, i * 12);
            uint info = BinaryUtil.U32(attrBytes, i * 12 + 4);
            int nodeIndex = BinaryUtil.I32(attrBytes, i * 12 + 8);
            int type = (int)(info & 0x3f);
            int length = (int)(info >> 6);
            if (nodeIndex < 0 || nodeIndex >= Nodes.Count)
                throw new SaveFormatException("An LSF attribute points at a missing node.");
            if (valuePos + length > values.Length)
                throw new SaveFormatException("An LSF value runs past the values section.");

            var attr = new LsfAttribute
            {
                Name = NameOf(names, nameIndex),
                Type = type,
                NodeIndex = nodeIndex,
                ValueOffset = valuePos,
                NameIndex = nameIndex,
                Value = values.AsSpan(valuePos, length).ToArray()
            };
            Attributes.Add(attr);
            Nodes[nodeIndex].Attributes.Add(attr);
            valuePos += length;
        }
    }

    private static List<List<string>> ReadNames(byte[] strings)
    {
        if (strings.Length < 4) throw new SaveFormatException("The LSF name table is damaged.");
        uint buckets = BinaryUtil.U32(strings, 0);
        int pos = 4;
        var names = new List<List<string>>((int)buckets);
        for (int b = 0; b < buckets; b++)
        {
            if (pos + 2 > strings.Length) throw new SaveFormatException("The LSF name table is damaged.");
            ushort count = BinaryUtil.U16(strings, pos);
            pos += 2;
            var bucket = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                if (pos + 2 > strings.Length) throw new SaveFormatException("The LSF name table is damaged.");
                ushort length = BinaryUtil.U16(strings, pos);
                pos += 2;
                if (pos + length > strings.Length) throw new SaveFormatException("The LSF name table is damaged.");
                bucket.Add(Encoding.UTF8.GetString(strings, pos, length));
                pos += length;
            }
            names.Add(bucket);
        }
        return names;
    }

    private static string NameOf(List<List<string>> names, uint index)
    {
        int bucket = (int)(index >> 16);
        int offset = (int)(index & 0xffff);
        if (bucket < 0 || bucket >= names.Count || offset < 0 || offset >= names[bucket].Count)
            throw new SaveFormatException("An LSF name index is out of range.");
        return names[bucket][offset];
    }

    private static byte[] DecompressSection(string name, byte[] stored, int uncompressedSize, bool raw, byte flags)
    {
        if (raw || uncompressedSize == 0) return stored.Length == uncompressedSize ? stored : stored.AsSpan(0, Math.Min(stored.Length, uncompressedSize)).ToArray();
        int method = flags & 0x0f;
        if (method == 0) return stored;
        if (method != 2)
            throw new SaveFormatException($"LSF section '{name}' uses an unexpected compression method.");

        try
        {
            if (stored.Length >= 4 && stored.AsSpan(0, 4).SequenceEqual(FrameMagic))
            {
                using var input = new MemoryStream(stored);
                using var decoder = LZ4Stream.Decode(input);
                using var output = new MemoryStream();
                decoder.CopyTo(output);
                var result = output.ToArray();
                if (result.Length != uncompressedSize)
                    throw new SaveFormatException($"LSF section '{name}' unpacked to the wrong size.");
                return result;
            }

            var target = new byte[uncompressedSize];
            int decoded = LZ4Codec.Decode(stored, target);
            if (decoded != uncompressedSize)
                throw new SaveFormatException($"LSF section '{name}' unpacked to the wrong size.");
            return target;
        }
        catch (SaveFormatException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SaveFormatException($"Could not unpack LSF section '{name}'.", ex);
        }
    }

    private static byte[] CompressSection(byte[] uncompressed, byte flags, bool frame)
    {
        _ = flags;
        if (!frame)
        {
            var target = new byte[LZ4Codec.MaximumOutputSize(uncompressed.Length)];
            int encoded = LZ4Codec.Encode(uncompressed, target);
            return target.AsSpan(0, encoded).ToArray();
        }

        using var output = new MemoryStream();
        using (var encoder = LZ4Stream.Encode(output, LZ4Level.L00_FAST, leaveOpen: true))
        {
            encoder.Write(uncompressed);
        }
        return output.ToArray();
    }

    public void RemoveFactoryItem(string entityId)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        if (factory == null) return;
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null || items == null) return;
        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = items.Children.Where(c => c.Name == "Item").ToList();
        int position = -1;
        for (int i = 0; i < creatorList.Count; i++)
        {
            var entity = FindAttribute(creatorList[i], "Entity");
            if (entity is { Value.Length: 16 } && new LarianGuid(entity.Value).ToText() == entityId)
            {
                position = i;
                break;
            }
        }
        if (position < 0 || position >= itemList.Count) return;
        RemoveNode(creatorList[position]);
        RemoveNode(itemList[position]);
        creators.Children.Remove(creatorList[position]);
        items.Children.Remove(itemList[position]);
        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    /// <summary>
    /// The factory size and node and attribute counts, taken before a batch
    /// item is tried, so a refused item can be removed exactly.
    /// </summary>
    internal (int Items, int Nodes, int Attributes) FactoryMark() =>
        (FactoryItemNodes().Count, Nodes.Count, Attributes.Count);

    /// <summary>
    /// Removes every factory creator and item after the first
    /// <paramref name="mark"/> items. New items are always appended, so this
    /// restores the document to the state the mark was taken in. The node and
    /// attribute counts must match the mark afterwards, or the save is refused.
    /// </summary>
    internal void TruncateFactory((int Items, int Nodes, int Attributes) mark)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators")
            ?? throw new SaveFormatException("This save has no item creators.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = items.Children.Where(c => c.Name == "Item").ToList();
        bool removed = false;
        for (int i = creatorList.Count - 1; i >= mark.Items; i--)
        {
            RemoveNode(creatorList[i]);
            creators.Children.Remove(creatorList[i]);
            removed = true;
        }
        for (int i = itemList.Count - 1; i >= mark.Items; i--)
        {
            RemoveNode(itemList[i]);
            items.Children.Remove(itemList[i]);
            removed = true;
        }
        if (removed)
        {
            _structureDirty = true;
            _valuesDirty = true;
            FactoryRevision++;
            CompactNodes();
        }
        if (FactoryItemNodes().Count != mark.Items || Nodes.Count != mark.Nodes || Attributes.Count != mark.Attributes)
            throw new SaveFormatException("A skipped item could not be removed cleanly, so the save was not kept.");
    }

    public void FinishFactoryRemoval()
    {
        if (!_structureDirty) return;
        CompactNodes();
    }

    internal (LsfNode Creator, LsfNode Item)? FindFactoryItem(string entityId)
    {
        int position = FactoryPosition(entityId);
        if (position < 0) return null;
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        var creators = factory?.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory?.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null || items == null) return null;
        var creator = FactoryChild(creators, "Creator", position);
        var item = FactoryChild(items, "Item", position);
        if (creator == null || item == null) return null;
        return (creator, item);
    }

    private LsfNode? FactoryChild(LsfNode parent, string name, int position)
    {
        if (position < 0) return null;
        EnsureFactoryNodes();
        var list = name == "Creator" ? _creatorNodes : name == "Item" ? _itemNodes : null;
        if (list != null)
            return position < list.Count ? list[position] : null;
        int index = 0;
        foreach (var child in parent.Children)
        {
            if (child.Name != name) continue;
            if (index == position) return child;
            index++;
        }
        return null;
    }

    internal IReadOnlyList<LsfNode> FactoryCreatorNodes()
    {
        EnsureFactoryNodes();
        return _creatorNodes!;
    }

    internal IReadOnlyList<LsfNode> FactoryItemNodes()
    {
        EnsureFactoryNodes();
        return _itemNodes!;
    }

    private void EnsureFactoryNodes()
    {
        if (_creatorNodes != null && _itemNodes != null && _factoryNodesStamp == FactoryRevision)
            return;
        _creatorNodes = new List<LsfNode>();
        _itemNodes = new List<LsfNode>();
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        var creators = factory?.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory?.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators != null)
        {
            foreach (var creator in creators.Children)
            {
                if (creator.Name == "Creator")
                    _creatorNodes.Add(creator);
            }
        }
        if (items != null)
        {
            foreach (var item in items.Children)
            {
                if (item.Name == "Item")
                    _itemNodes.Add(item);
            }
        }
        _factoryNodesStamp = FactoryRevision;
    }

    private int FactoryPosition(string entityId)
    {
        if (_factoryIndex == null || _factoryIndexStamp != FactoryRevision)
        {
            EnsureFactoryNodes();
            _factoryIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < _creatorNodes!.Count; index++)
            {
                var entity = FindAttribute(_creatorNodes[index], "Entity");
                if (entity is { Value.Length: 16 })
                    _factoryIndex.TryAdd(new LarianGuid(entity.Value).ToText(), index);
            }
            _factoryIndexStamp = FactoryRevision;
        }
        return _factoryIndex.TryGetValue(entityId, out int position) ? position : -1;
    }

    public void CloneItem(string donorEntity, byte[] newEntity, byte[] newCreatorUuid)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators")
            ?? throw new SaveFormatException("This save has no item creators.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        int position = FactoryPosition(donorEntity);
        var creator = FactoryChild(creators, "Creator", position);
        var item = FactoryChild(items, "Item", position);
        if (creator == null || item == null)
            throw new SaveFormatException("The item to copy is missing from the save.");

        CloneNode(creator, creators.Index, newEntity, newCreatorUuid);
        CloneNode(item, items.Index, null, null);
        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    public void RetargetLastItem(byte[] template, string stats, string oldCreatorUuid, string newCreatorUuid)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators")
            ?? throw new SaveFormatException("This save has no item creators.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var creator = creators.Children.LastOrDefault(c => c.Name == "Creator")
            ?? throw new SaveFormatException("The new item creator is missing.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");

        SetGuid(creator, "TemplateID", template);
        SetGuid(item, "CurrentTemplate", template);
        SetString(item, "Stats", stats);
        ReplaceLastItemIdentity(oldCreatorUuid, newCreatorUuid);
        ClearStatuses(item);
        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    /// <summary>
    /// A Script Extender spawn writes factory flags 0x80000000000C and does not
    /// keep a copied UnsoldGenerated mark from the item used as a pattern.
    /// </summary>
    public void MarkLastItemSpawned()
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");

        var flags = FindAttribute(item, "Flags");
        if (flags is { Value.Length: 8 })
            flags.Value = new byte[] { 0x0C, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x00 };

        var unsold = FindAttribute(item, "UnsoldGenerated");
        if (unsold != null)
        {
            item.Attributes.Remove(unsold);
            Attributes.Remove(unsold);
            CompactNodes();
        }

        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    /// <summary>
    /// Makes the newest factory item use the library record's sections and
    /// script-variable count. Extra sections are removed. A missing section is refused.
    /// </summary>
    public void ShapeLastItem(IReadOnlyList<string> factoryChildren, int variableCount)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");

        var wanted = factoryChildren.ToHashSet(StringComparer.Ordinal);
        foreach (var child in item.Children.ToList())
        {
            if (wanted.Contains(child.Name)) continue;
            RemoveNode(child);
            item.Children.Remove(child);
        }
        foreach (var name in factoryChildren)
        {
            if (!item.Children.Any(child => child.Name == name))
                throw new SaveFormatException($"The copied item has no {name} section for the library record.");
        }

        if (variableCount == 0)
        {
            var manager = item.Children.FirstOrDefault(c => c.Name == "VariableManager");
            if (manager != null && manager.Children.Count > 0)
            {
                foreach (var child in manager.Children.ToList())
                    RemoveNode(child);
                manager.Children.Clear();
            }
        }

        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
        CompactNodes();
    }

    /// <summary>
    /// Replaces the newest factory item's script variables with the verified
    /// set for that template. The Me variable names the new item.
    /// </summary>
    internal void ReplaceLastItemVariables(IReadOnlyList<FactoryVariable> variables, string entityId)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");
        var manager = item.Children.FirstOrDefault(c => c.Name == "VariableManager")
            ?? throw new SaveFormatException("The new item has no script variables.");

        foreach (var child in manager.Children.ToList())
            RemoveNode(child);
        manager.Children.Clear();

        var map = AddNode(manager, "VariantMap");
        foreach (var variable in variables)
        {
            var node = AddNode(map, "VariablesVariant");
            AddAttribute(node, "Key", variable.KeyType, System.Text.Encoding.UTF8.GetBytes(variable.Key + "\0"));
            byte[] value = Convert.FromHexString(variable.Value);
            if (variable.Key.Equals("Me", StringComparison.Ordinal))
                value = System.Text.Encoding.UTF8.GetBytes(entityId + "\0");
            AddAttribute(node, "Value", variable.Type, value);
        }

        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
        CompactNodes();
    }

    private LsfNode AddNode(LsfNode parent, string name)
    {
        var node = new LsfNode
        {
            Index = Nodes.Count,
            Name = name,
            ParentIndex = parent.Index,
            NameIndex = NameIndexOf(name),
            FirstAttribute = -1
        };
        Nodes.Add(node);
        parent.Children.Add(node);
        return node;
    }

    private void AddAttribute(LsfNode node, string name, int type, byte[] value)
    {
        var attr = new LsfAttribute
        {
            Name = name,
            Type = type,
            NodeIndex = node.Index,
            ValueOffset = 0,
            NameIndex = NameIndexOf(name),
            Value = value
        };
        Attributes.Add(attr);
        node.Attributes.Add(attr);
    }

    private uint NameIndexOf(string name)
    {
        foreach (var node in Nodes)
        {
            if (node.Name == name) return node.NameIndex;
        }
        foreach (var attr in Attributes)
        {
            if (attr.Name == name) return attr.NameIndex;
        }
        throw new SaveFormatException($"This save has no '{name}' name for a script variable.");
    }

    public void EnsureLastCreatorUuid(byte[] uuid)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators")
            ?? throw new SaveFormatException("This save has no item creators.");
        var creator = creators.Children.LastOrDefault(c => c.Name == "Creator")
            ?? throw new SaveFormatException("The new item creator is missing.");
        var existing = FindAttribute(creator, "UUID");
        if (existing is { Value.Length: 16 })
        {
            existing.Value = (byte[])uuid.Clone();
            _structureDirty = true;
            _valuesDirty = true;
            return;
        }

        var sample = Attributes.FirstOrDefault(a => a.Name == "UUID" && a.Value.Length == 16)
            ?? throw new SaveFormatException("This save has no item creator identifier to copy.");
        var added = new LsfAttribute
        {
            Name = "UUID",
            Type = sample.Type,
            NodeIndex = creator.Index,
            ValueOffset = 0,
            NameIndex = sample.NameIndex,
            Value = (byte[])uuid.Clone()
        };
        Attributes.Add(added);
        creator.Attributes.Add(added);
        _structureDirty = true;
        _valuesDirty = true;
    }

    /// <summary>
    /// Gives the newest factory item its own status handles. A copied status
    /// that still names the donor handle is freed twice when the session ends.
    /// </summary>
    public void ReissueLastItemStatuses()
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");

        var usedHandles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in Nodes)
        {
            if (node.Name is not ("StatusMeta" or "STATUS")) continue;
            var handle = FindAttribute(node, "Handle");
            if (handle is { Value.Length: 16 })
                usedHandles.Add(Convert.ToHexString(handle.Value));
        }

        bool changed = false;
        foreach (var node in WalkNodes(item))
        {
            if (node.Name is not ("StatusMeta" or "STATUS")) continue;
            var handle = FindAttribute(node, "Handle");
            if (handle is not { Value.Length: 16 }) continue;
            handle.Value = NewStatusHandle(handle.Value[0], usedHandles);
            changed = true;
        }

        if (!changed) return;
        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    /// <summary>
    /// Game saves give every status its own handle. Two statuses that share a
    /// handle load, and session teardown then frees that status twice.
    /// </summary>
    public void RequireUniqueStatusHandles()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in Nodes)
        {
            if (node.Name != "StatusMeta") continue;
            var handle = FindAttribute(node, "Handle");
            if (handle is not { Value.Length: 16 }) continue;
            if (!seen.Add(Convert.ToHexString(handle.Value)))
                throw new SaveFormatException("Two statuses share the same handle, so the save was not kept.");
        }
    }

    private static byte[] NewStatusHandle(byte tag, HashSet<string> used)
    {
        for (int attempt = 0; attempt < 32; attempt++)
        {
            var bytes = GuidSource.Next().ToByteArray();
            bytes[0] = tag;
            if (used.Add(Convert.ToHexString(bytes)))
                return bytes;
        }
        throw new SaveFormatException("A new status handle could not be written, so the save was not kept.");
    }

    private static IEnumerable<LsfNode> WalkNodes(LsfNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var nested in WalkNodes(child))
                yield return nested;
        }
    }

    public void ReplaceLastItemIdentity(string oldCreatorUuid, string newCreatorUuid)
    {
        var factory = Nodes.FirstOrDefault(n => n.Name == "ItemFactory")
            ?? throw new SaveFormatException("This save has no item factory.");
        var items = factory.Children.FirstOrDefault(c => c.Name == "Items")
            ?? throw new SaveFormatException("This save has no item list.");
        var item = items.Children.LastOrDefault(c => c.Name == "Item")
            ?? throw new SaveFormatException("The new item is missing.");
        ReplaceText(item, oldCreatorUuid, newCreatorUuid);
        _structureDirty = true;
        _valuesDirty = true;
        FactoryRevision++;
    }

    private static void ReplaceText(LsfNode node, string oldText, string newText)
    {
        if (string.IsNullOrWhiteSpace(oldText) || string.IsNullOrWhiteSpace(newText)) return;
        foreach (var attr in node.Attributes)
        {
            if (attr.Value.Length == 0 || attr.Value.Length > 200) continue;
            if (!attr.Value.All(b => b == 0 || (b >= 32 && b < 127))) continue;
            string text = System.Text.Encoding.UTF8.GetString(attr.Value).TrimEnd('\0');
            if (text.Equals(oldText, StringComparison.OrdinalIgnoreCase))
                attr.Value = System.Text.Encoding.UTF8.GetBytes(newText + "\0");
        }
        foreach (var child in node.Children)
            ReplaceText(child, oldText, newText);
    }

    private static void SetGuid(LsfNode node, string name, byte[] template)
    {
        var attr = node.Attributes.FirstOrDefault(a => a.Name == name)
            ?? throw new SaveFormatException($"The item is missing {name}.");
        if (attr.Value.Length == 16)
        {
            attr.Value = (byte[])template.Clone();
            return;
        }
        string text = new LarianGuid(template).ToText();
        attr.Value = System.Text.Encoding.UTF8.GetBytes(text + "\0");
    }

    private static void SetString(LsfNode node, string name, string value)
    {
        var attr = node.Attributes.FirstOrDefault(a => a.Name == name)
            ?? throw new SaveFormatException($"The item is missing {name}.");
        attr.Value = System.Text.Encoding.UTF8.GetBytes(value + "\0");
    }

    private void ClearStatuses(LsfNode item)
    {
        var manager = item.Children.FirstOrDefault(c => c.Name == "StatusManager");
        if (manager == null || manager.Children.Count == 0) return;
        foreach (var child in manager.Children.ToList())
            RemoveNode(child);
        manager.Children.Clear();
        CompactNodes();
    }

    private void RemoveNode(LsfNode node)
    {
        foreach (var child in node.Children.ToList())
            RemoveNode(child);
        foreach (var attr in node.Attributes)
            Attributes.Remove(attr);
        Nodes.Remove(node);
    }

    private void CompactNodes()
    {
        using var _ = SaveTrace.Measure("compact nodes");
        var map = new Dictionary<LsfNode, int>();
        for (int i = 0; i < Nodes.Count; i++)
            map[Nodes[i]] = i;
        var parentOf = new Dictionary<LsfNode, LsfNode>();
        foreach (var node in Nodes)
        {
            foreach (var child in node.Children)
                parentOf[child] = node;
        }

        var firstIndex = new Dictionary<LsfAttribute, int>(Attributes.Count);
        for (int i = 0; i < Attributes.Count; i++)
            firstIndex.TryAdd(Attributes[i], i);

        var rebuilt = new List<LsfNode>(Nodes.Count);
        for (int i = 0; i < Nodes.Count; i++)
        {
            var node = Nodes[i];
            int parent = parentOf.TryGetValue(node, out var owner) ? map[owner] : -1;
            int first = -1;
            if (node.Attributes.Count > 0 && !firstIndex.TryGetValue(node.Attributes[0], out first))
                throw new SaveFormatException("An LSF node points at an attribute that is not in the attribute list.");
            rebuilt.Add(new LsfNode
            {
                Index = i,
                Name = node.Name,
                ParentIndex = parent,
                NameIndex = node.NameIndex,
                FirstAttribute = first
            });
            rebuilt[i].Attributes.AddRange(node.Attributes);
        }

        for (int i = 0; i < Nodes.Count; i++)
        {
            foreach (var child in Nodes[i].Children)
                rebuilt[i].Children.Add(rebuilt[map[child]]);
        }

        Nodes.Clear();
        Nodes.AddRange(rebuilt);
        var owners = new Dictionary<LsfAttribute, int>();
        foreach (var node in rebuilt)
        {
            foreach (var attr in node.Attributes)
                owners[attr] = node.Index;
        }
        foreach (var attr in Attributes)
        {
            if (owners.TryGetValue(attr, out int owner))
                attr.NodeIndex = owner;
        }
    }

    private void CloneNode(LsfNode source, int parentIndex, byte[]? entity, byte[]? uuid)
    {
        var copy = new LsfNode
        {
            Index = Nodes.Count,
            Name = source.Name,
            ParentIndex = parentIndex,
            NameIndex = source.NameIndex,
            FirstAttribute = source.Attributes.Count == 0 ? -1 : Attributes.Count
        };
        Nodes.Add(copy);
        Nodes[parentIndex].Children.Add(copy);
        foreach (var attr in source.Attributes)
        {
            var value = (byte[])attr.Value.Clone();
            if (entity != null && attr.Name == "Entity" && value.Length == 16) value = entity;
            if (uuid != null && attr.Name == "UUID" && value.Length == 16) value = uuid;
            var cloned = new LsfAttribute
            {
                Name = attr.Name,
                Type = attr.Type,
                NodeIndex = copy.Index,
                ValueOffset = 0,
                NameIndex = attr.NameIndex,
                Value = value
            };
            Attributes.Add(cloned);
            copy.Attributes.Add(cloned);
        }
        foreach (var child in source.Children)
            CloneNode(child, copy.Index, null, null);
    }

    private byte[] BuildNodes()
    {
        // IndexOf walked the whole attribute list for every node. The first
        // occurrence is the same index, found once.
        var firstIndex = new Dictionary<LsfAttribute, int>(Attributes.Count);
        for (int i = 0; i < Attributes.Count; i++)
            firstIndex.TryAdd(Attributes[i], i);

        var bytes = new byte[Nodes.Count * 12];
        for (int i = 0; i < Nodes.Count; i++)
        {
            var node = Nodes[i];
            int first = -1;
            if (node.Attributes.Count > 0 && !firstIndex.TryGetValue(node.Attributes[0], out first))
                throw new SaveFormatException("An LSF node points at an attribute that is not in the attribute list.");
            BinaryUtil.WriteU32(bytes, i * 12, node.NameIndex);
            BinaryUtil.WriteI32(bytes, i * 12 + 4, first);
            BinaryUtil.WriteI32(bytes, i * 12 + 8, node.ParentIndex);
        }
        return bytes;
    }

    private byte[] BuildAttributes()
    {
        var bytes = new byte[Attributes.Count * 12];
        for (int i = 0; i < Attributes.Count; i++)
        {
            var attr = Attributes[i];
            BinaryUtil.WriteU32(bytes, i * 12, attr.NameIndex);
            BinaryUtil.WriteU32(bytes, i * 12 + 4, (uint)(attr.Type & 0x3f) | ((uint)attr.Value.Length << 6));
            BinaryUtil.WriteI32(bytes, i * 12 + 8, attr.NodeIndex);
        }
        return bytes;
    }

    private byte[] BuildValues()
    {
        using var output = new MemoryStream();
        foreach (var attr in Attributes)
            output.Write(attr.Value);
        return output.ToArray();
    }
}
